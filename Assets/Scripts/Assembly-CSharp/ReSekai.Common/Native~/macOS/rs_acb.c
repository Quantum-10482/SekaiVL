#include "rs_acb.h"
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

static uint16_t be16(const uint8_t *p) { return (uint16_t)(p[0] << 8 | p[1]); }
static int64_t geti(const rs_utf *t, uint32_t row, const char *col, int64_t dflt) { int64_t v; return rs_utf_int(t, row, col, &v) ? v : dflt; }

typedef struct { const rs_acb *a; rs_wave *out; int max, n; uint32_t *rng; int depth; } walk;
static uint32_t rnd(uint32_t *s) { *s = *s * 1664525u + 1013904223u; return *s >> 8; }
static void w_synth(walk *w, int i);
static void w_seq(walk *w, int i);

static void w_wave(walk *w, int i) {
	const rs_utf *t = &w->a->wave; if (i < 0 || (uint32_t)i >= t->nrows || w->n >= w->max) return;
	rs_wave *o = &w->out[w->n++];
	o->streaming = (int)geti(t, i, "Streaming", 0);
	int64_t id = geti(t, i, o->streaming ? "StreamAwbId" : "MemoryAwbId", -1);
	if (id < 0 || id == 0xFFFF) id = geti(t, i, "Id", -1);        /* older files have one Id column */
	o->awb_id = (int)id;
	o->encode = (int)geti(t, i, "EncodeType", 0); o->channels = (int)geti(t, i, "NumChannels", 2);
	o->rate = (int)geti(t, i, "SamplingRate", 44100); o->samples = geti(t, i, "NumSamples", 0); o->loop = (int)geti(t, i, "LoopFlag", 0);
}
/* a list of (type, index) pairs: 1 waveform, 2 synth, 3 sequence */
static void w_item(walk *w, int type, int index) {
	if (type == 1) w_wave(w, index); else if (type == 2) w_synth(w, index); else if (type == 3) w_seq(w, index);
}
static void w_synth(walk *w, int i) {
	const rs_acb *a = w->a; if (!a->has_synth || i < 0 || (uint32_t)i >= a->synth.nrows || ++w->depth > 8) { w->depth--; return; }
	size_t off, len;
	if (rs_utf_data(&a->synth, i, "ReferenceItems", &off, &len) && len >= 4) {
		int count = (int)(len / 4), type = (int)geti(&a->synth, i, "Type", 0);
		if (type != 0 && count > 1) { int k = rnd(w->rng) % count; w_item(w, be16(a->data + off + k * 4), be16(a->data + off + k * 4 + 2)); }   /* not polyphonic: one of them */
		else for (int k = 0; k < count; k++) w_item(w, be16(a->data + off + k * 4), be16(a->data + off + k * 4 + 2));
	}
	w->depth--;
}
static void w_track(walk *w, int i) {
	const rs_acb *a = w->a; if (!a->has_track || !a->has_event || i < 0 || (uint32_t)i >= a->track.nrows) return;
	int64_t ev = geti(&a->track, i, "EventIndex", -1); size_t off, len;
	if (ev < 0 || ev == 0xFFFF || (uint32_t)ev >= a->event.nrows || !rs_utf_data(&a->event, (uint32_t)ev, "Command", &off, &len)) return;
	/* commands: u16 code, u8 size, data. 2000 / 2003 are "note on": u16 type, u16 index */
	for (size_t p = 0; p + 3 <= len; ) {
		int code = be16(a->data + off + p), size = a->data[off + p + 2]; p += 3;
		if (p + size > len) break;
		if ((code == 2000 || code == 2003) && size >= 4) w_item(w, be16(a->data + off + p), be16(a->data + off + p + 2));
		p += size;
	}
}
static void w_seq(walk *w, int i) {
	const rs_acb *a = w->a; if (!a->has_seq || i < 0 || (uint32_t)i >= a->seq.nrows || ++w->depth > 8) { w->depth--; return; }
	size_t off, len; int ntracks = (int)geti(&a->seq, i, "NumTracks", 0), type = (int)geti(&a->seq, i, "Type", 0);
	if (rs_utf_data(&a->seq, i, "TrackIndex", &off, &len)) {
		if ((size_t)ntracks * 2 > len) ntracks = (int)(len / 2);
		if (type != 0 && ntracks > 1) w_track(w, be16(a->data + off + (rnd(w->rng) % ntracks) * 2));   /* sequential / shuffle / random: one track */
		else for (int k = 0; k < ntracks; k++) w_track(w, be16(a->data + off + k * 2));
	}
	w->depth--;
}
int rs_acb_waves(const rs_acb *a, int cue, rs_wave *out, int max, uint32_t *rng) {
	if (cue < 0 || cue >= a->ncues) return 0;
	walk w = { a, out, max, 0, rng, 0 };
	int type = a->cues[cue].ref_type, idx = a->cues[cue].ref_index;
	if (type == 8 && a->has_blockseq) {            /* block sequence: its own track list */
		size_t off, len; int nt = (int)geti(&a->blockseq, idx, "NumTracks", 0);
		if (rs_utf_data(&a->blockseq, idx, "TrackIndex", &off, &len)) for (int k = 0; k < nt && (size_t)k * 2 + 2 <= len; k++) w_track(&w, be16(a->data + off + k * 2));
	} else w_item(&w, type, idx);
	return w.n;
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
	rs_utf_data(&a->head, 0, "AwbFile", &a->mem_awb_off, &a->mem_awb_len);
	if (awb_path && *awb_path) {
		FILE *f = fopen(awb_path, "rb");
		if (f) { fseek(f, 0, SEEK_END); long n = ftell(f); fseek(f, 0, SEEK_SET); if (n > 0 && (a->awb = malloc(n))) a->awb_size = fread(a->awb, 1, n, f); fclose(f); }
	}
	a->ncues = (int)a->cue.nrows; a->cues = calloc(a->ncues ? a->ncues : 1, sizeof *a->cues);
	uint32_t rng = 1;
	for (int i = 0; i < a->ncues; i++) {
		rs_cue *c = &a->cues[i];
		c->id = (int)geti(&a->cue, i, "CueId", i); c->ref_type = (int)geti(&a->cue, i, "ReferenceType", 0); c->ref_index = (int)geti(&a->cue, i, "ReferenceIndex", 0);
		c->length_ms = geti(&a->cue, i, "Length", -2); c->name = "";        /* -2: the file has no Length column */
		if (c->length_ms == 0xFFFFFFFFLL) c->length_ms = -1;                 /* a looping cue has no length: CRI reports -1 */
	}
	if (has_names) for (uint32_t r = 0; r < a->cuename.nrows; r++) {
		int64_t ci = geti(&a->cuename, r, "CueIndex", -1); const char *n = rs_utf_str(&a->cuename, r, "CueName");
		if (ci >= 0 && ci < a->ncues && n) a->cues[ci].name = n;
	}
	for (int i = 0; i < a->ncues; i++) if (a->cues[i].length_ms == -2) {     /* no length stored: from the first waveform */
		rs_wave w[4]; int n = rs_acb_waves(a, i, w, 4, &rng); a->cues[i].waves = n;
		a->cues[i].length_ms = (n && w[0].rate > 0 && !w[0].loop) ? w[0].samples * 1000 / w[0].rate : -1;
	}
	return a;
}
void rs_acb_free(rs_acb *a) { if (!a) return; free(a->cues); free(a->awb); free(a->data); free(a); }
int rs_acb_find(const rs_acb *a, const char *name) {
	for (int i = 0; i < a->ncues; i++) if (!strcmp(a->cues[i].name, name)) return i;
	return -1;
}
