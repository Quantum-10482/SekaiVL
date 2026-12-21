// ReSekai's own stand-in for CRI ADX on macOS: the CRI Atom calls the players make, done with an open HCA decoder (vgmstream's
// clHCA) and CoreAudio. No CRI library is loaded. The behaviour copies what CRI's own plugin does, measured side by side
// with it: times include the start offset; a started playback is "Prep" until the mixer first takes it, then
// "Playing" (also while paused or held after Prepare); an ended or unknown playback is "Removed" with time -1; a player whose
// last playback ended by itself is "PlayEnd" and keeps its last time; SetStartTime only affects the next Start.
//
// Functions are named rs_<CRI name> (or rs_<obfuscated name> where the game's call differs from CRI's); gen_native.py builds
// the exported entry points (with call tracing) that jump here, and log-once stubs for every other name.
//
// RESEKAI_CRI_SILENT=1: no audio device at all; a timer thread runs the mixer in real time (tests, recordings).
// RESEKAI_CRI_DEVICE_MUTE=1: the audio device runs the mixer but gets silence (tests of the device path without sound).
// RESEKAI_CRI_SHIM_LOG=<file>: log file (default stderr).
// RESEKAI_CRI_SPATIAL_DUMP=<file>: what the device would get after headphone spatial audio (rs_spatial.c), float32 L R; with
// RESEKAI_CRI_SILENT or RESEKAI_CRI_DEVICE_MUTE this checks it without sound.
#include <AudioToolbox/AudioToolbox.h>
#include <CoreAudio/CoreAudio.h>
#include <math.h>
#include <pthread.h>
#include <stdarg.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <time.h>
#include <unistd.h>
#include "rs_acb.h"
#include "rs_spatial.h"
#include "rs_voice.h"

#define RS_API
#define CHUNK 512
#define MAXPB 128
#define MAXV 16
#define MAXOBJ 256
#define MAX_PLAYER_AISACS 64
#define MAX_PB_AISACS 24
#define WIN 8192          /* frames kept per analyzer for level, spectrum and GetPcmData */
#define QCAP (48000 * 2)  /* frames queued per capturing analyzer (2 s at 48 kHz) */
#define FFTN 2048

// ---- log ------------------------------------------------------------------------------------------------------
static FILE *g_logf; static pthread_once_t g_log_once = PTHREAD_ONCE_INIT;
static void rs_log_open(void) { const char *p = getenv("RESEKAI_CRI_SHIM_LOG"); if (p && *p) g_logf = fopen(p, "a"); }
void rs_log(const char *fmt, ...) {
	pthread_once(&g_log_once, rs_log_open);
	FILE *f = g_logf ? g_logf : stderr; va_list a; va_start(a, fmt);
	flockfile(f); fputs("[ReSekaiAudio] ", f); vfprintf(f, fmt, a); fputc('\n', f); fflush(f); funlockfile(f);
	va_end(a);
}

// ---- objects --------------------------------------------------------------------------------------------------
enum { PB_PREP = 1, PB_PLAYING = 2, PB_REMOVED = 3 };
enum { PL_STOP = 0, PL_PREP = 1, PL_PLAYING = 2, PL_END = 3 };

typedef struct rs_player rs_player;
typedef struct {
	uint32_t id; rs_player *player; rs_acb *acb; int cue;
	int state, paused, held;                 /* held: started with Prepare and not resumed yet */
	int64_t start_ms; double rate;           /* rate of the first waveform: consumed frames -> ms */
	float vol, fade, fade_step; int fading_out;
	double speed;
	rs_voice *v[MAXV]; int nv;
	rs_aisac aisacs[MAX_PB_AISACS]; int naisacs;
	uint8_t vaisac_off[MAXV], vaisac_cnt[MAXV];
	float vgain[MAXV], vtarg[MAXV];
	uint64_t serial;                         /* order of starts, for the fader's "oldest" */
} rs_pb;

struct rs_player {
	uint32_t magic;
	rs_acb *acb; int cue;
	int64_t start_ms; float vol, pitch; int fade_in, fade_out, loop, has_fader, paused, renderer, priority;
	uint32_t pool; float ratio;
	struct { uint16_t id; float val; } aisac[MAX_PLAYER_AISACS]; int naisac;
	int ended; int64_t last_time; uint32_t last_id;
	float accl[CHUNK], accr[CHUNK]; int acc_used;
};

typedef struct {
	uint32_t magic;
	int level, spectrum, pcm, pcm_cb, bands, nsamp;
	rs_player *player; int bus;
	float hl[WIN], hr[WIN]; int hpos;
	float *ql, *qr; int qhead, qcount;       /* capture queue (ring) */
	float spec[512]; float *pcmout[2];
} rs_an;

typedef struct { uint32_t magic; uint32_t id; int stretch; } rs_pool;

#define M_PLAYER 0x504c4159u
#define M_AN     0x414e414cu
#define M_POOL   0x504f4f4cu

static pthread_mutex_t g_mx = PTHREAD_MUTEX_INITIALIZER;
static uint64_t now_ns(void);
static uint64_t g_lock_at, g_hold_max_ns; static const char *g_lock_fn, *g_hold_fn;   /* longest time the lock was held, and by whom */
static void lock_fn(const char *fn) { pthread_mutex_lock(&g_mx); g_lock_at = now_ns(); g_lock_fn = fn; }
static void unlock_raw(void) { uint64_t h = now_ns() - g_lock_at; if (h > g_hold_max_ns) { g_hold_max_ns = h; g_hold_fn = g_lock_fn; } pthread_mutex_unlock(&g_mx); }
#define LOCK() lock_fn(__func__)
/* Nothing writes the log while holding g_mx (a slow disk would hold up the audio device): plog() keeps the line, unlock()
   releases the lock and then writes what was kept. */
static char g_plog[8192]; static size_t g_plog_n;
static void plog(const char *fmt, ...) {
	va_list a; va_start(a, fmt);
	int k = vsnprintf(g_plog + g_plog_n, sizeof g_plog - g_plog_n - 1, fmt, a); va_end(a);
	if (k > 0) { g_plog_n += (size_t)k < sizeof g_plog - g_plog_n - 1 ? (size_t)k : sizeof g_plog - g_plog_n - 2; g_plog[g_plog_n++] = '\n'; g_plog[g_plog_n] = 0; }
}
/* The same, but every line only once: the game sets its AISAC controls on every frame of a fade. */
static void plog_once(const char *fmt, ...) {
	static char said[64][128]; static int n; char line[128];
	va_list a; va_start(a, fmt); vsnprintf(line, sizeof line, fmt, a); va_end(a);
	for (int i = 0; i < n; i++) if (!strcmp(said[i], line)) return;
	if (n == 64) return;
	strcpy(said[n++], line); plog("%s", line);
}
static volatile int g_cb_report;   /* set by the device callback when it set a new longest time */
static void cb_report(void);
static void unlock(void) {
	char buf[8192]; size_t n = g_plog_n;
	if (n) memcpy(buf, g_plog, n + 1);
	g_plog_n = 0; g_plog[0] = 0;
	unlock_raw();
	for (char *line = buf, *end; n && *line; line = end + 1) { end = strchr(line, '\n'); if (!end) break; *end = 0; rs_log("%s", line); }
	if (g_cb_report) cb_report();
}
static rs_pb *g_pb[MAXPB]; static int g_npb;
static rs_player *g_players[MAXOBJ]; static rs_an *g_ans[MAXOBJ]; static rs_acb *g_acbs[MAXOBJ]; static rs_pool *g_pools[MAXOBJ];
static rs_acf *g_acf;
static uint32_t g_next_id = 1; static uint64_t g_serial;
static int g_rate = 48000, g_fs_init, g_atom_init, g_silent, g_outpause;
static float g_master = 1.0f;
static int64_t g_mixframes; static FILE *g_dump;   /* frames the mixer has produced; RESEKAI_CRI_DUMP=<file> writes them (float32 L R) */
static FILE *g_spdump;                             /* RESEKAI_CRI_SPATIAL_DUMP=<file>: the output after spatial audio */
int rs_audio_rate(void) { return g_rate; }
static uint32_t g_rng = 1;

#define FIND(arr, x) ({ int _f = -1; for (int _i = 0; _i < MAXOBJ; _i++) if ((void *)arr[_i] == (void *)(x) && (x)) { _f = _i; break; } _f; })
static int add_obj(void **arr, void *x) { for (int i = 0; i < MAXOBJ; i++) if (!arr[i]) { arr[i] = x; return 1; } return 0; }
static rs_player *player_of(void *h) { return FIND(g_players, h) >= 0 ? (rs_player *)h : NULL; }
static rs_an *an_of(void *h) { return FIND(g_ans, h) >= 0 ? (rs_an *)h : NULL; }
static rs_acb *acb_of(void *h) { return FIND(g_acbs, h) >= 0 ? (rs_acb *)h : NULL; }
static rs_pool *pool_by_id(uint32_t id) { for (int i = 0; i < MAXOBJ; i++) if (g_pools[i] && g_pools[i]->id == id) return g_pools[i]; return NULL; }
static rs_pb *pb_by_id(uint32_t id) { for (int i = 0; i < g_npb; i++) if (g_pb[i]->id == id) return g_pb[i]; return NULL; }

static int64_t pb_time(const rs_pb *p) {
	if (p->state != PB_PLAYING) return 0;
	double c = p->nv ? rs_voice_consumed(p->v[0]) : 0;
	return p->start_ms + (int64_t)(c * 1000.0 / p->rate);
}
static void pb_free(rs_pb *p) { for (int i = 0; i < p->nv; i++) rs_voice_free(p->v[i]); if (p->acb) p->acb->refs--; free(p); }
static void player_set_aisac(rs_player *p, uint16_t id, float v) {
	if (!isfinite(v) || v < 0.0f) v = 0.0f; else if (v > 1.0f) v = 1.0f;
	for (int i = 0; i < p->naisac; i++) if (p->aisac[i].id == id) { p->aisac[i].val = v; return; }
	if (p->naisac < MAX_PLAYER_AISACS) { p->aisac[p->naisac].id = id; p->aisac[p->naisac].val = v; p->naisac++; }
}
static int player_get_aisac(const rs_player *p, uint16_t id, float *out) {
	if (!p) return 0;
	for (int i = 0; i < p->naisac; i++) if (p->aisac[i].id == id) { *out = p->aisac[i].val; return 1; }
	return 0;
}
static float eval_voice_aisac(const rs_pb *pb, int k, const rs_player *p) {
	float g = 1.0f;
	int off = pb->vaisac_off[k], cnt = pb->vaisac_cnt[k];
	for (int j = 0; j < cnt; j++) {
		const rs_aisac *a = &pb->aisacs[off + j];
		float val = 0.0f;
		int has = player_get_aisac(p, a->control_id, &val);
		g *= rs_aisac_eval_vol(a, has, val);
	}
	return g;
}
/* Takes the playback out of the list. natural: it ran to its end (the player then reports PlayEnd). */
static void pb_remove(int i, int natural) {
	rs_pb *p = g_pb[i]; rs_player *pl = p->player;
	if (pl) {
		int others = 0; for (int k = 0; k < g_npb; k++) if (k != i && g_pb[k]->player == pl) others++;
		if (p->id == pl->last_id) pl->last_time = pb_time(p);
		if (!others) pl->ended = natural;
	}
	g_pb[i] = g_pb[--g_npb]; g_pb[g_npb] = NULL;
	pb_free(p);
}
static void stop_where(rs_player *pl, rs_acb *acb) {
	for (int i = g_npb - 1; i >= 0; i--) if ((pl && g_pb[i]->player == pl) || (acb && g_pb[i]->acb == acb)) pb_remove(i, 0);
}
static void fade_out(rs_pb *p, int ms) {
	if (p->fading_out) return;
	p->fading_out = 1; p->fade_step = ms > 0 ? -(float)(1000.0 / ((double)ms * g_rate)) : -2.0f;
}

/* Takes the started playbacks in, in the order of their starts, and applies the cue limits (rs_acb.c) as CRI's plugin does
   (measured with it): a cue's playbacks count together over all players, paused ones too; with one too many the oldest ends
   within about 25 ms, or the new one is Removed without a sound when the cue says that the earlier ones stay. The game relies
   on it: the chart editor forgets a hold's sound when the next hold begins. */
#define LIMIT_FADE_MS 20
static void take_in(void) {
	for (;;) {
		int next = -1;
		for (int i = 0; i < g_npb; i++) if (g_pb[i]->state == PB_PREP && (next < 0 || g_pb[i]->serial < g_pb[next]->serial)) next = i;
		if (next < 0) return;
		rs_pb *p = g_pb[next]; p->state = PB_PLAYING;
		const rs_cue *c = &p->acb->cues[p->cue]; if (c->limit <= 0) continue;
		int same = 0, oldest = -1;
		for (int i = 0; i < g_npb; i++) {
			rs_pb *q = g_pb[i];
			if (q == p || q->acb != p->acb || q->cue != p->cue || q->state != PB_PLAYING || q->fading_out) continue;
			same++; if (oldest < 0 || q->serial < g_pb[oldest]->serial) oldest = i;
		}
		if (same < c->limit) continue;
		if (c->limit_first) { pb_remove(next, 0); continue; }
		rs_pb *q = g_pb[oldest];
		if (q->paused || q->held || g_outpause || pb_time(q) <= q->start_ms) pb_remove(oldest, 0);   /* not heard now: nothing to fade */
		else fade_out(q, LIMIT_FADE_MS);
	}
}

// ---- mixer ----------------------------------------------------------------------------------------------------
static float g_mixl[CHUNK], g_mixr[CHUNK], g_tl[CHUNK], g_tr[CHUNK], g_pl[CHUNK], g_pr[CHUNK];

static void an_feed(rs_an *a, const float *l, const float *r, int n) {
	for (int i = 0; i < n; i++) { a->hl[a->hpos] = l[i]; a->hr[a->hpos] = r[i]; a->hpos = (a->hpos + 1) % WIN; }
	if (a->pcm_cb && a->ql) for (int i = 0; i < n; i++) {
		int w = (a->qhead + a->qcount) % QCAP; a->ql[w] = l[i]; a->qr[w] = r[i];
		if (a->qcount < QCAP) a->qcount++; else a->qhead = (a->qhead + 1) % QCAP;   /* full: the oldest goes */
	}
}

static uint64_t g_wait_max_ns, g_work_max_ns; static __thread int t_is_device;
static void render(float *outl, float *outr, int n) {
	uint64_t r0 = now_ns();
	LOCK();
	uint64_t r1 = now_ns(); if (t_is_device && r1 - r0 > g_wait_max_ns) g_wait_max_ns = r1 - r0;
	if (!g_atom_init || g_outpause) {
		/* While the whole output is paused, CRI still takes new playbacks in (they report Playing, held at their start). */
		if (g_atom_init) take_in();
		memset(outl, 0, sizeof(float) * n); memset(outr, 0, sizeof(float) * n);
		g_mixframes += n; if (g_dump) for (int j = 0; j < n; j++) { float v[2] = { 0, 0 }; fwrite(v, 4, 2, g_dump); }
		if (t_is_device && now_ns() - r1 > g_work_max_ns) g_work_max_ns = now_ns() - r1;
		unlock_raw(); return;
	}
	memset(g_mixl, 0, sizeof(float) * n); memset(g_mixr, 0, sizeof(float) * n);
	for (int i = 0; i < MAXOBJ; i++) if (g_players[i]) g_players[i]->acc_used = 0;
	take_in();
	for (int i = 0; i < g_npb; i++) {
		rs_pb *p = g_pb[i];
		if (p->paused || p->held) continue;
		memset(g_pl, 0, sizeof(float) * n); memset(g_pr, 0, sizeof(float) * n);
		int alive = 0;
		for (int k = 0; k < p->nv; k++) {
			rs_voice_render(p->v[k], g_tl, g_tr, n);
			float g0 = p->vgain[k], g1 = p->vtarg[k];
			if (g0 == g1) {
				if (g0 != 0.0f) for (int j = 0; j < n; j++) { g_pl[j] += g_tl[j] * g0; g_pr[j] += g_tr[j] * g0; }
			} else {
				float st = (g1 - g0) / (float)n;
				for (int j = 0; j < n; j++) { float g = g0 + st * (float)(j + 1); g_pl[j] += g_tl[j] * g; g_pr[j] += g_tr[j] * g; }
				p->vgain[k] = g1;
			}
			if (!rs_voice_done(p->v[k])) alive = 1;
		}
		rs_player *pl = p->player;
		if (pl && !pl->acc_used) { memset(pl->accl, 0, sizeof(float) * n); memset(pl->accr, 0, sizeof(float) * n); pl->acc_used = 1; }
		for (int j = 0; j < n; j++) {
			if (p->fade_step != 0) { p->fade += p->fade_step; if (p->fade >= 1) { p->fade = 1; p->fade_step = 0; } if (p->fade < 0) p->fade = 0; }
			float g = p->vol * p->fade, l = g_pl[j] * g, r = g_pr[j] * g;
			g_mixl[j] += l; g_mixr[j] += r;
			if (pl) { pl->accl[j] += l; pl->accr[j] += r; }
		}
		if (!alive) { pb_remove(i--, 1); continue; }
		if (p->fading_out && p->fade <= 0) { pb_remove(i--, 0); continue; }
	}
	for (int i = 0; i < MAXOBJ; i++) {
		rs_an *a = g_ans[i]; if (!a) continue;
		if (a->player) { if (a->player->acc_used) an_feed(a, a->player->accl, a->player->accr, n); else { memset(g_tl, 0, sizeof(float) * n); an_feed(a, g_tl, g_tl, n); } }
		else if (a->bus) an_feed(a, g_mixl, g_mixr, n);
	}
	/* The capture above is taken before the master bus volume: muting the player does not silence a recording. */
	for (int j = 0; j < n; j++) { outl[j] = g_mixl[j] * g_master; outr[j] = g_mixr[j] * g_master; }
	g_mixframes += n; if (g_dump) for (int j = 0; j < n; j++) { float v[2] = { outl[j], outr[j] }; fwrite(v, 4, 2, g_dump); }
	if (t_is_device && now_ns() - r1 > g_work_max_ns) g_work_max_ns = now_ns() - r1;
	unlock_raw();
}

// ---- outputs --------------------------------------------------------------------------------------------------
static pthread_t g_thread; static volatile int g_thread_stop, g_thread_on;
static AudioUnit g_au; static int g_device_mute;
static volatile double g_latency_ms;   /* mixed but not yet heard: one device buffer + safety offset + device and stream latency (logged only) */
static uint64_t now_ns(void) { return clock_gettime_nsec_np(CLOCK_UPTIME_RAW); }
/* After the mix, outside the lock: headphone spatial audio (a no-op unless switched on). Analyzers and captures came before. */
static void output_stage(float *l, float *r, int n) {
	rs_spatial_process(l, r, n, g_rate);
	if (g_spdump) for (int j = 0; j < n; j++) { float v[2] = { l[j], r[j] }; fwrite(v, 4, 2, g_spdump); }
}
static void *null_output(void *x) {
	(void)x; float l[256], r[256]; uint64_t t0 = now_ns(); int64_t made = 0;
	while (!g_thread_stop) {
		int64_t due = (int64_t)((double)(now_ns() - t0) * g_rate / 1e9);
		if (due - made > g_rate) made = due - g_rate / 10;   /* after a long stall do not run minutes of sound at once */
		while (due - made >= 256) { render(l, r, 256); output_stage(l, r, 256); made += 256; }
		usleep(2000);
	}
	return NULL;
}
static uint64_t g_cb_max_ns, g_cb_budget_ns; static unsigned long g_cb_count, g_cb_late;
static void cb_report(void) {
	g_cb_report = 0;
	rs_log("device callback took %.2f ms for a %.2f ms buffer (%lu of %lu callbacks over half); longest wait for the lock %.2f ms, longest mixing %.2f ms, longest hold %.2f ms by %s",
		g_cb_max_ns / 1e6, g_cb_budget_ns / 1e6, g_cb_late, g_cb_count, g_wait_max_ns / 1e6, g_work_max_ns / 1e6, g_hold_max_ns / 1e6, g_hold_fn ? g_hold_fn : "-");
}
static OSStatus ca_render(void *ref, AudioUnitRenderActionFlags *flags, const AudioTimeStamp *ts, UInt32 bus, UInt32 n, AudioBufferList *io) {
	(void)ref; (void)flags; (void)ts; (void)bus;
	if (!io || io->mNumberBuffers < 2) return noErr;
	t_is_device = 1;
	uint64_t t0 = now_ns();
	float *l = io->mBuffers[0].mData, *r = io->mBuffers[1].mData;
	for (UInt32 off = 0; off < n;) { int k = (int)(n - off < CHUNK ? n - off : CHUNK); render(l + off, r + off, k); off += (UInt32)k; }
	output_stage(l, r, (int)n);
	if (g_device_mute) { memset(l, 0, sizeof(float) * n); memset(r, 0, sizeof(float) * n); }
	/* A callback that takes more than half its buffer's duration risks a gap in the sound: count them, log new maxima. */
	uint64_t dt = now_ns() - t0, budget = (uint64_t)n * 1000000000ull / (uint64_t)g_rate;
	g_cb_count++; if (dt * 2 > budget) g_cb_late++;
	if (dt > g_cb_max_ns) { g_cb_max_ns = dt; g_cb_budget_ns = budget; if (dt > 500000) g_cb_report = 1; }
	return noErr;
}
static UInt32 dev_u32(AudioObjectID obj, AudioObjectPropertySelector sel, AudioObjectPropertyScope scope) {
	AudioObjectPropertyAddress a = { sel, scope, 0 }; UInt32 v = 0, size = sizeof v;
	return AudioObjectGetPropertyData(obj, &a, 0, NULL, &size, &v) == noErr ? v : 0;
}
/* Reads how far behind the mixer the default output device is heard (AirPods and other Bluetooth outputs: 100-250 ms). */
static void measure_latency(void) {
	AudioObjectPropertyAddress a = { kAudioHardwarePropertyDefaultOutputDevice, kAudioObjectPropertyScopeGlobal, 0 };
	AudioDeviceID dev = 0; UInt32 size = sizeof dev;
	if (AudioObjectGetPropertyData(kAudioObjectSystemObject, &a, 0, NULL, &size, &dev) != noErr || !dev) return;
	Float64 rate = 0; size = sizeof rate; a.mSelector = kAudioDevicePropertyNominalSampleRate;
	if (AudioObjectGetPropertyData(dev, &a, 0, NULL, &size, &rate) != noErr || rate < 8000) rate = g_rate;
	UInt32 frames = dev_u32(dev, kAudioDevicePropertyLatency, kAudioObjectPropertyScopeOutput)
		+ dev_u32(dev, kAudioDevicePropertySafetyOffset, kAudioObjectPropertyScopeOutput)
		+ dev_u32(dev, kAudioDevicePropertyBufferFrameSize, kAudioObjectPropertyScopeGlobal);
	AudioStreamID streams[8]; size = sizeof streams; a.mSelector = kAudioDevicePropertyStreams; a.mScope = kAudioObjectPropertyScopeOutput;
	if (AudioObjectGetPropertyData(dev, &a, 0, NULL, &size, streams) == noErr && size >= sizeof(AudioStreamID))
		frames += dev_u32(streams[0], kAudioStreamPropertyLatency, kAudioObjectPropertyScopeGlobal);
	g_latency_ms = frames * 1000.0 / rate;
	rs_log("output device %u: heard %u frames at %.0f Hz (%.1f ms) after the mix", (unsigned)dev, (unsigned)frames, rate, g_latency_ms);
}
static OSStatus device_changed(AudioObjectID obj, UInt32 n, const AudioObjectPropertyAddress *a, void *ref) { (void)obj; (void)n; (void)a; (void)ref; measure_latency(); return noErr; }
static int start_coreaudio(void) {
	AudioComponentDescription d = { kAudioUnitType_Output, kAudioUnitSubType_DefaultOutput, kAudioUnitManufacturer_Apple, 0, 0 };
	AudioComponent c = AudioComponentFindNext(NULL, &d);
	if (!c || AudioComponentInstanceNew(c, &g_au) != noErr) { rs_log("no default audio output"); g_au = NULL; return 0; }
	AudioStreamBasicDescription f = { 0 };
	f.mSampleRate = g_rate; f.mFormatID = kAudioFormatLinearPCM;
	f.mFormatFlags = kAudioFormatFlagIsFloat | kAudioFormatFlagIsPacked | kAudioFormatFlagIsNonInterleaved;
	f.mBytesPerPacket = 4; f.mFramesPerPacket = 1; f.mBytesPerFrame = 4; f.mChannelsPerFrame = 2; f.mBitsPerChannel = 32;
	AURenderCallbackStruct cb = { ca_render, NULL };
	OSStatus e1 = AudioUnitSetProperty(g_au, kAudioUnitProperty_StreamFormat, kAudioUnitScope_Input, 0, &f, sizeof f);
	OSStatus e2 = AudioUnitSetProperty(g_au, kAudioUnitProperty_SetRenderCallback, kAudioUnitScope_Input, 0, &cb, sizeof cb);
	OSStatus e3 = e1 || e2 ? -1 : AudioUnitInitialize(g_au);
	OSStatus e4 = e3 ? -1 : AudioOutputUnitStart(g_au);
	if (e1 || e2 || e3 || e4) { rs_log("audio output failed (%d %d %d %d)", (int)e1, (int)e2, (int)e3, (int)e4); AudioComponentInstanceDispose(g_au); g_au = NULL; return 0; }
	rs_log("CoreAudio output at %d Hz", g_rate);
	measure_latency();
	static int listening;
	if (!listening) { AudioObjectPropertyAddress a = { kAudioHardwarePropertyDefaultOutputDevice, kAudioObjectPropertyScopeGlobal, 0 };
		listening = AudioObjectAddPropertyListener(kAudioObjectSystemObject, &a, device_changed, NULL) == noErr; }
	return 1;
}
static void start_output(void) {
	const char *s = getenv("RESEKAI_CRI_SILENT"); g_silent = s && *s && strcmp(s, "0") != 0;
	const char *m = getenv("RESEKAI_CRI_DEVICE_MUTE"); g_device_mute = m && *m && strcmp(m, "0") != 0;
	if (g_device_mute) rs_log("RESEKAI_CRI_DEVICE_MUTE: the audio device gets silence (mix, capture and clock run as usual)");
	const char *dump = getenv("RESEKAI_CRI_DUMP"); if (dump && *dump && !g_dump) { g_dump = fopen(dump, "wb"); rs_log("writing the mix to %s", dump); }
	const char *spdump = getenv("RESEKAI_CRI_SPATIAL_DUMP"); if (spdump && *spdump && !g_spdump) { g_spdump = fopen(spdump, "wb"); rs_log("writing the output after spatial audio to %s", spdump); }
	if (!g_silent && start_coreaudio()) return;
	g_thread_stop = 0;
	if (pthread_create(&g_thread, NULL, null_output, NULL) == 0) g_thread_on = 1;
	rs_log("%s: mixing at %d Hz with no audio device", g_silent ? "RESEKAI_CRI_SILENT" : "no audio output", g_rate);
}
static void stop_output(void) {
	if (g_au) rs_log("device callbacks: %lu, %lu over half their buffer, longest %.2f ms (lock wait %.2f ms, mixing %.2f ms); longest lock hold %.2f ms by %s",
		g_cb_count, g_cb_late, g_cb_max_ns / 1e6, g_wait_max_ns / 1e6, g_work_max_ns / 1e6, g_hold_max_ns / 1e6, g_hold_fn ? g_hold_fn : "-");
	if (g_au) { AudioOutputUnitStop(g_au); AudioUnitUninitialize(g_au); AudioComponentInstanceDispose(g_au); g_au = NULL; }
	if (g_thread_on) { g_thread_stop = 1; pthread_join(g_thread, NULL); g_thread_on = 0; }
}

// ---- library set-up -------------------------------------------------------------------------------------------
RS_API int32_t rs_criFsUnity_IsInitialized(void) { return g_fs_init; }
RS_API void rs_criFsUnity_SetConfigParameters(void) {}
RS_API void rs_criFsUnity_Initialize(void) { g_fs_init = 1; }
RS_API void rs_criFsUnity_Finalize(void) { g_fs_init = 0; }
RS_API int32_t rs_criAtomUnity_IsInitialized(void) { return g_atom_init; }
/* The game's (2.42) argument list. Only the output rate is used. */
RS_API void rs_criAtomUnity_SetConfigParameters(int32_t max_virtual_voices, int32_t max_voice_limit_groups, int32_t max_categories, uint8_t max_aisacs,
		uint8_t max_bus_sends, int32_t max_sequence_events_per_frame, int32_t max_beatsync_callbacks_per_frame, int32_t max_cuelink_callbacks_per_frame,
		int32_t num_standard_memory_voices, int32_t num_standard_streaming_voices, int32_t num_hca_mx_memory_voices, int32_t num_hca_mx_streaming_voices,
		int32_t output_sampling_rate, int32_t num_asr_output_channels, int32_t speaker_mapping, int32_t uses_in_game_preview, float server_frequency,
		int32_t max_parameter_blocks, int32_t categories_per_playback, int32_t max_faders, int32_t num_buses, float max_pitch,
		int32_t sound_renderer_type, int32_t enable_sonicsync_for_common) {
	if (output_sampling_rate >= 8000 && output_sampling_rate <= 192000) g_rate = output_sampling_rate;
	rs_log("config: output rate %d (asked %d), %d voices, server %.0f Hz", g_rate, output_sampling_rate, max_virtual_voices, server_frequency);
}
RS_API void rs_criAtomUnity_SetConfigMonitorParameters(void) {}
RS_API void rs_criAtomUnity_Initialize(void) {
	LOCK(); int was = g_atom_init; g_atom_init = 1; unlock_raw();
	if (!was) start_output();
}
RS_API void rs_criAtomUnity_Finalize(void) {
	stop_output();
	LOCK();
	while (g_npb) pb_remove(g_npb - 1, 0);
	g_atom_init = 0;
	unlock_raw();
}
/* CRI's pause for the app going to the background (iOS only in the game's scripts). Logged; the mix is not paused. */
RS_API void rs_criAtomUnity_Pause(int32_t sw) { rs_log("criAtomUnity_Pause(%d) ignored", sw); }
RS_API uint16_t rs_criAtomUnity_GetNativeParameterId(int32_t id) { return (uint16_t)id; }
RS_API void rs_criAtomUnityEntryPool_Clear(void *pool) { (void)pool; }
static void error_callback(const char *id, uint32_t p1, uint32_t p2, uint32_t *array) { (void)array; rs_log("error %s (%u, %u)", id ? id : "?", p1, p2); }
RS_API void *rs_criWareUnity_GetErrorCallbackFunction(void) { return (void *)error_callback; }
RS_API void rs_criErr_SetCallback(void *cb) { (void)cb; }   /* errors go to our log, never into managed code from the mixer */
RS_API int32_t rs_criWareUnity_GetVersionNumber(void) { return 16843521; }   /* what the game's scripts require */
/* CriWareDecrypter.Initialize: the game hands its key through a callback (the key xor a constant of CRI's scripts). Its
   sound data is not ciphered today (HCA cipher type 0, atom decryption off); if that changes, the key is here for the
   files whose header says type 56. The key is never logged. */
static uint64_t g_hca_key;
RS_API int32_t rs_CRIWARE6B3B300F(int32_t atom, int32_t mana, void *cb, void *obj) {
	uint64_t key = 0;
	if (atom && cb) key = ((uint64_t (*)(void *))cb)(obj) ^ 0x00D47EB533AEF7E5ull;
	LOCK(); g_hca_key = key; unlock_raw();
	rs_log("decrypter init (atom %d, mana %d)%s", atom, mana, key ? ": key taken for ciphered HCA" : "");
	return 0;
}
RS_API void rs_criAtomEx_SetRandomSeed(uint32_t seed) { LOCK(); g_rng = seed ? seed : 1; unlock_raw(); }
static int32_t install_acf(rs_acf *acf, const char *what) {
	if (!acf) { rs_log("cannot read ACF %s", what); return 0; }
	LOCK(); rs_acf *old = g_acf; g_acf = acf; unlock_raw();
	rs_acf_free(old);
	rs_log("ACF %s: %d AISAC controls, %d global AISACs", what, acf->nctrls, acf->nglobals);
	return 1;
}
RS_API int32_t rs_criAtomEx_RegisterAcfFile(void *binder, const char *path, void *work, int32_t size) {
	(void)binder; (void)work; (void)size;
	FILE *f = path ? fopen(path, "rb") : NULL;
	if (!f) { rs_log("ACF not found: %s", path ? path : "(null)"); return 0; }
	fseek(f, 0, SEEK_END); long n = ftell(f); fseek(f, 0, SEEK_SET);
	uint8_t *d = n > 0 ? malloc((size_t)n) : NULL; size_t got = d ? fread(d, 1, (size_t)n, f) : 0; fclose(f);
	rs_acf *acf = (d && got == (size_t)n) ? rs_acf_open(d, (size_t)n) : NULL;
	free(d);
	return install_acf(acf, path);
}
RS_API int32_t rs_criAtomEx_RegisterAcfData(const void *data, int32_t size, void *work, int32_t wsize) {
	(void)work; (void)wsize;
	if (!data || size <= 0) return 0;
	return install_acf(rs_acf_open((const uint8_t *)data, (size_t)size), "(memory)");
}
RS_API void rs_criAtomEx_UnregisterAcf(void) {
	LOCK(); rs_acf *old = g_acf; g_acf = NULL; unlock_raw();
	rs_acf_free(old);
}
RS_API uint32_t rs_criAtomExAcf_GetAisacControlIdByName(const char *name) {
	uint32_t r = 0xFFFFFFFFu;
	LOCK(); int id = rs_acf_find_control(g_acf, name); if (id >= 0) r = (uint32_t)id; unlock_raw();
	return r;
}

/* Handles C# needs to exist but whose features are not implemented (3D, tweens, other voice pools, ...). */
static void *dummy(const char *what) { static int said[16]; static const char *names[16]; int k = 0;
	for (; k < 16 && names[k] && strcmp(names[k], what); k++) {}
	if (k < 16 && !said[k]) { names[k] = what; said[k] = 1; rs_log("%s: placeholder handle, no effect", what); }
	return calloc(1, 256); }
RS_API void *rs_criAtomEx3dListener_Create(void) { return dummy("3D listener"); }
RS_API void rs_criAtomEx3dListener_Destroy(void *h) { free(h); }
RS_API void *rs_criAtomEx3dSource_Create(void) { return dummy("3D source"); }
RS_API void rs_criAtomEx3dSource_Destroy(void *h) { free(h); }
RS_API void *rs_criAtomEx3dRegion_Create(void) { return dummy("3D region"); }
RS_API void rs_criAtomEx3dRegion_Destroy(void *h) { free(h); }
RS_API void *rs_criAtomEx3dTransceiver_Create(void) { return dummy("3D transceiver"); }
RS_API void rs_criAtomEx3dTransceiver_Destroy(void *h) { free(h); }
RS_API void *rs_criAtomExTween_Create(void) { return dummy("tween"); }
RS_API void rs_criAtomExTween_Destroy(void *h) { free(h); }
RS_API void *rs_criAtomExVoicePool_AllocateWaveVoicePool(void) { return dummy("wave voice pool"); }
RS_API void *rs_criAtomExVoicePool_AllocateRawPcmVoicePool(void) { return dummy("raw PCM voice pool"); }

// ---- ACB ------------------------------------------------------------------------------------------------------
static rs_acb *register_acb(rs_acb *a, const char *what) {
	if (!a) { rs_log("cannot read cue sheet %s", what); return NULL; }
	LOCK(); int ok = add_obj((void **)g_acbs, a); unlock_raw();
	if (!ok) { rs_log("too many cue sheets"); rs_acb_free(a); return NULL; }
	rs_log("cue sheet %s: %d cues", what, a->ncues);
	return a;
}
RS_API void *rs_criAtomExAcb_LoadAcbData(const void *data, int32_t size, void *awb_binder, const char *awb_path, void *work, int32_t wsize) {
	(void)awb_binder; (void)work; (void)wsize;
	if (!data || size <= 0) return NULL;
	rs_acb *a = register_acb(rs_acb_open(data, (size_t)size, awb_path && *awb_path ? awb_path : NULL), awb_path && *awb_path ? awb_path : "(memory)");
	/* RESEKAI_CRI_SAVE_ACB=<dir>: keep a copy of each cue sheet loaded from memory, named after its first cue (tests) */
	const char *dir = getenv("RESEKAI_CRI_SAVE_ACB");
	if (a && dir && *dir && a->ncues > 0) {
		char path[1024]; snprintf(path, sizeof path, "%s/%s.acb", dir, a->cues[0].name);
		FILE *f = fopen(path, "wb"); if (f) { fwrite(data, 1, (size_t)size, f); fclose(f); }
	}
	if (a && a->ncues > 0) rs_log("  first cue %s, %zu bytes%s", a->cues[0].name, (size_t)size, a->awb ? ", streaming AWB" : "");
	return a;
}
RS_API void *rs_criAtomExAcb_LoadAcbFile(void *binder, const char *path, void *awb_binder, const char *awb_path, void *work, int32_t wsize) {
	(void)binder; (void)awb_binder; (void)work; (void)wsize;
	FILE *f = path ? fopen(path, "rb") : NULL;
	if (!f) { rs_log("cue sheet not found: %s", path ? path : "(null)"); return NULL; }
	fseek(f, 0, SEEK_END); long n = ftell(f); fseek(f, 0, SEEK_SET);
	uint8_t *d = n > 0 ? malloc(n) : NULL; size_t got = d ? fread(d, 1, n, f) : 0; fclose(f);
	rs_acb *a = (d && got == (size_t)n) ? rs_acb_open(d, n, awb_path && *awb_path ? awb_path : NULL) : NULL;
	free(d);
	return register_acb(a, path);
}
RS_API void rs_criAtomExAcb_Release(void *h) {
	LOCK();
	int i = FIND(g_acbs, h);
	if (i >= 0) {
		stop_where(NULL, g_acbs[i]);
		for (int k = 0; k < MAXOBJ; k++) if (g_players[k] && g_players[k]->acb == g_acbs[i]) { g_players[k]->acb = NULL; g_players[k]->cue = -1; }
		rs_acb_free(g_acbs[i]); g_acbs[i] = NULL;
	}
	unlock_raw();
}
RS_API int32_t rs_criAtomExAcb_GetNumCues(void *h) { LOCK(); rs_acb *a = acb_of(h); int n = a ? a->ncues : -1; unlock_raw(); return n; }

/* CriAtomExCueInfo with the default values CRI's plugin reports for a plain cue (measured; 64-bit layout, 182 bytes); id, name, user data, length and
   the number of waveforms are put in per cue, and the
   game variable's name (a pointer into CRI's library in the original) points to an empty string. Categories stay "none" (0xFFFF): the ACF's categories are not read. */
static const uint8_t cueinfo_template[182] = {
	0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,
	0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,
	0xff,0xff,0xff,0xff,0xff,0xff,0xff,0xff,0xff,0xff,0xff,0xff,0xff,0xff,0xff,0xff,
	0xff,0xff,0xff,0xff,0xff,0xff,0xff,0xff,0xff,0xff,0xff,0xff,0xff,0xff,0xff,0xff,
	0xff,0xff,0x00,0x00,0x01,0x00,0x01,0x00,0x00,0x01,0x00,0x64,0x00,0x00,0x00,0x00,
	0x00,0x00,0xb4,0x43,0x00,0x00,0xb4,0x43,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,
	0x00,0x00,0xf0,0x41,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,
	0x00,0x00,0x00,0x00,0xff,0xff,0xff,0xff,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,
	0x00,0x00,0x00,0x00,0xff,0xff,0xff,0xff,0xff,0xff,0xff,0xff,0xff,0xff,0xff,0xff,
	0xff,0xff,0xff,0xff,0xff,0xff,0xff,0xff,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,
	0xff,0xff,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x80,0x3f,0x00,0x00,0x00,0x00,
	0x00,0x00,0x00,0x00,0xff,0xff, };
static int fill_cueinfo(rs_acb *a, int i, uint8_t *out) {
	if (!a || i < 0 || i >= a->ncues || !out) return 0;
	static const char empty[] = "";
	memcpy(out, cueinfo_template, sizeof cueinfo_template);
	int32_t id = a->cues[i].id; int64_t len = a->cues[i].length_ms; const char *name = a->cues[i].name, *ud = empty;
	uint16_t nw = (uint16_t)(a->cues[i].waves > 0 ? a->cues[i].waves : 1);
	memcpy(out + 0, &id, 4); memcpy(out + 8, &name, 8); memcpy(out + 16, &ud, 8); memcpy(out + 152, &ud, 8);   /* 152: game variable name */
	 memcpy(out + 24, &len, 8); memcpy(out + 70, &nw, 2);
	if (a->cues[i].limit > 0) { int16_t lim = (int16_t)a->cues[i].limit; memcpy(out + 64, &lim, 2); }
	return 1;
}
RS_API int32_t rs_criAtomExAcb_GetCueInfoByIndex(void *h, int32_t index, void *info) {
	LOCK(); int r = fill_cueinfo(acb_of(h), index, info); unlock_raw(); return r;
}
RS_API int32_t rs_criAtomExAcb_GetCueInfoByName(void *h, const char *name, void *info) {
	LOCK(); rs_acb *a = acb_of(h); int r = a && name ? fill_cueinfo(a, rs_acb_find(a, name), info) : 0; unlock_raw(); return r;
}
static int cue_by_id(rs_acb *a, int id) { if (a) for (int i = 0; i < a->ncues; i++) if (a->cues[i].id == id) return i; return -1; }
RS_API int32_t rs_criAtomExAcb_GetCueInfoById(void *h, int32_t id, void *info) {
	LOCK(); rs_acb *a = acb_of(h); int r = fill_cueinfo(a, cue_by_id(a, id), info); unlock_raw(); return r;
}
RS_API int32_t rs_criAtomExAcb_ExistsName(void *h, const char *name) {
	LOCK(); rs_acb *a = acb_of(h); int r = a && name && rs_acb_find(a, name) >= 0; unlock_raw(); return r;
}
RS_API int32_t rs_criAtomExAcb_ExistsId(void *h, int32_t id) { LOCK(); int r = cue_by_id(acb_of(h), id) >= 0; unlock_raw(); return r; }
static uint32_t encode_to_format(int enc) {
	switch (enc) {
	case 0: return 1u;   /* ADX */
	case 1: return 6u;   /* RAW_PCM */
	case 2: return 3u;   /* HCA */
	case 6: return 4u;   /* HCA_MX */
	default: return 0u;
	}
}
static int fill_waveinfo(rs_acb *a, int cue, uint8_t *out) {
	if (!a || cue < 0 || cue >= a->ncues || !out) return 0;
	rs_wave w[1]; uint32_t rng = 1;
	if (rs_acb_waves(a, cue, w, 1, &rng) < 1) return 0;
	memset(out, 0, 32);
	int32_t wid = w[0].awb_id, sr = w[0].rate, ch = w[0].channels, st = w[0].streaming ? 1 : 0;
	uint32_t fmt = encode_to_format(w[0].encode); int64_t ns = w[0].samples;
	memcpy(out + 0, &wid, 4); memcpy(out + 4, &fmt, 4); memcpy(out + 8, &sr, 4);
	memcpy(out + 12, &ch, 4); memcpy(out + 16, &ns, 8); memcpy(out + 24, &st, 4);
	return 1;
}
RS_API int32_t rs_criAtomExAcb_GetWaveformInfoByName(void *h, const char *name, void *info) {
	LOCK(); rs_acb *a = acb_of(h); int r = a && name ? fill_waveinfo(a, rs_acb_find(a, name), info) : 0; unlock_raw(); return r;
}
RS_API int32_t rs_criAtomExAcb_GetWaveformInfoById(void *h, int32_t id, void *info) {
	LOCK(); rs_acb *a = acb_of(h); int r = fill_waveinfo(a, cue_by_id(a, id), info); unlock_raw(); return r;
}

// ---- players --------------------------------------------------------------------------------------------------
RS_API void *rs_criAtomExPlayer_Create(void *config, void *work, int32_t size) {
	(void)config; (void)work; (void)size;
	rs_player *p = calloc(1, sizeof *p); if (!p) return NULL;
	p->magic = M_PLAYER; p->cue = -1; p->vol = 1; p->loop = RS_LOOP_DATA; p->ratio = 1;
	LOCK(); int ok = add_obj((void **)g_players, p); unlock_raw();
	if (!ok) { free(p); rs_log("too many players"); return NULL; }
	return p;
}
RS_API void rs_criAtomExPlayer_Destroy(void *h) {
	LOCK();
	int i = FIND(g_players, h);
	if (i >= 0) {
		rs_player *p = g_players[i]; stop_where(p, NULL);
		for (int k = 0; k < MAXOBJ; k++) if (g_ans[k] && g_ans[k]->player == p) g_ans[k]->player = NULL;
		g_players[i] = NULL; p->magic = 0; free(p);
	}
	unlock_raw();
}
#define WITH_PLAYER(h, body) do { LOCK(); rs_player *p = player_of(h); if (p) { body; } unlock_raw(); } while (0)
RS_API void rs_criAtomExPlayer_AttachFader(void *h, void *c, void *w, int32_t s) { (void)c; (void)w; (void)s; WITH_PLAYER(h, p->has_fader = 1); }
RS_API void rs_criAtomExPlayer_DetachFader(void *h) { WITH_PLAYER(h, p->has_fader = 0); }
RS_API void rs_criAtomExPlayer_SetSoundRendererType(void *h, int32_t t) { WITH_PLAYER(h, p->renderer = t); }
RS_API void rs_criAtomExPlayer_SetVolume(void *h, float v) { WITH_PLAYER(h, p->vol = v); }
RS_API void rs_criAtomExPlayer_SetPitch(void *h, float cents) { WITH_PLAYER(h, p->pitch = cents); }
RS_API void rs_criAtomExPlayer_SetAisacControlById(void *h, uint16_t id, float v) { WITH_PLAYER(h, player_set_aisac(p, id, v)); }
RS_API void rs_criAtomExPlayer_SetAisacControlByName(void *h, const char *name, float v) {
	LOCK();
	rs_player *p = player_of(h);
	if (p && name) {
		int id = rs_acf_find_control(g_acf, name);
		if (id >= 0) player_set_aisac(p, (uint16_t)id, v);
		else plog_once("AISAC control not found: %s", name);
	}
	unlock();
}
RS_API void rs_criAtomExPlayer_SetVoicePriority(void *h, int32_t v) { WITH_PLAYER(h, p->priority = v); }
RS_API void rs_criAtomExPlayer_LimitLoopCount(void *h, int32_t n) { WITH_PLAYER(h, p->loop = n); }
/* The game's CriAtomExPlayer.Loop(bool): forced loop or back to what the data says (like the WebGL shim). */
RS_API void rs_CRIWARE2DCDD33E(void *h, int32_t sw) { WITH_PLAYER(h, p->loop = sw ? RS_LOOP_FORCE : RS_LOOP_DATA); }
RS_API void rs_criAtomExPlayer_SetStartTime(void *h, int64_t ms) { WITH_PLAYER(h, p->start_ms = ms); }
RS_API void rs_criAtomExPlayer_SetFadeInTime(void *h, int32_t ms) { WITH_PLAYER(h, p->fade_in = ms); }
RS_API void rs_criAtomExPlayer_SetFadeOutTime(void *h, int32_t ms) { WITH_PLAYER(h, p->fade_out = ms); }
RS_API int32_t rs_criAtomExPlayer_IsFading(void *h) {
	int r = 0;
	WITH_PLAYER(h, { for (int i = 0; i < g_npb; i++) if (g_pb[i]->player == p && (g_pb[i]->fade_step != 0.0f || g_pb[i]->fading_out)) { r = 1; break; } });
	return r;
}
RS_API void rs_criAtomExPlayer_ResetFaderParameters(void *h) { WITH_PLAYER(h, p->fade_in = 0; p->fade_out = 0); }
RS_API void rs_criAtomExPlayer_SetVoicePoolIdentifier(void *h, uint32_t id) { WITH_PLAYER(h, p->pool = id); }
/* Parameter 0 is the time stretch ratio (BGMPlayer: 1 / speed); it only acts in a voice pool with the time stretch attached. */
RS_API void rs_criAtomExPlayer_SetDspParameter(void *h, int32_t id, float v) { WITH_PLAYER(h, if (id == 0) p->ratio = v); }
RS_API void *rs_criAtomExPlayer_GetPlayerParameter(void *h) { return h; }
/* Only the loop count is ever removed (CriAtomExPlayer.Loop(false) in CRI's own scripts). */
RS_API void rs_criAtomExPlayerParameter_RemoveParameter(void *h, uint32_t id) { WITH_PLAYER(h, if (id == 0) p->loop = RS_LOOP_DATA); }
RS_API void rs_criAtomExPlayer_ResetParameters(void *h) { WITH_PLAYER(h, p->vol = 1; p->pitch = 0; p->loop = RS_LOOP_DATA; p->ratio = 1; p->start_ms = 0; p->naisac = 0); }

static int find_cue_any(const char *name, rs_acb **out) {
	for (int i = MAXOBJ - 1; i >= 0; i--) if (g_acbs[i]) { int c = rs_acb_find(g_acbs[i], name); if (c >= 0) { *out = g_acbs[i]; return c; } }
	return -1;
}
RS_API void rs_criAtomExPlayer_SetCueName(void *h, void *acb, const char *name) {
	LOCK();
	rs_player *p = player_of(h);
	if (p) {
		rs_acb *a = acb ? acb_of(acb) : NULL; int c = -1;
		if (name) c = a ? rs_acb_find(a, name) : find_cue_any(name, &a);
		p->acb = c >= 0 ? a : NULL; p->cue = c;
		if (c < 0) plog("cue not found: %s", name ? name : "(null)");
	}
	unlock();
}
RS_API void rs_criAtomExPlayer_SetCueId(void *h, void *acb, int32_t id) {
	LOCK();
	rs_player *p = player_of(h); rs_acb *a = acb_of(acb);
	if (p) { p->cue = cue_by_id(a, id); p->acb = p->cue >= 0 ? a : NULL; if (p->cue < 0) plog("cue id not found: %d", id); }
	unlock();
}
RS_API void rs_criAtomExPlayer_SetCueIndex(void *h, void *acb, int32_t index) {
	LOCK();
	rs_player *p = player_of(h); rs_acb *a = acb_of(acb);
	if (p) { p->cue = (a && index >= 0 && index < a->ncues) ? index : -1; p->acb = p->cue >= 0 ? a : NULL; }
	unlock_raw();
}

static double speed_of(rs_player *p) {
	rs_pool *pool = p->pool ? pool_by_id(p->pool) : NULL;
	return (pool && pool->stretch && p->ratio > 0.01f) ? 1.0 / p->ratio : 1.0;
}
static void add_aisac(rs_pb *pb, const rs_aisac *a, const char *cue) {
	if (!a->has_vol) return;
	if (pb->naisacs == MAX_PB_AISACS) { plog_once("cue %s: more than %d AISACs, the others do nothing", cue, MAX_PB_AISACS); return; }
	pb->aisacs[pb->naisacs] = *a; pb->aisacs[pb->naisacs++].name = NULL;
}
/* Builds and adds a playback; returns its id, or 0xFFFFFFFF. All under the lock (the decoder set-up and seek take well under
   a few milliseconds), so a cue sheet cannot be released while its data is being read. */
static uint32_t start(void *h, int prepare) {
	LOCK();
	rs_player *p = player_of(h);
	if (!p || !p->acb || p->cue < 0 || g_npb >= MAXPB) { unlock(); if (p) rs_log("start without a cue (or too many playbacks)"); return 0xFFFFFFFFu; }
	rs_acb *a = p->acb; int cue = p->cue;
	rs_wave w[MAXV]; int nw = rs_acb_waves(a, cue, w, MAXV, &g_rng);
	rs_pb *pb = calloc(1, sizeof *pb);
	for (int k = 0; k < nw && pb; k++) {
		size_t len = 0; const uint8_t *d = rs_acb_wave_data(a, &w[k], &len);
		int64_t from = w[k].rate > 0 ? p->start_ms * w[k].rate / 1000 : 0;
		uint64_t kc = g_hca_key ? rs_hca_keycode(g_hca_key, rs_acb_subkey(a, &w[k])) : 0;
		rs_voice *v = d ? rs_voice_open(d, len, from, p->loop, g_rate, speed_of(p), kc) : NULL;
		if (v) {
			int vi = pb->nv;
			if (!vi) pb->rate = rs_voice_rate(v);
			rs_voice_set_pitch(v, p->pitch);
			pb->v[vi] = v;
			pb->vaisac_off[vi] = (uint8_t)pb->naisacs;
			for (int j = 0; j < w[k].nglobal_aisac; j++) {
				const rs_aisac *ga = rs_acf_find_global_aisac(g_acf, w[k].global_aisac[j]);
				if (ga) add_aisac(pb, ga, a->cues[cue].name);
				else plog_once("global AISAC not found: %s (its waveforms play at full volume)", w[k].global_aisac[j]);
			}
			for (int j = 0; j < w[k].nlocal_aisac; j++) {
				int li = w[k].local_aisac[j];
				if (li >= 0 && li < a->nlocals) add_aisac(pb, &a->locals[li], a->cues[cue].name);
			}
			pb->vaisac_cnt[vi] = (uint8_t)(pb->naisacs - pb->vaisac_off[vi]);
			pb->vgain[vi] = pb->vtarg[vi] = eval_voice_aisac(pb, vi, p);
			pb->nv++;
		} else plog("waveform %d of cue %s cannot be played (encoding %d)", k, a->cues[cue].name, w[k].encode);
	}
	if (!pb || !pb->nv) { if (pb) pb_free(pb); unlock(); return 0xFFFFFFFFu; }
	pb->acb = a; a->refs++; pb->cue = cue; pb->player = p; pb->state = PB_PREP; pb->held = prepare; pb->paused = p->paused;
	pb->start_ms = p->start_ms; pb->vol = p->vol; pb->speed = speed_of(p); pb->serial = ++g_serial;
	pb->fade = 1; pb->fade_step = 0;
	if (p->has_fader) {
		/* cross-fade: what this player is playing fades out, the new one fades in; at most two at a time */
		int mine = 0; rs_pb *oldest = NULL;
		for (int i = 0; i < g_npb; i++) if (g_pb[i]->player == p) { mine++; if (!oldest || g_pb[i]->serial < oldest->serial) oldest = g_pb[i]; fade_out(g_pb[i], p->fade_out); }
		if (mine >= 2 && oldest) for (int i = 0; i < g_npb; i++) if (g_pb[i] == oldest) { pb_remove(i, 0); break; }
		if (p->fade_in > 0) { pb->fade = 0; pb->fade_step = (float)(1000.0 / ((double)p->fade_in * g_rate)); }
	}
	do pb->id = g_next_id++; while (pb->id == 0 || pb->id == 0xFFFFFFFFu || pb_by_id(pb->id));
	g_pb[g_npb++] = pb;
	p->ended = 0; p->last_id = pb->id; p->last_time = 0;
	plog("%s #%u: cue %s from %lld ms, mix frame %lld, volume %.2f, speed %.2f%s", prepare ? "prepare" : "start", pb->id, a->cues[cue].name,
		(long long)pb->start_ms, (long long)g_mixframes, pb->vol, pb->speed, p->has_fader ? ", fader" : "");
	uint32_t id = pb->id;
	unlock();
	return id;
}
RS_API uint32_t rs_criAtomExPlayer_Start(void *h) { return start(h, 0); }
RS_API uint32_t rs_criAtomExPlayer_Prepare(void *h) { return start(h, 1); }
RS_API void rs_criAtomExPlayer_Stop(void *h) {
	LOCK();
	rs_player *p = player_of(h);
	if (p) {
		for (int i = 0; i < g_npb; i++) if (g_pb[i]->player == p) plog("stop #%u at %lld ms, mix frame %lld", g_pb[i]->id, (long long)pb_time(g_pb[i]), (long long)g_mixframes);
		for (int i = g_npb - 1; i >= 0; i--) if (g_pb[i]->player == p) {
			if (p->has_fader && p->fade_out > 0 && !g_pb[i]->paused && !g_pb[i]->held && g_pb[i]->state == PB_PLAYING) fade_out(g_pb[i], p->fade_out);
			else pb_remove(i, 0);
		}
		p->ended = 0;
	}
	unlock();
}
RS_API void rs_criAtomExPlayer_StopWithoutReleaseTime(void *h) { WITH_PLAYER(h, stop_where(p, NULL); p->ended = 0); }
static int player_status(rs_player *p) {
	int prep = 0, play = 0;
	for (int i = 0; i < g_npb; i++) if (g_pb[i]->player == p) { if (g_pb[i]->state == PB_PREP) prep = 1; else play = 1; }
	return play ? PL_PLAYING : prep ? PL_PREP : p->ended ? PL_END : PL_STOP;
}
RS_API int32_t rs_criAtomExPlayer_GetStatus(void *h) { int s = PL_STOP; WITH_PLAYER(h, s = player_status(p)); return s; }
RS_API int64_t rs_criAtomExPlayer_GetTime(void *h) {
	int64_t t = 0;
	WITH_PLAYER(h, { rs_pb *b = pb_by_id(p->last_id); t = b ? pb_time(b) : p->ended ? p->last_time : 0; });
	return t;
}
RS_API void rs_criAtomExPlayer_Pause(void *h, int32_t sw) {
	WITH_PLAYER(h, { p->paused = sw ? 1 : 0; for (int i = 0; i < g_npb; i++) if (g_pb[i]->player == p) g_pb[i]->paused = p->paused; });
}
/* mode 0 all, 1 what Pause held, 2 what Prepare held */
RS_API void rs_criAtomExPlayer_Resume(void *h, int32_t mode) {
	WITH_PLAYER(h, {
		if (mode != 2) p->paused = 0;
		for (int i = 0; i < g_npb; i++) if (g_pb[i]->player == p) { if (mode != 2) g_pb[i]->paused = 0; if (mode != 1) g_pb[i]->held = 0; }
	});
}
RS_API int32_t rs_criAtomExPlayer_IsPaused(void *h) { int r = 0; WITH_PLAYER(h, r = p->paused); return r; }
/* Applies the player's current volume, pitch and AISAC controls to its playbacks (one, or all). */
static void update(rs_player *p, uint32_t id, int all) {   /* the speed is fixed when a playback starts */
	for (int i = 0; i < g_npb; i++) if (g_pb[i]->player == p && (all || g_pb[i]->id == id)) {
		rs_pb *pb = g_pb[i];
		pb->vol = p->vol;
		for (int k = 0; k < pb->nv; k++) {
			rs_voice_set_pitch(pb->v[k], p->pitch);
			pb->vtarg[k] = eval_voice_aisac(pb, k, p);
		}
	}
}
RS_API void rs_criAtomExPlayer_Update(void *h, uint32_t id) { WITH_PLAYER(h, update(p, id, 0)); }
RS_API void rs_criAtomExPlayer_UpdateAll(void *h) { WITH_PLAYER(h, update(p, 0, 1)); }

// ---- playbacks ------------------------------------------------------------------------------------------------
#define WITH_PB(id, body) do { LOCK(); rs_pb *b = pb_by_id(id); body; unlock_raw(); } while (0)
RS_API int32_t rs_criAtomExPlayback_GetStatus(uint32_t id) { int s; WITH_PB(id, s = b ? b->state : PB_REMOVED); return s; }
RS_API int64_t rs_criAtomExPlayback_GetTime(uint32_t id) { int64_t t; WITH_PB(id, t = b ? pb_time(b) : -1); return t; }
/* The mixed position. The output device's latency is not taken off: the players restart the song when it is 0.25 s off
   their clock (Bluetooth outputs come close to that) and the recorder indexes captured (mixed) samples by the same clock.
   On a high-latency output the sound is heard that much after the picture (the log names the latency). */
RS_API int64_t rs_criAtomExPlayback_GetTimeSyncedWithAudio(uint32_t id) { return rs_criAtomExPlayback_GetTime(id); }
/* Only in the game's own CRI build. The scale stays 1: the players already run Unity's time at the playback speed. */
RS_API void rs_criAtomExPlayback_GetTimeAndScaleSyncedWithAudio(uint32_t id, int64_t *t, float *scale) {
	int64_t v = rs_criAtomExPlayback_GetTimeSyncedWithAudio(id); if (t) *t = v; if (scale) *scale = 1.0f;
}
RS_API float rs_criAtomExPlayback_GetAudioSyncedTimeScale(uint32_t id) { (void)id; return 1.0f; }
RS_API int32_t rs_criAtomExPlayback_GetNumPlayedSamples(uint32_t id, int64_t *samples, int32_t *rate) {
	int ok = 0;
	WITH_PB(id, if (b && b->state == PB_PLAYING && b->nv) { ok = 1; if (samples) *samples = (int64_t)(b->start_ms * b->rate / 1000 + rs_voice_consumed(b->v[0])); if (rate) *rate = (int32_t)b->rate; });
	if (!ok) { if (samples) *samples = -1; if (rate) *rate = -1; }
	return ok;
}
RS_API void rs_criAtomExPlayback_Stop(uint32_t id) {
	LOCK();
	for (int i = 0; i < g_npb; i++) if (g_pb[i]->id == id) {
		rs_player *p = g_pb[i]->player;
		if (p && p->has_fader && p->fade_out > 0 && g_pb[i]->state == PB_PLAYING && !g_pb[i]->paused) fade_out(g_pb[i], p->fade_out); else pb_remove(i, 0);
		break;
	}
	unlock_raw();
}
RS_API void rs_criAtomExPlayback_StopWithoutReleaseTime(uint32_t id) {
	LOCK(); for (int i = 0; i < g_npb; i++) if (g_pb[i]->id == id) { pb_remove(i, 0); break; } unlock_raw();
}
RS_API void rs_criAtomExPlayback_Pause(uint32_t id, int32_t sw) { WITH_PB(id, if (b) b->paused = sw ? 1 : 0); }
RS_API void rs_criAtomExPlayback_Resume(uint32_t id, int32_t mode) { WITH_PB(id, if (b) { if (mode != 2) b->paused = 0; if (mode != 1) b->held = 0; }); }
RS_API int32_t rs_criAtomExPlayback_IsPaused(uint32_t id) { int r; WITH_PB(id, r = b ? (b->paused || b->held) : 0); return r; }

// ---- buses and voice pools ------------------------------------------------------------------------------------
RS_API void rs_criAtomExAsr_SetBusVolumeByName(const char *name, float v) {
	if (name && !strcmp(name, "MasterOut")) { LOCK(); g_master = v; unlock_raw(); }
	else { static int said; if (!said++) rs_log("bus volume for %s ignored (only MasterOut is mixed)", name ? name : "?"); }
}
/* ReSekaiAudio's whole-mix pause: nothing advances while it is on. */
RS_API void rs_criAtomExAsr_PauseOutputVoice(int32_t sw) {
	LOCK(); g_outpause = sw ? 1 : 0; int64_t f = g_mixframes; unlock_raw();
	rs_log("output %s at mix frame %lld", sw ? "paused" : "resumed", (long long)f);
}
RS_API void *rs_criAtomExVoicePool_AllocateStandardVoicePool(const uint32_t *config, void *work, int32_t size) {
	(void)work; (void)size;
	rs_pool *p = calloc(1, sizeof *p); if (!p) return NULL;
	p->magic = M_POOL; p->id = config ? config[0] : 0;
	LOCK(); int ok = add_obj((void **)g_pools, p); unlock_raw();
	if (!ok) { free(p); return NULL; }
	return p;
}
RS_API void rs_criAtomExVoicePool_AttachDspTimeStretch(void *h, void *c, void *w, int32_t s) {
	(void)c; (void)w; (void)s;
	LOCK(); int i = FIND(g_pools, h); if (i >= 0) g_pools[i]->stretch = 1; unlock_raw();
}
RS_API void rs_criAtomExVoicePool_Free(void *h) {
	LOCK(); int i = FIND(g_pools, h); if (i >= 0) { free(g_pools[i]); g_pools[i] = NULL; } unlock_raw();
}

// ---- output analyzers -----------------------------------------------------------------------------------------
/* config: enableLevelmeter, enableSpectrumAnalyzer, enablePcmCapture, enablePcmCaptureCallback, numBands, numCapturedPcmSamples (4-byte each) */
RS_API void *rs_criAtomExOutputAnalyzer_Create(const int32_t *c) {
	rs_an *a = calloc(1, sizeof *a); if (!a) return NULL;
	a->magic = M_AN;
	if (c) { a->level = c[0]; a->spectrum = c[1]; a->pcm = c[2]; a->pcm_cb = c[3]; a->bands = c[4]; a->nsamp = c[5]; }
	if (a->bands < 0) a->bands = 0; if (a->bands > 512) a->bands = 512;
	if (a->nsamp <= 0) a->nsamp = 4096; if (a->nsamp > WIN) a->nsamp = WIN;
	if (a->pcm_cb) { a->ql = calloc(QCAP, sizeof(float)); a->qr = calloc(QCAP, sizeof(float)); }
	a->pcmout[0] = calloc(WIN, sizeof(float)); a->pcmout[1] = calloc(WIN, sizeof(float));
	LOCK(); int ok = add_obj((void **)g_ans, a); unlock_raw();
	if (!ok) { free(a->ql); free(a->qr); free(a->pcmout[0]); free(a->pcmout[1]); free(a); return NULL; }
	return a;
}
RS_API void rs_criAtomExOutputAnalyzer_Destroy(void *h) {
	LOCK();
	int i = FIND(g_ans, h);
	if (i >= 0) { rs_an *a = g_ans[i]; g_ans[i] = NULL; a->magic = 0; free(a->ql); free(a->qr); free(a->pcmout[0]); free(a->pcmout[1]); free(a); }
	unlock_raw();
}
RS_API void rs_criAtomExOutputAnalyzer_AttachExPlayer(void *h, void *player) {
	LOCK(); rs_an *a = an_of(h); rs_player *p = player_of(player); if (a && p) { a->player = p; a->bus = 0; } unlock_raw();
}
RS_API void rs_criAtomExOutputAnalyzer_DetachExPlayer(void *h, void *player) {
	LOCK(); rs_an *a = an_of(h); if (a && (void *)a->player == player) a->player = NULL; unlock_raw();
}
RS_API void rs_criAtomExOutputAnalyzer_AttachDspBusByName(void *h, const char *name) {
	if (name && strcmp(name, "MasterOut")) rs_log("analyzer on bus %s: given the whole mix (only MasterOut is mixed)", name);
	LOCK(); rs_an *a = an_of(h); if (a) { a->bus = 1; a->player = NULL; a->qhead = a->qcount = 0; } unlock_raw();
}
RS_API void rs_criAtomExOutputAnalyzer_DetachDspBusByName(void *h, const char *name) {
	(void)name; LOCK(); rs_an *a = an_of(h); if (a) a->bus = 0; unlock_raw();
}
/* Hands the queued sound to the callback in pieces of at most 512 frames (the managed side's buffers are float[512]).
   The lock is not held during the callback; the analyzer is looked up again for every piece. */
RS_API void rs_criAtomExOutputAnalyzer_ExecuteQueuedPcmCapturerCallbacks(void *h, void (*cb)(float *, float *, int32_t, int32_t)) {
	float l[512], r[512];
	if (!cb) return;
	for (int guard = 0; guard < 1000; guard++) {
		int n = 0;
		LOCK();
		rs_an *a = an_of(h);
		if (a && a->ql) {
			n = a->qcount < 512 ? a->qcount : 512;
			for (int i = 0; i < n; i++) { l[i] = a->ql[(a->qhead + i) % QCAP]; r[i] = a->qr[(a->qhead + i) % QCAP]; }
			a->qhead = (a->qhead + n) % QCAP; a->qcount -= n;
		}
		unlock_raw();
		if (!n) break;
		cb(l, r, 2, n);
	}
}
static float rms_of(const float *ring, int pos, int n) {
	double s = 0; for (int i = 0; i < n; i++) { float v = ring[(pos - 1 - i + WIN) % WIN]; s += (double)v * v; } return (float)sqrt(s / n);
}
RS_API float rs_criAtomExOutputAnalyzer_GetRms(void *h, int32_t ch) {
	float v = 0; LOCK(); rs_an *a = an_of(h); if (a) v = rms_of(ch ? a->hr : a->hl, a->hpos, 1024); unlock_raw(); return v;
}
static void fft(float *re, float *im, int n) {
	for (int i = 1, j = 0; i < n; i++) { int bit = n >> 1; for (; j & bit; bit >>= 1) j ^= bit; j ^= bit; if (i < j) { float t = re[i]; re[i] = re[j]; re[j] = t; t = im[i]; im[i] = im[j]; im[j] = t; } }
	for (int len = 2; len <= n; len <<= 1) {
		double ang = -2 * M_PI / len; float wr = (float)cos(ang), wi = (float)sin(ang);
		for (int i = 0; i < n; i += len) {
			float cr = 1, ci = 0;
			for (int k = 0; k < len / 2; k++) {
				float ur = re[i + k], ui = im[i + k], vr = re[i + k + len / 2] * cr - im[i + k + len / 2] * ci, vi = re[i + k + len / 2] * ci + im[i + k + len / 2] * cr;
				re[i + k] = ur + vr; im[i + k] = ui + vi; re[i + k + len / 2] = ur - vr; im[i + k + len / 2] = ui - vi;
				float t = cr * wr - ci * wi; ci = cr * wi + ci * wr; cr = t;
			}
		}
	}
}
/* Band levels of the last FFTN frames (mono). The bands divide 0 Hz .. half the sampling rate evenly, as the game expects:
   its music-list bars read bands 2, 5, 8, 10 and 14 of 128 (about 0.4 - 2.6 kHz at 48 kHz); bands spread
   logarithmically from 20 Hz put all of those below 50 Hz and the bars stayed empty. A band's level is the amplitude of
   its loudest bin times the number of bands - the size of an unscaled transform of 2 x bands points - because the game
   draws 20*log10(level) over a 34-36 dB span and hides levels under 0.02: a full-scale sine reads `bands`, ordinary
   music 1 - 50. Levels under 1 are given as 0: the game takes the absolute value of the decibels, so a level sinking
   below 1 would make its bar grow again. The scale of the original library is not known; this one is chosen so that
   the game's bars rise with loudness. */
RS_API float *rs_criAtomExOutputAnalyzer_GetSpectrumLevels(void *h) {
	static float re[FFTN], im[FFTN];
	LOCK();
	rs_an *a = an_of(h); float *out = a ? a->spec : NULL;
	if (a && a->bands > 0) {
		for (int i = 0; i < FFTN; i++) {
			int k = (a->hpos - FFTN + i + WIN) % WIN; float w = 0.5f - 0.5f * (float)cos(2 * M_PI * i / (FFTN - 1));
			re[i] = 0.5f * (a->hl[k] + a->hr[k]) * w; im[i] = 0;
		}
		fft(re, im, FFTN);
		for (int b = 0; b < a->bands; b++) {
			int b0 = (int)((long long)b * (FFTN / 2) / a->bands), b1 = (int)((long long)(b + 1) * (FFTN / 2) / a->bands);
			if (b0 < 1) b0 = 1;   /* not the DC bin */
			if (b1 <= b0) b1 = b0 + 1; if (b1 > FFTN / 2) b1 = FFTN / 2;
			float m = 0; for (int k = b0; k < b1; k++) { float v = sqrtf(re[k] * re[k] + im[k] * im[k]) * 4.0f / FFTN; if (v > m) m = v; }
			m *= (float)a->bands;
			a->spec[b] = m < 1.0f ? 0.0f : m;
		}
	}
	unlock_raw();
	return out;
}
RS_API float *rs_criAtomExOutputAnalyzer_GetPcmData(void *h, int32_t ch) {
	LOCK();
	rs_an *a = an_of(h); float *out = NULL;
	if (a) { int c = ch ? 1 : 0; const float *ring = c ? a->hr : a->hl; out = a->pcmout[c];
		for (int i = 0; i < a->nsamp; i++) out[i] = ring[(a->hpos - a->nsamp + i + WIN) % WIN]; }
	unlock_raw();
	return out;
}
