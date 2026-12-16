// Headphone spatial audio: the mix's left and right channels are two virtual speakers (two mono point sources of Apple's
// AUSpatialMixer, rendered for headphones with the system's HRTF). The players place them every frame: in front of the
// listener, or where the stage is seen from the camera. Measured offline (sessions/sekaimv-mac/spatial, nothing played):
// positive azimuth is to the right; 0.1 ms latency; about 4 us per 512 frames; azimuth jumps are smoothed inside the mixer
// (no step in the output); with distance attenuation on (its default) 16 m are 24 dB quieter, so it is switched off here.
// SP_GAIN from MV 1's song (105 s, plain peak 0.97, spatial/cal.sh): with both speakers on one side the two channels add up
// at one ear, and at -3.5 dB 0.17 % of the samples reached the knee; at -5 dB 0.006 % do (none with the speakers in front),
// and the sound is about 4 dB quieter than the plain mix in front.
//
// Only the device's output goes through this: it runs after the mix and after the analyzers, so lip sync, the recorder's
// capture and exports keep the plain stereo. Never switched on, nothing here runs; switched off, it fades out over 20 ms and
// is skipped again from then on.
#include "rs_spatial.h"
#include <AudioToolbox/AudioToolbox.h>
#include <math.h>
#include <pthread.h>
#include <stdatomic.h>
#include <stdlib.h>
#include <string.h>
#include <time.h>
#include <unistd.h>

#define RS_EXPORT __attribute__((visibility("default")))
#define SP_SLICE 1024
#define SP_GAIN 0.56f           /* -5 dB */
#define SP_KNEE 0.89f           /* -1 dBFS: louder peaks are rounded off instead of clipped */
#define SP_FADE_FRAMES 960.0f   /* switching on or off cross-fades over 20 ms at 48 kHz */

void rs_log(const char *fmt, ...);
int rs_audio_rate(void);

typedef struct {
	AudioUnit au; int rate; double sample_time;
	float in[2][SP_SLICE], out[2][SP_SLICE];
} sp_unit;

static pthread_mutex_t sp_mx = PTHREAD_MUTEX_INITIALIZER;   /* held by the audio thread while it renders (try-lock only) */
static sp_unit *sp;                                          /* made on the first switch-on; replaced only if the output rate changes */
static atomic_int sp_on, sp_live;                            /* wanted on; the audio thread still has work (on, or fading out) */
static float sp_wet;                                         /* audio thread: 0 plain .. 1 spatial */
static _Atomic float sp_az[2] = { -30.0f, 30.0f }, sp_el[2];
static atomic_uint sp_rev = 1; static unsigned sp_applied_rev;
static int sp_head; static int32_t sp_head_status = 1;      /* 1: never asked, 2: ignored in a test run, else the OSStatus */
static atomic_ullong sp_frames, sp_limited, sp_errors, sp_busy, sp_max_ns;

static OSStatus sp_feed(void *ref, AudioUnitRenderActionFlags *flags, const AudioTimeStamp *ts, UInt32 bus, UInt32 n, AudioBufferList *io) {
	(void)flags; (void)ts;
	sp_unit *u = ref;
	if (bus > 1 || n > SP_SLICE || !io || io->mNumberBuffers < 1 || !io->mBuffers[0].mData) return kAudio_ParamError;
	memcpy(io->mBuffers[0].mData, u->in[bus], n * sizeof(float));
	return noErr;
}

static int sp_try(OSStatus e, const char *what) {
	if (e != noErr) rs_log("spatial audio: %s failed (%d)", what, (int)e);
	return e == noErr;
}

static sp_unit *sp_create(int rate) {
	AudioComponentDescription d = { kAudioUnitType_Mixer, kAudioUnitSubType_SpatialMixer, kAudioUnitManufacturer_Apple, 0, 0 };
	AudioComponent c = AudioComponentFindNext(NULL, &d);
	sp_unit *u = calloc(1, sizeof *u);
	if (!u) return NULL;
	u->rate = rate;
	if (!c || AudioComponentInstanceNew(c, &u->au) != noErr) { rs_log("spatial audio: no AUSpatialMixer"); free(u); return NULL; }
	AudioStreamBasicDescription f = { 0 };
	f.mSampleRate = rate; f.mFormatID = kAudioFormatLinearPCM;
	f.mFormatFlags = kAudioFormatFlagIsFloat | kAudioFormatFlagIsPacked | kAudioFormatFlagIsNonInterleaved;
	f.mBytesPerPacket = 4; f.mFramesPerPacket = 1; f.mBytesPerFrame = 4; f.mChannelsPerFrame = 1; f.mBitsPerChannel = 32;
	UInt32 two = 2, mode = kSpatialMixerSourceMode_PointSource, slice = SP_SLICE;
	UInt32 flags = kSpatialMixerRenderingFlags_InterAuralDelay;   /* no distance attenuation: the camera's distance must not change the loudness */
	int ok = sp_try(AudioUnitSetProperty(u->au, kAudioUnitProperty_ElementCount, kAudioUnitScope_Input, 0, &two, sizeof two), "two inputs");
	const char *algo_name = "headphones";
	for (UInt32 b = 0; ok && b < 2; b++) {
		UInt32 algo = kSpatializationAlgorithm_UseOutputType;
		ok = sp_try(AudioUnitSetProperty(u->au, kAudioUnitProperty_StreamFormat, kAudioUnitScope_Input, b, &f, sizeof f), "input format");
		if (ok && AudioUnitSetProperty(u->au, kAudioUnitProperty_SpatializationAlgorithm, kAudioUnitScope_Input, b, &algo, sizeof algo) != noErr) {
			algo = kSpatializationAlgorithm_HRTFHQ; algo_name = "HRTFHQ";   /* systems without the output-type rendering */
			ok = sp_try(AudioUnitSetProperty(u->au, kAudioUnitProperty_SpatializationAlgorithm, kAudioUnitScope_Input, b, &algo, sizeof algo), "algorithm");
		}
		ok = ok && sp_try(AudioUnitSetProperty(u->au, kAudioUnitProperty_SpatialMixerSourceMode, kAudioUnitScope_Input, b, &mode, sizeof mode), "point source");
		ok = ok && sp_try(AudioUnitSetProperty(u->au, kAudioUnitProperty_SpatialMixerRenderingFlags, kAudioUnitScope_Input, b, &flags, sizeof flags), "rendering flags");
		AURenderCallbackStruct cb = { sp_feed, u };
		ok = ok && sp_try(AudioUnitSetProperty(u->au, kAudioUnitProperty_SetRenderCallback, kAudioUnitScope_Input, b, &cb, sizeof cb), "input callback");
	}
	f.mChannelsPerFrame = 2;
	ok = ok && sp_try(AudioUnitSetProperty(u->au, kAudioUnitProperty_StreamFormat, kAudioUnitScope_Output, 0, &f, sizeof f), "output format");
	if (ok && strcmp(algo_name, "headphones") == 0) {
		UInt32 type = kSpatialMixerOutputType_Headphones;
		ok = sp_try(AudioUnitSetProperty(u->au, kAudioUnitProperty_SpatialMixerOutputType, kAudioUnitScope_Global, 0, &type, sizeof type), "headphone output");
	}
	ok = ok && sp_try(AudioUnitSetProperty(u->au, kAudioUnitProperty_MaximumFramesPerSlice, kAudioUnitScope_Global, 0, &slice, sizeof slice), "slice size");
	ok = ok && sp_try(AudioUnitInitialize(u->au), "initialize");
	for (UInt32 b = 0; ok && b < 2; b++) AudioUnitSetParameter(u->au, kSpatialMixerParam_Distance, kAudioUnitScope_Input, b, 1.0f, 0);
	if (!ok) { AudioComponentInstanceDispose(u->au); free(u); return NULL; }
	rs_log("spatial audio: AUSpatialMixer at %d Hz (%s), two point sources", rate, algo_name);
	return u;
}

static void sp_free(sp_unit *u) {
	if (!u) return;
	AudioUnitUninitialize(u->au); AudioComponentInstanceDispose(u->au); free(u);
}

/* Head tracking with AirPods' motion sensors (macOS 12.3+): a second rotation on top of the placement. Caller holds sp_mx.
   Offline (spatial/probe4.c): accepted on an initialized unit, ~6 ms, output unchanged without AirPods; the mixer starts a
   RelativeMotion media session, and no privacy check shows in the system log. Whether it follows a head is untried. */
static void sp_apply_head(int on) {
	if (!sp) return;
	OSStatus e = kAudioUnitErr_InvalidProperty;
	if (__builtin_available(macOS 12.3, *)) {
		UInt32 v = on ? 1 : 0;
		e = AudioUnitSetProperty(sp->au, kAudioUnitProperty_SpatialMixerEnableHeadTracking, kAudioUnitScope_Global, 0, &v, sizeof v);
	}
	if (on || sp_head_status != 1) rs_log("spatial audio: head tracking %s (%d)", on ? "on" : "off", (int)e);
	sp_head_status = (int32_t)e;
}

static inline float sp_round_off(float x, unsigned *hits) {
	float a = fabsf(x);
	if (a <= SP_KNEE) return x;
	(*hits)++;
	float y = SP_KNEE + (1.0f - SP_KNEE) * tanhf((a - SP_KNEE) / (1.0f - SP_KNEE));
	return x < 0 ? -y : y;
}

void rs_spatial_process(float *l, float *r, int n, int rate) {
	if (!atomic_load_explicit(&sp_live, memory_order_acquire)) return;
	if (pthread_mutex_trylock(&sp_mx) != 0) { atomic_fetch_add(&sp_busy, 1); return; }   /* being switched: this buffer stays plain */
	sp_unit *u = sp;
	if (!u || u->rate != rate) { pthread_mutex_unlock(&sp_mx); return; }
	uint64_t t0 = clock_gettime_nsec_np(CLOCK_UPTIME_RAW);
	unsigned rev = atomic_load(&sp_rev);
	if (rev != sp_applied_rev) {
		for (UInt32 b = 0; b < 2; b++) {
			AudioUnitSetParameter(u->au, kSpatialMixerParam_Azimuth, kAudioUnitScope_Input, b, atomic_load(&sp_az[b]), 0);
			AudioUnitSetParameter(u->au, kSpatialMixerParam_Elevation, kAudioUnitScope_Input, b, atomic_load(&sp_el[b]), 0);
		}
		sp_applied_rev = rev;
	}
	int on = atomic_load(&sp_on);
	unsigned hits = 0;
	const float step = 1.0f / SP_FADE_FRAMES;
	for (int off = 0; off < n; off += SP_SLICE) {
		int k = n - off < SP_SLICE ? n - off : SP_SLICE;
		memcpy(u->in[0], l + off, sizeof(float) * k); memcpy(u->in[1], r + off, sizeof(float) * k);
		struct { AudioBufferList list; AudioBuffer second; } out;
		out.list.mNumberBuffers = 2;
		out.list.mBuffers[0] = (AudioBuffer){ 1, (UInt32)(sizeof(float) * k), u->out[0] };
		out.list.mBuffers[1] = (AudioBuffer){ 1, (UInt32)(sizeof(float) * k), u->out[1] };
		AudioTimeStamp ts = { 0 }; ts.mSampleTime = u->sample_time; ts.mFlags = kAudioTimeStampSampleTimeValid;
		u->sample_time += k;
		AudioUnitRenderActionFlags fl = 0;
		if (AudioUnitRender(u->au, &fl, &ts, 0, (UInt32)k, &out.list) != noErr) { atomic_fetch_add(&sp_errors, 1); continue; }   /* that slice stays plain */
		const float *wl = out.list.mBuffers[0].mData, *wr = out.list.mBuffers[1].mData;
		for (int i = 0; i < k; i++) {
			if (on) { if (sp_wet < 1.0f) sp_wet = fminf(1.0f, sp_wet + step); }
			else if (sp_wet > 0.0f) sp_wet = fmaxf(0.0f, sp_wet - step);
			float w = sp_wet, d = 1.0f - w;
			float a = sp_round_off(wl[i] * SP_GAIN, &hits), b = sp_round_off(wr[i] * SP_GAIN, &hits);
			l[off + i] = l[off + i] * d + a * w;
			r[off + i] = r[off + i] * d + b * w;
		}
	}
	if (!on && sp_wet <= 0.0f) atomic_store_explicit(&sp_live, 0, memory_order_release);
	atomic_fetch_add(&sp_frames, (unsigned long long)n);
	if (hits) atomic_fetch_add(&sp_limited, hits);
	uint64_t dt = clock_gettime_nsec_np(CLOCK_UPTIME_RAW) - t0;
	if (dt > atomic_load(&sp_max_ns)) atomic_store(&sp_max_ns, dt);
	pthread_mutex_unlock(&sp_mx);
}

static int sp_test_run(void) {
	const char *names[] = { "RESEKAI_CRI_SILENT", "RESEKAI_CRI_DEVICE_MUTE" };
	for (int i = 0; i < 2; i++) { const char *v = getenv(names[i]); if (v && *v && strcmp(v, "0") != 0) return 1; }
	return 0;
}

/* Switches spatial audio on or off (head_tracking: AirPods' motion sensors, only while on; never in test runs, which have
   no audio device or a muted one). 1: on, 0: off, -1: no spatial mixer. */
RS_EXPORT int32_t resekai_spatial_enable(int32_t on, int32_t head_tracking) {
	int rate = rs_audio_rate();
	if (head_tracking && sp_test_run()) {
		if (sp_head_status != 2) rs_log("spatial audio: head tracking not switched on in a test run (no or muted audio device)");
		head_tracking = 0; sp_head_status = 2;
	}
	/* Setting head tracking takes about 6 ms under the lock, during which the device's buffer would stay plain (a click):
	   while the sound is spatial, it first fades to plain (20 ms) and comes back after. */
	if (sp && (on && head_tracking) != sp_head && atomic_load(&sp_live)) {
		atomic_store(&sp_on, 0);
		for (int i = 0; i < 25 && atomic_load(&sp_live); i++) usleep(2000);   /* at most 50 ms (no device running: no fade) */
	}
	pthread_mutex_lock(&sp_mx);
	if (on) {
		if (sp && sp->rate != rate) { sp_free(sp); sp = NULL; sp_head = 0; sp_head_status = 1; }
		int fresh = !sp;
		if (!sp) sp = sp_create(rate);
		if (!sp) { pthread_mutex_unlock(&sp_mx); return -1; }
		if (!fresh && !atomic_load(&sp_live)) { AudioUnitReset(sp->au, kAudioUnitScope_Global, 0); sp_wet = 0.0f; }   /* no tail from the last time */
		sp_applied_rev = 0;
		atomic_store(&sp_on, 1);
		atomic_store_explicit(&sp_live, 1, memory_order_release);
	} else {
		atomic_store(&sp_on, 0);
	}
	int head = on && head_tracking;
	if (sp && head != sp_head) { sp_head = head; sp_apply_head(head); }
	pthread_mutex_unlock(&sp_mx);
	if (!on) return 0;
	return 1;
}

/* Where the two speakers are heard: azimuth (degrees, + to the right, 0 ahead) and elevation (+ up) of the left and right channel. */
RS_EXPORT void resekai_spatial_place(float az_l, float el_l, float az_r, float el_r) {
	float v[4] = { az_l, el_l, az_r, el_r };
	for (int i = 0; i < 4; i++) if (!isfinite(v[i])) return;
	atomic_store(&sp_az[0], fmaxf(-180.0f, fminf(180.0f, az_l))); atomic_store(&sp_el[0], fmaxf(-90.0f, fminf(90.0f, el_l)));
	atomic_store(&sp_az[1], fmaxf(-180.0f, fminf(180.0f, az_r))); atomic_store(&sp_el[1], fmaxf(-90.0f, fminf(90.0f, el_r)));
	atomic_fetch_add(&sp_rev, 1);
}

/* For status and tests: on, live, rate, head tracking wanted, its OSStatus (1 = never set), frames, rounded-off samples, render
   errors, buffers skipped while switching, longest processing (us), and the placement (az L, el L, az R, el R). */
RS_EXPORT int32_t resekai_spatial_info(double *out, int32_t n) {
	double v[] = { atomic_load(&sp_on), atomic_load(&sp_live), sp ? sp->rate : 0, sp_head, sp_head_status,
		(double)atomic_load(&sp_frames), (double)atomic_load(&sp_limited), (double)atomic_load(&sp_errors), (double)atomic_load(&sp_busy),
		atomic_load(&sp_max_ns) / 1000.0, atomic_load(&sp_az[0]), atomic_load(&sp_el[0]), atomic_load(&sp_az[1]), atomic_load(&sp_el[1]) };
	int32_t count = (int32_t)(sizeof v / sizeof v[0]);
	for (int32_t i = 0; out && i < n && i < count; i++) out[i] = v[i];
	return count;
}
