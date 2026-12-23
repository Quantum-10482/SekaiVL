// One playing waveform; see rs_voice.h. HCA decoding is vgmstream's clHCA (ISC licence, see third_party/vgmstream/COPYING).
#include "rs_voice.h"
#include <math.h>
#include <stdlib.h>
#include <string.h>
#include "third_party/vgmstream/clhca.h"

#define HALF 16          /* resampler taps on each side of the centre (32 in all) */
#define PH 128           /* filter phases; neighbouring phases are interpolated */
#define FIFO 4096        /* source frames kept for the resampler */

struct rs_voice {
	const uint8_t *data; size_t len;
	clHCA *hca; clHCA_stInfo in;
	uint8_t *scratch;                 /* one block: clHCA may change the bytes it decodes */
	float *blk; int blk_valid, blk_pos; unsigned next_block;
	int64_t wpos, end, lstart, lend; int has_loop, loops, eof;
	/* resampler */
	int out_rate; double base_step, pitch_scale, cut;
	float *tab;                       /* (PH + 1) rows of 2 * HALF taps */
	float fl[FIFO], fr[FIFO]; int64_t fbase; int fcount;   /* source frames, fl[0] is stream frame fbase */
	int64_t stream_end;               /* stream frame index where the data ended, once eof */
	double pos, pos0;
	int done;
	/* time stretch (speed != 1), at the source rate, before the resampler: sequences joined where they match best (the
	   method of SoundTouch's TDStretch, written here from its description) */
	double speed, st_fract; int st_on, st_seq, st_seek, st_ovl, st_skip, st_need, st_padded, st_done;
	float *sil, *sir; int si_n, si_real, si_cap;   /* input not consumed yet; the first si_real frames are real, the rest padding */
	float *sml, *smr;                              /* last st_ovl frames of the previous sequence */
	float *sol, *sor; int so_n, so_pos;            /* output not handed on yet */
};

static double bessel_i0(double x) {
	double s = 1, t = 1; for (int k = 1; k < 40; k++) { t *= (x / (2 * k)) * (x / (2 * k)); s += t; if (t < 1e-12 * s) break; } return s;
}
static void make_table(rs_voice *v, double cut) {
	const double beta = 8.0, i0b = bessel_i0(beta);
	v->cut = cut;
	for (int p = 0; p <= PH; p++) {
		double frac = (double)p / PH, sum = 0; float *row = v->tab + p * 2 * HALF;
		for (int j = 0; j < 2 * HALF; j++) {
			double t = (j - HALF + 1) - frac, x = t / HALF, w = (x * x < 1) ? bessel_i0(beta * sqrt(1 - x * x)) / i0b : 0;
			double s = (fabs(t) < 1e-9) ? 1.0 : sin(M_PI * cut * t) / (M_PI * cut * t);
			row[j] = (float)(cut * s * w); sum += row[j];
		}
		for (int j = 0; j < 2 * HALF; j++) row[j] = (float)(row[j] / sum);   /* unity gain at DC in every phase */
	}
}

static void decode_block(rs_voice *v, unsigned b) {
	size_t off = v->in.headerSize + (size_t)b * v->in.blockSize;
	if (off + v->in.blockSize > v->len) { memset(v->blk, 0, sizeof(float) * v->in.samplesPerBlock * v->in.channelCount); return; }
	memcpy(v->scratch, v->data + off, v->in.blockSize);
	if (clHCA_DecodeBlock(v->hca, v->scratch, v->in.blockSize) < 0) memset(v->blk, 0, sizeof(float) * v->in.samplesPerBlock * v->in.channelCount);
	else clHCA_ReadSamples(v->hca, v->blk);
}
/* Next frame handed out is waveform frame w. One block before it is decoded and thrown away so the overlap is right. */
static void seek(rs_voice *v, int64_t w) {
	int64_t d = w + v->in.encoderDelay; unsigned spb = v->in.samplesPerBlock;
	unsigned b = (unsigned)(d / spb); int off = (int)(d % spb);
	v->wpos = w; v->blk_valid = 0; v->blk_pos = 0;
	if (w >= v->end || b >= v->in.blockCount) { v->next_block = v->in.blockCount; return; }
	clHCA_DecodeReset(v->hca);
#ifdef RS_VOICE_EXACT_SEEK   /* test builds only: decode every earlier block so the noise generator's state is exact */
	for (unsigned k = 0; k < b; k++) decode_block(v, k);
#else
	if (b > 0) decode_block(v, b - 1);
#endif
	decode_block(v, b); v->blk_valid = (int)spb; v->blk_pos = off; v->next_block = b + 1;
}

static void st_setup(rs_voice *v) {
	double sr = v->in.samplingRate, t = (v->speed - 0.5) / 1.5;
	if (t < 0) t = 0; if (t > 1) t = 1;
	v->st_seq = (int)(sr * (125 - 75 * t) / 1000);    /* 125 ms at half speed down to 50 ms at double (SoundTouch's choice) */
	v->st_seek = (int)(sr * (25 - 10 * t) / 1000);    /* search 25 ms down to 15 ms */
	v->st_ovl = (int)(sr * 8 / 1000);                 /* 8 ms cross-fade */
	v->st_skip = (int)(v->speed * (v->st_seq - v->st_ovl) + 0.5);
	v->st_need = (v->st_skip + v->st_ovl > v->st_seq ? v->st_skip + v->st_ovl : v->st_seq) + v->st_seek;
	v->si_cap = 2 * v->st_need + v->st_seq + 1024;
	v->sil = calloc(v->si_cap, sizeof(float)); v->sir = calloc(v->si_cap, sizeof(float));
	v->sml = calloc(v->st_ovl, sizeof(float)); v->smr = calloc(v->st_ovl, sizeof(float));
	v->sol = calloc(v->st_seq, sizeof(float)); v->sor = calloc(v->st_seq, sizeof(float));
	v->st_on = v->sil && v->sir && v->sml && v->smr && v->sol && v->sor;
}
/* Offset in [0, st_seek) where the input best continues the previous sequence's tail (normalised correlation of the mono sum,
   weighted towards the middle of the overlap). 0 while the tail is silent (the very start). */
static int st_best(rs_voice *v) {
	int ovl = v->st_ovl, best = 0; double bestc = -1e30, refe = 0;
	float ref[2048]; if (ovl > 2048) ovl = 2048;
	for (int i = 0; i < ovl; i++) { ref[i] = (v->sml[i] + v->smr[i]) * (float)i * (float)(ovl - i); refe += (double)ref[i] * ref[i]; }
	if (refe < 1e-12) return 0;
	double norm = 0;
	for (int i = 0; i < ovl; i++) { double m = v->sil[i] + v->sir[i]; norm += m * m; }
	for (int c = 0; c < v->st_seek; c++) {
		double dot = 0; const float *a = v->sil + c, *b = v->sir + c;
		for (int i = 0; i < ovl; i++) dot += ref[i] * (a[i] + b[i]);
		double corr = dot / sqrt(norm + 1e-9);
		if (corr > bestc) { bestc = corr; best = c; }
		double o = v->sil[c] + v->sir[c], n = v->sil[c + ovl] + v->sir[c + ovl]; norm += n * n - o * o; if (norm < 0) norm = 0;
	}
	return best;
}
/* Stretched frames: fewer than n only at the very end. */
static int st_pull(rs_voice *v, float *l, float *r, int n) {
	int got = 0;
	while (got < n) {
		if (v->so_pos < v->so_n) {
			int k = v->so_n - v->so_pos; if (k > n - got) k = n - got;
			memcpy(l + got, v->sol + v->so_pos, sizeof(float) * k); memcpy(r + got, v->sor + v->so_pos, sizeof(float) * k);
			got += k; v->so_pos += k; continue;
		}
		if (v->st_done) break;
		while (v->si_n < v->st_need && !v->st_padded) {
			int want = v->st_need - v->si_n, k = rs_voice_pull(v, v->sil + v->si_n, v->sir + v->si_n, want);
			v->si_n += k; v->si_real += k;
			if (k < want) {   /* end of the data: pad with silence so the last real frames still go through */
				int pad = v->st_need - v->si_n + v->st_seq; if (v->si_n + pad > v->si_cap) pad = v->si_cap - v->si_n;
				memset(v->sil + v->si_n, 0, sizeof(float) * pad); memset(v->sir + v->si_n, 0, sizeof(float) * pad);
				v->si_n += pad; v->st_padded = 1;
			}
		}
		if (v->si_real <= 0 || v->si_n < v->st_need) { v->st_done = 1; continue; }
		int off = st_best(v), ovl = v->st_ovl, mid = v->st_seq - 2 * ovl, o = 0;
		for (int i = 0; i < ovl; i++, o++) {
			float t = (float)i / ovl;
			v->sol[o] = v->sml[i] * (1 - t) + v->sil[off + i] * t; v->sor[o] = v->smr[i] * (1 - t) + v->sir[off + i] * t;
		}
		memcpy(v->sol + o, v->sil + off + ovl, sizeof(float) * mid); memcpy(v->sor + o, v->sir + off + ovl, sizeof(float) * mid); o += mid;
		memcpy(v->sml, v->sil + off + ovl + mid, sizeof(float) * ovl); memcpy(v->smr, v->sir + off + ovl + mid, sizeof(float) * ovl);
		v->so_n = o; v->so_pos = 0;
		v->st_fract += v->speed * (v->st_seq - ovl); int k = (int)v->st_fract; v->st_fract -= k;
		if (k > v->si_n) k = v->si_n;
		memmove(v->sil, v->sil + k, sizeof(float) * (v->si_n - k)); memmove(v->sir, v->sir + k, sizeof(float) * (v->si_n - k));
		v->si_n -= k; v->si_real -= k;
	}
	return got;
}
static int src_pull(rs_voice *v, float *l, float *r, int n) { return v->st_on ? st_pull(v, l, r, n) : rs_voice_pull(v, l, r, n); }
static int src_end(const rs_voice *v) { return v->st_on ? v->st_done && v->so_pos >= v->so_n : v->eof; }

uint64_t rs_hca_keycode(uint64_t key, uint16_t subkey) {
	if (subkey) key = key * (((uint64_t)subkey << 16u) | (uint16_t)(~subkey + 2u));   /* as vgmstream's hca.c does */
	return key;
}

rs_voice *rs_voice_open(const uint8_t *data, size_t len, int64_t start, int loop, int out_rate, double speed, uint64_t keycode) {
	int hs = (len >= 8) ? clHCA_isOurFile(data, 8) : -1;
	if (hs <= 0 || (size_t)hs > len) return NULL;
	rs_voice *v = calloc(1, sizeof *v); if (!v) return NULL;
	v->data = data; v->len = len; v->hca = clHCA_new();
	if (v->hca && keycode) clHCA_SetKey(v->hca, keycode);
	if (!v->hca || clHCA_DecodeHeader(v->hca, data, (unsigned)hs) < 0 || clHCA_getInfo(v->hca, &v->in) < 0 || v->in.channelCount < 1 || v->in.samplingRate < 1000) {
		rs_voice_free(v); return NULL;
	}
	v->scratch = malloc(v->in.blockSize); v->blk = malloc(sizeof(float) * v->in.samplesPerBlock * v->in.channelCount);
	v->tab = malloc(sizeof(float) * (PH + 1) * 2 * HALF);
	if (!v->scratch || !v->blk || !v->tab) { rs_voice_free(v); return NULL; }
	v->end = v->in.sampleCount;
	if (loop == RS_LOOP_IGNORE || loop == 0) v->has_loop = 0;
	else if (loop == RS_LOOP_FORCE) { v->has_loop = 1; v->loops = -1; }
	else { v->has_loop = v->in.loopEnabled; v->loops = loop > 0 ? loop : -1; }
	if (v->has_loop) {
		if (v->in.loopEnabled) { v->lstart = v->in.loopStartSample; v->lend = v->in.loopEndSample; }
		else { v->lstart = 0; v->lend = v->end; }
		if (v->lend > v->end) v->lend = v->end;
		if (v->lstart < 0 || v->lstart >= v->lend) v->has_loop = 0;
	}
	if (start < 0) start = 0;
	v->speed = (speed > 0.05 && speed < 20) ? speed : 1.0;
	if (fabs(v->speed - 1.0) > 1e-3) { st_setup(v); if (!v->st_on) { rs_voice_free(v); return NULL; } }
	/* The resampler wants HALF real frames before the first one heard: start decoding that much earlier (not when stretching,
	   where the first sequence fades in from silence anyway). */
	int64_t lead = v->st_on ? 0 : (start < HALF ? start : HALF), from = start - lead;
	if (v->st_on) {
		/* Inside a sequence the sound runs at normal speed, and the joins are searched ahead of the nominal point: on average
		   what is heard is (seq - ovl) / 2 * (1 - speed) + seek / 2 source frames off the nominal position. Starting that much
		   earlier puts the heard sound on the reported time (measured: +33/+25/-5 ms at 0.5/0.75/2x without this). */
		int64_t bias = (int64_t)llround(0.5 * (v->st_seq - v->st_ovl) * (1.0 - v->speed) + 0.5 * v->st_seek);
		from = start - bias; if (from < 0) from = 0;
	}
	seek(v, from);
	v->fbase = -(HALF - lead); v->fcount = (int)(HALF - lead);   /* zeros before the start of the waveform */
	memset(v->fl, 0, sizeof(float) * v->fcount); memset(v->fr, 0, sizeof(float) * v->fcount);
	v->stream_end = INT64_MAX;
	v->pos = v->pos0 = (double)lead;   /* stream frame 0 is the first decoded one; the start is `lead` frames later */
	v->out_rate = out_rate > 0 ? out_rate : 48000;
	v->base_step = (double)v->in.samplingRate / v->out_rate;
	v->pitch_scale = 1.0;
	make_table(v, 0.97 * fmin(1.0, 1.0 / v->base_step));
	return v;
}

void rs_voice_free(rs_voice *v) {
	if (!v) return;
	if (v->hca) clHCA_delete(v->hca);
	free(v->scratch); free(v->blk); free(v->tab);
	free(v->sil); free(v->sir); free(v->sml); free(v->smr); free(v->sol); free(v->sor); free(v);
}
int rs_voice_rate(const rs_voice *v) { return (int)v->in.samplingRate; }
int rs_voice_channels(const rs_voice *v) { return (int)v->in.channelCount; }
int64_t rs_voice_length(const rs_voice *v) { return v->end; }
int rs_voice_done(const rs_voice *v) { return v->done; }
double rs_voice_consumed(const rs_voice *v) { return (v->pos - v->pos0) * v->speed; }
void rs_voice_set_pitch(rs_voice *v, float cents) {
	if (!v) return;
	double next = 1.0;
	if (isfinite(cents) && fabsf(cents) >= 1e-3f) {
		if (cents < -2400.0f) cents = -2400.0f; else if (cents > 2400.0f) cents = 2400.0f;
		next = pow(2.0, (double)cents / 1200.0);
	}
	if (fabs(next - v->pitch_scale) > 1e-6) {
		v->pitch_scale = next;
		double cut = 0.97 * fmin(1.0, 1.0 / (v->base_step * v->pitch_scale));
		if (fabs(cut - v->cut) > 1e-4) make_table(v, cut);
	}
}

int rs_voice_pull(rs_voice *v, float *l, float *r, int n) {
	int got = 0, ch = (int)v->in.channelCount;
	while (got < n && !v->eof) {
		int64_t limit = v->has_loop && v->loops != 0 ? v->lend : v->end;
		if (v->wpos >= limit) {
			if (v->has_loop && v->loops != 0) { if (v->loops > 0) v->loops--; seek(v, v->lstart); continue; }
			v->eof = 1; break;
		}
		if (v->blk_pos >= v->blk_valid) {
			if (v->next_block >= v->in.blockCount) { v->eof = 1; break; }
			decode_block(v, v->next_block++); v->blk_valid = (int)v->in.samplesPerBlock; v->blk_pos = 0;
		}
		int64_t take = v->blk_valid - v->blk_pos;
		if (take > n - got) take = n - got;
		if (take > limit - v->wpos) take = limit - v->wpos;
		const float *s = v->blk + (size_t)v->blk_pos * ch;
		for (int i = 0; i < take; i++, s += ch) { l[got + i] = s[0]; r[got + i] = ch > 1 ? s[1] : s[0]; }
		got += (int)take; v->blk_pos += (int)take; v->wpos += take;
	}
	return got;
}

/* Make sure stream frames up to `last` are in the FIFO (zeros past the end of the data). */
static void fill(rs_voice *v, int64_t first, int64_t last) {
	int drop = (int)(first - v->fbase);
	if (drop > FIFO / 2) {
		memmove(v->fl, v->fl + drop, sizeof(float) * (v->fcount - drop)); memmove(v->fr, v->fr + drop, sizeof(float) * (v->fcount - drop));
		v->fcount -= drop; v->fbase += drop;
	}
	while (v->fbase + v->fcount <= last) {
		int room = FIFO - v->fcount; if (room <= 0) break;
		int want = room < 1024 ? room : 1024, got = 0;
		if (!src_end(v)) got = src_pull(v, v->fl + v->fcount, v->fr + v->fcount, want);
		if (got < want && src_end(v)) {
			if (v->stream_end == INT64_MAX) v->stream_end = v->fbase + v->fcount + got;
			memset(v->fl + v->fcount + got, 0, sizeof(float) * (want - got)); memset(v->fr + v->fcount + got, 0, sizeof(float) * (want - got));
			got = want;
		}
		v->fcount += got;
	}
}

int rs_voice_render(rs_voice *v, float *l, float *r, int n) {
	if (v->done) { memset(l, 0, sizeof(float) * n); memset(r, 0, sizeof(float) * n); return 0; }
	double step = v->base_step * v->pitch_scale;
	int sounded = 0;
	for (int i = 0; i < n; i++) {
		if (v->pos >= (double)v->stream_end) { v->done = 1; l[i] = r[i] = 0; continue; }
		int64_t ip = (int64_t)floor(v->pos); double frac = v->pos - ip;
		fill(v, ip - HALF + 1, ip + HALF);
		double ph = frac * PH; int p0 = (int)ph; float a = (float)(ph - p0);
		const float *t0 = v->tab + p0 * 2 * HALF, *t1 = t0 + 2 * HALF;
		const float *xl = v->fl + (ip - HALF + 1 - v->fbase), *xr = v->fr + (ip - HALF + 1 - v->fbase);
		float sl = 0, sr = 0;
		for (int j = 0; j < 2 * HALF; j++) { float c = t0[j] + a * (t1[j] - t0[j]); sl += c * xl[j]; sr += c * xr[j]; }
		l[i] = sl; r[i] = sr; sounded = i + 1;
		v->pos += step;
	}
	return sounded;
}
