#include "rs_acb.h"
#include <math.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

static uint16_t be16(const uint8_t *p) { return (uint16_t)(p[0] << 8 | p[1]); }
static uint32_t be32(const uint8_t *p) { return (uint32_t)p[0] << 24 | (uint32_t)p[1] << 16 | (uint32_t)p[2] << 8 | p[3]; }
static float bef32(const uint8_t *p) { uint32_t u = be32(p); float f; memcpy(&f, &u, 4); return f; }
static int64_t geti(const rs_utf *t, uint32_t row, const char *col, int64_t dflt) { int64_t v; return rs_utf_int(t, row, col, &v) ? v : dflt; }
static float getf(const rs_utf *t, uint32_t row, const char *col, float dflt) { float v; return rs_utf_float(t, row, col, &v) ? v : dflt; }

// ---- AISAC & ACF ----------------------------------------------------------------------------------------------
static rs_aisac *parse_aisacs(const uint8_t *buf, const rs_utf *atbl, const rs_utf *gtbl, int has_gtbl, int *out_n) {
	*out_n = 0;
	if (!atbl->nrows || atbl->nrows > 65536) return NULL;
	int n = (int)atbl->nrows;
	rs_aisac *arr = calloc((size_t)n, sizeof *arr);
	if (!arr) return NULL;
	for (int i = 0; i < n; i++) {
		rs_aisac *a = &arr[i];
		a->control_id = (uint16_t)geti(atbl, (uint32_t)i, "ControlId", 0);
		a->has_default = (int)geti(atbl, (uint32_t)i, "DefaultControlFlag", 0);
		a->def_val = getf(atbl, (uint32_t)i, "DefaultControl", 0.0f);
		size_t gio = 0, gil = 0, gto = 0, gtl = 0;
		if (!has_gtbl || !rs_utf_data(atbl, (uint32_t)i, "GraphIndexes", &gio, &gil)) continue;
		int has_gt = rs_utf_data(atbl, (uint32_t)i, "GraphTypeIndexes", &gto, &gtl);
		int ng = (int)(gil / 2);
		for (int g = 0; g < ng; g++) {
			uint16_t gi = be16(buf + gio + (size_t)g * 2);
			int gtype = (has_gt && (size_t)g < gtl) ? buf[gto + (size_t)g] : 0;
			if (gtype != 0 || gi >= gtbl->nrows) continue;   /* gtype 0 = Volume */
			size_t co = 0, cl = 0, d_o = 0, d_l = 0;
			if (!rs_utf_data(gtbl, gi, "Controls", &co, &cl) || !rs_utf_data(gtbl, gi, "Destinations", &d_o, &d_l)) continue;
			size_t np_sz = cl / 4;
			if (d_l / 2 < np_sz) np_sz = d_l / 2;
			if (np_sz == 0) continue;
			int np = np_sz > RS_MAX_AISAC_PTS ? RS_MAX_AISAC_PTS : (int)np_sz;
			a->vol.npts = np;
			for (int p = 0; p < np; p++) {
				a->vol.x[p] = bef32(buf + co + (size_t)p * 4);
				a->vol.y[p] = (float)be16(buf + d_o + (size_t)p * 2) / 10000.0f;
			}
			a->has_vol = 1;
			break;
		}
	}
	*out_n = n;
	return arr;
}

static void load_acf_ctrls(rs_acf *acf, const rs_utf *ct) {
	if (!ct->nrows || ct->nrows > 65536) return;
	acf->ctrls = calloc(ct->nrows, sizeof *acf->ctrls);
	if (!acf->ctrls) return;
	for (uint32_t r = 0; r < ct->nrows; r++) {
		const char *nm = rs_utf_str(ct, r, "AisacControlName");
		int64_t id = geti(ct, r, "AisacControlId", -1);
		if (nm && id >= 0 && id <= 0xFFFF) {
			acf->ctrls[acf->nctrls].name = nm;
			acf->ctrls[acf->nctrls].id = (uint16_t)id;
			acf->nctrls++;
		}
	}
	if (!acf->nctrls) { free(acf->ctrls); acf->ctrls = NULL; }
}

rs_acf *rs_acf_open(const uint8_t *data, size_t size) {
	if (!data || size < 32) return NULL;
	rs_acf *acf = calloc(1, sizeof *acf); if (!acf) return NULL;
	acf->data = malloc(size); if (!acf->data) { free(acf); return NULL; }
	memcpy(acf->data, data, size); acf->size = size;
	rs_utf head;
	if (rs_utf_open(&head, acf->data, size, 0)) { rs_acf_free(acf); return NULL; }
	rs_utf ct;
	if (!rs_utf_sub(&head, 0, "AisacControlNameTable", &ct)) load_acf_ctrls(acf, &ct);
	if (!acf->nctrls && !rs_utf_sub(&head, 0, "AisacControlIdTable", &ct)) load_acf_ctrls(acf, &ct);
	rs_utf ga, gname, graph;
	int has_ga = !rs_utf_sub(&head, 0, "GlobalAisacTable", &ga);
	int has_graph = !rs_utf_sub(&head, 0, "GraphTable", &graph);
	if (has_ga) {
		acf->globals = parse_aisacs(acf->data, &ga, &graph, has_graph, &acf->nglobals);
		if (acf->globals && !rs_utf_sub(&head, 0, "GlobalAisacNameTable", &gname) && gname.nrows <= 65536) {
			for (uint32_t r = 0; r < gname.nrows; r++) {
				const char *nm = rs_utf_str(&gname, r, "Name");
				int64_t idx = geti(&gname, r, "Index", -1);
				if (nm && idx >= 0 && idx < acf->nglobals) acf->globals[idx].name = nm;
			}
		}
	}
	return acf;
}
void rs_acf_free(rs_acf *acf) {
	if (!acf) return;
	free(acf->ctrls); free(acf->globals); free(acf->data); free(acf);
}
int rs_acf_find_control(const rs_acf *acf, const char *name) {
	if (!acf || !name) return -1;
	for (int i = 0; i < acf->nctrls; i++) if (acf->ctrls[i].name && !strcmp(acf->ctrls[i].name, name)) return acf->ctrls[i].id;
	return -1;
}
const rs_aisac *rs_acf_find_global_aisac(const rs_acf *acf, const char *name) {
	if (!acf || !name) return NULL;
	for (int i = 0; i < acf->nglobals; i++) if (acf->globals[i].name && !strcmp(acf->globals[i].name, name)) return &acf->globals[i];
	return NULL;
}
float rs_aisac_eval_vol(const rs_aisac *a, int has_val, float val) {
	if (!a || !a->has_vol || a->vol.npts <= 0) return 1.0f;
	float x;
	if (has_val) x = val;
	else if (a->has_default) x = a->def_val;
	else return 1.0f;   /* CRI: when DefaultControlFlag == 0, AISAC is inactive until a control value is set */
	if (!isfinite(x)) x = 0.0f;
	const rs_aisac_graph *g = &a->vol;
	int n = g->npts;
	if (n == 1 || x <= g->x[0]) return g->y[0];
	if (x >= g->x[n - 1]) return g->y[n - 1];
	for (int i = 0; i < n - 1; i++) {
		if (x <= g->x[i + 1]) {
			float dx = g->x[i + 1] - g->x[i];
			float t = dx > 1e-9f ? (x - g->x[i]) / dx : 0.0f;
			return g->y[i] + t * (g->y[i + 1] - g->y[i]);
		}
	}
	return g->y[n - 1];
}

// ---- ACB ------------------------------------------------------------------------------------------------------
typedef struct {
	const rs_acb *a; rs_wave *out; int max, n; uint32_t *rng; int depth;
	const char *cur_ga[RS_MAX_WAVE_AISACS]; int n_ga;
	int cur_la[RS_MAX_WAVE_AISACS]; int n_la;
} walk;
static uint32_t rnd(uint32_t *s) { *s = *s * 1664525u + 1013904223u; return *s >> 8; }
static void w_synth(walk *w, int i);
static void w_seq(walk *w, int i);

static void push_aisacs(walk *w, const rs_utf *tbl, uint32_t row, int *saved_ga, int *saved_la) {
	*saved_ga = w->n_ga; *saved_la = w->n_la;
	const rs_acb *a = w->a;
	if (a->has_ga_ref) {
		int64_t st = geti(tbl, row, "GlobalAisacStartIndex", -1);
		int64_t nr = geti(tbl, row, "GlobalAisacNumRefs", 0);
		if (st >= 0 && st != 0xFFFF && nr > 0) {
			for (int64_t j = 0; j < nr && st + j < (int64_t)a->ga_ref.nrows && w->n_ga < RS_MAX_WAVE_AISACS; j++) {
				const char *nm = rs_utf_str(&a->ga_ref, (uint32_t)(st + j), "Name");
				if (nm && *nm) w->cur_ga[w->n_ga++] = nm;
			}
		}
	}
	if (a->nlocals > 0) {
		size_t lo = 0, ll = 0;
		if (rs_utf_data(tbl, row, "LocalAisacs", &lo, &ll) && ll >= 2) {
			for (size_t p = 0; p + 2 <= ll && w->n_la < RS_MAX_WAVE_AISACS; p += 2) {
				int idx = (int)be16(a->data + lo + p);
				if (idx < a->nlocals) w->cur_la[w->n_la++] = idx;
			}
		}
	}
}

static void w_wave(walk *w, int i) {
	const rs_utf *t = &w->a->wave; if (i < 0 || (uint32_t)i >= t->nrows || w->n >= w->max) return;
	rs_wave *o = &w->out[w->n++];
	memset(o, 0, sizeof *o);
	o->streaming = (int)geti(t, i, "Streaming", 0);
	int64_t id = geti(t, i, o->streaming ? "StreamAwbId" : "MemoryAwbId", -1);
	if (id < 0 || id == 0xFFFF) id = geti(t, i, "Id", -1);        /* older files have one Id column */
	o->awb_id = (int)id;
	o->encode = (int)geti(t, i, "EncodeType", 0); o->channels = (int)geti(t, i, "NumChannels", 2);
	o->rate = (int)geti(t, i, "SamplingRate", 44100); o->samples = geti(t, i, "NumSamples", 0); o->loop = (int)geti(t, i, "LoopFlag", 0);
	for (int k = 0; k < w->n_ga; k++) o->global_aisac[k] = w->cur_ga[k];
	o->nglobal_aisac = w->n_ga;
	for (int k = 0; k < w->n_la; k++) o->local_aisac[k] = w->cur_la[k];
	o->nlocal_aisac = w->n_la;
}
/* a list of (type, index) pairs: 1 waveform, 2 synth, 3 sequence */
static void w_item(walk *w, int type, int index) {
	if (type == 1) w_wave(w, index); else if (type == 2) w_synth(w, index); else if (type == 3) w_seq(w, index);
}
static void w_synth(walk *w, int i) {
	const rs_acb *a = w->a; if (!a->has_synth || i < 0 || (uint32_t)i >= a->synth.nrows) return;
	if (++w->depth > 8) { w->depth--; return; }
	int sga, sla; push_aisacs(w, &a->synth, (uint32_t)i, &sga, &sla);
	size_t off, len;
	if (rs_utf_data(&a->synth, i, "ReferenceItems", &off, &len) && len >= 4) {
		int count = (int)(len / 4), type = (int)geti(&a->synth, i, "Type", 0);
		if (type != 0 && count > 1) { int k = rnd(w->rng) % count; w_item(w, be16(a->data + off + k * 4), be16(a->data + off + k * 4 + 2)); }   /* not polyphonic: one of them */
		else for (int k = 0; k < count; k++) w_item(w, be16(a->data + off + k * 4), be16(a->data + off + k * 4 + 2));
	}
	w->n_ga = sga; w->n_la = sla;
	w->depth--;
}
static void w_track(walk *w, int i) {
	const rs_acb *a = w->a; if (!a->has_track || !a->has_event || i < 0 || (uint32_t)i >= a->track.nrows) return;
	int sga, sla; push_aisacs(w, &a->track, (uint32_t)i, &sga, &sla);
	int64_t ev = geti(&a->track, i, "EventIndex", -1); size_t off, len;
	if (ev >= 0 && ev != 0xFFFF && (uint32_t)ev < a->event.nrows && rs_utf_data(&a->event, (uint32_t)ev, "Command", &off, &len)) {
		/* commands: u16 code, u8 size, data. 2000 / 2003 are "note on": u16 type, u16 index */
		for (size_t p = 0; p + 3 <= len; ) {
			int code = be16(a->data + off + p), size = a->data[off + p + 2]; p += 3;
			if (p + size > len) break;
			if ((code == 2000 || code == 2003) && size >= 4) w_item(w, be16(a->data + off + p), be16(a->data + off + p + 2));
			p += size;
		}
	}
	w->n_ga = sga; w->n_la = sla;
}
static void w_seq(walk *w, int i) {
	const rs_acb *a = w->a; if (!a->has_seq || i < 0 || (uint32_t)i >= a->seq.nrows) return;
	if (++w->depth > 8) { w->depth--; return; }
	int sga, sla; push_aisacs(w, &a->seq, (uint32_t)i, &sga, &sla);
	size_t off, len; int ntracks = (int)geti(&a->seq, i, "NumTracks", 0), type = (int)geti(&a->seq, i, "Type", 0);
	if (rs_utf_data(&a->seq, i, "TrackIndex", &off, &len)) {
		if ((size_t)ntracks * 2 > len) ntracks = (int)(len / 2);
		if (type != 0 && ntracks > 1) w_track(w, be16(a->data + off + (rnd(w->rng) % ntracks) * 2));   /* sequential / shuffle / random: one track */
		else for (int k = 0; k < ntracks; k++) w_track(w, be16(a->data + off + k * 2));
	}
	w->n_ga = sga; w->n_la = sla;
	w->depth--;
}
int rs_acb_waves(const rs_acb *a, int cue, rs_wave *out, int max, uint32_t *rng) {
	if (cue < 0 || cue >= a->ncues) return 0;
	walk w = { a, out, max, 0, rng, 0, { 0 }, 0, { 0 }, 0 };
	int type = a->cues[cue].ref_type, idx = a->cues[cue].ref_index;
	if (type == 8 && a->has_blockseq) {            /* block sequence: its own track list */
		int sga, sla; push_aisacs(&w, &a->blockseq, (uint32_t)idx, &sga, &sla);
		size_t off, len; int nt = (int)geti(&a->blockseq, idx, "NumTracks", 0);
		if (rs_utf_data(&a->blockseq, idx, "TrackIndex", &off, &len)) for (int k = 0; k < nt && (size_t)k * 2 + 2 <= len; k++) w_track(&w, be16(a->data + off + k * 2));
		w.n_ga = sga; w.n_la = sla;
	} else w_item(&w, type, idx);
	return w.n;
}

/* The "cue limit" of a cue, in its sequence's command list: code 79, u16 how many may sound at once, u16 the cue's own counter,
   u8 which one gives way to a start too many (0: the oldest, 1: the new one). Most of the game's effects have a limit: the hold
   sound 1, the tap sounds 2. */
static void cue_limit(const rs_acb *a, rs_cue *c) {
	size_t off, len; int64_t cmd;
	if (c->ref_type != 3 || !a->has_seq || !a->has_seqcmd || c->ref_index < 0 || (uint32_t)c->ref_index >= a->seq.nrows) return;
	cmd = geti(&a->seq, (uint32_t)c->ref_index, "CommandIndex", 0xFFFF);
	if (cmd < 0 || cmd >= (int64_t)a->seqcmd.nrows || !rs_utf_data(&a->seqcmd, (uint32_t)cmd, "Command", &off, &len)) return;
	for (size_t p = 0; p + 3 <= len; ) {
		int code = be16(a->data + off + p), size = a->data[off + p + 2]; p += 3;
		if (p + size > len) break;
		if (code == 79 && size >= 2) { c->limit = be16(a->data + off + p); c->limit_first = size >= 5 && a->data[off + p + 4] == 1; }
		p += size;
	}
}

/* AFS2 archive: the file with this id */
static const uint8_t *afs2(const uint8_t *d, size_t size, int id, size_t *len) {
	if (!d || size < 16 || memcmp(d, "AFS2", 4)) return NULL;
	int off_size = d[5], id_size = d[6]; uint32_t count = d[8] | d[9] << 8 | d[10] << 16 | (uint32_t)d[11] << 24; uint32_t align = d[12] | d[13] << 8;
	if (id_size != 2 && id_size != 4) return NULL; if (off_size != 2 && off_size != 4) return NULL;
	size_t ids = 16, offs = ids + (size_t)count * id_size;
	if (offs + (size_t)(count + 1) * off_size > size) return NULL;
	for (uint32_t i = 0; i < count; i++) {
		const uint8_t *p = d + ids + (size_t)i * id_size; uint32_t fid = id_size == 2 ? (uint32_t)(p[0] | p[1] << 8) : (uint32_t)(p[0] | p[1] << 8 | p[2] << 16 | (uint32_t)p[3] << 24);
		if ((int)fid != id) continue;
		const uint8_t *q = d + offs + (size_t)i * off_size; size_t s, e;
		if (off_size == 2) { s = q[0] | q[1] << 8; e = q[2] | q[3] << 8; } else { s = q[0] | q[1] << 8 | q[2] << 16 | (size_t)q[3] << 24; e = q[4] | q[5] << 8 | q[6] << 16 | (size_t)q[7] << 24; }
		if (align > 1 && s % align) s += align - s % align;
		if (e > size || s >= e) return NULL;
		*len = e - s; return d + s;
	}
	return NULL;
}
/* The AWB's subkey (AFS2 header, offset 0x0e): it is folded into the key of ciphered HCA files (see vgmstream's hca.c). */
uint16_t rs_acb_subkey(const rs_acb *a, const rs_wave *w) {
	const uint8_t *d = w->streaming ? a->awb : (a->mem_awb_len ? a->data + a->mem_awb_off : NULL);
	size_t size = w->streaming ? a->awb_size : a->mem_awb_len;
	if (!d || size < 16 || memcmp(d, "AFS2", 4)) return 0;
	return (uint16_t)(d[14] | d[15] << 8);
}
const uint8_t *rs_acb_wave_data(const rs_acb *a, const rs_wave *w, size_t *len) {
	if (w->streaming) return afs2(a->awb, a->awb_size, w->awb_id, len);
	return a->mem_awb_len ? afs2(a->data + a->mem_awb_off, a->mem_awb_len, w->awb_id, len) : NULL;
}

rs_acb *rs_acb_open(const uint8_t *data, size_t size, const char *awb_path) {
	rs_acb *a = calloc(1, sizeof *a); if (!a) return NULL;
	a->data = malloc(size); if (!a->data) { free(a); return NULL; }
	memcpy(a->data, data, size); a->size = size;
	if (rs_utf_open(&a->head, a->data, size, 0) || rs_utf_sub(&a->head, 0, "CueTable", &a->cue) || rs_utf_sub(&a->head, 0, "WaveformTable", &a->wave)) { rs_acb_free(a); return NULL; }
	int has_names = !rs_utf_sub(&a->head, 0, "CueNameTable", &a->cuename);
	a->has_synth = !rs_utf_sub(&a->head, 0, "SynthTable", &a->synth); a->has_seq = !rs_utf_sub(&a->head, 0, "SequenceTable", &a->seq);
	a->has_track = !rs_utf_sub(&a->head, 0, "TrackTable", &a->track);
	a->has_event = !rs_utf_sub(&a->head, 0, "TrackEventTable", &a->event) || !rs_utf_sub(&a->head, 0, "CommandTable", &a->event);
	a->has_blockseq = !rs_utf_sub(&a->head, 0, "BlockSequenceTable", &a->blockseq);
	a->has_seqcmd = !rs_utf_sub(&a->head, 0, "SeqCommandTable", &a->seqcmd);
	a->has_ga_ref = !rs_utf_sub(&a->head, 0, "GlobalAisacReferenceTable", &a->ga_ref);
	rs_utf la, lg;
	if (!rs_utf_sub(&a->head, 0, "AisacTable", &la)) {
		int has_lg = !rs_utf_sub(&a->head, 0, "GraphTable", &lg);
		a->locals = parse_aisacs(a->data, &la, &lg, has_lg, &a->nlocals);
	}
	rs_utf_data(&a->head, 0, "AwbFile", &a->mem_awb_off, &a->mem_awb_len);
	if (awb_path && *awb_path) {
		FILE *f = fopen(awb_path, "rb");
		if (f) { fseek(f, 0, SEEK_END); long n = ftell(f); fseek(f, 0, SEEK_SET); if (n > 0 && (a->awb = malloc(n))) a->awb_size = fread(a->awb, 1, n, f); fclose(f); }
	}
	if (a->cue.nrows > 65536) { rs_acb_free(a); return NULL; }
	a->ncues = (int)a->cue.nrows; a->cues = calloc(a->ncues ? a->ncues : 1, sizeof *a->cues);
	uint32_t rng = 1;
	for (int i = 0; i < a->ncues; i++) {
		rs_cue *c = &a->cues[i];
		c->id = (int)geti(&a->cue, i, "CueId", i); c->ref_type = (int)geti(&a->cue, i, "ReferenceType", 0); c->ref_index = (int)geti(&a->cue, i, "ReferenceIndex", 0);
		c->length_ms = geti(&a->cue, i, "Length", -2); c->name = "";        /* -2: the file has no Length column */
		cue_limit(a, c);
		if (c->length_ms == 0xFFFFFFFFLL) c->length_ms = -1;                 /* a looping cue has no length: CRI reports -1 */
	}
	if (has_names && a->cuename.nrows <= 65536) for (uint32_t r = 0; r < a->cuename.nrows; r++) {
		int64_t ci = geti(&a->cuename, r, "CueIndex", -1); const char *n = rs_utf_str(&a->cuename, r, "CueName");
		if (ci >= 0 && ci < a->ncues && n) a->cues[ci].name = n;
	}
	for (int i = 0; i < a->ncues; i++) if (a->cues[i].length_ms == -2) {     /* no length stored: from the first waveform */
		rs_wave w[16]; int n = rs_acb_waves(a, i, w, 16, &rng); a->cues[i].waves = n;
		a->cues[i].length_ms = (n && w[0].rate > 0 && !w[0].loop) ? w[0].samples * 1000 / w[0].rate : -1;
	}
	return a;
}
void rs_acb_free(rs_acb *a) { if (!a) return; free(a->locals); free(a->cues); free(a->awb); free(a->data); free(a); }
int rs_acb_find(const rs_acb *a, const char *name) {
	for (int i = 0; i < a->ncues; i++) if (!strcmp(a->cues[i].name, name)) return i;
	return -1;
}
