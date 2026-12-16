// What the players need from a CRI .acb: its cues (name, id, length) and, for one cue, the waveforms it plays.
// Table and column names as documented by vgmstream's acb.c / awb.c.
#ifndef RS_ACB_H
#define RS_ACB_H
#include "rs_utf.h"
typedef struct { int id; const char *name; int64_t length_ms; int ref_type, ref_index; int waves; } rs_cue;
typedef struct { int awb_id; int streaming; int encode; int channels; int rate; int64_t samples; int loop; } rs_wave;
typedef struct rs_acb {
	uint8_t *data; size_t size;                 /* own copy of the .acb */
	uint8_t *awb; size_t awb_size;              /* own copy of the streaming .awb, if a path was given and it exists */
	rs_utf head, cue, cuename, wave, synth, seq, track, event, blockseq;
	int has_synth, has_seq, has_track, has_event, has_blockseq;
	rs_cue *cues; int ncues;
	size_t mem_awb_off, mem_awb_len;            /* the AWB stored inside the .acb */
	int refs;                                   /* playbacks using it */
	int released;
} rs_acb;
rs_acb *rs_acb_open(const uint8_t *data, size_t size, const char *awb_path);
void rs_acb_free(rs_acb *a);
int rs_acb_find(const rs_acb *a, const char *cue_name);                           /* cue index or -1 */
int rs_acb_waves(const rs_acb *a, int cue, rs_wave *out, int max, uint32_t *rng); /* waveforms one start of the cue plays */
const uint8_t *rs_acb_wave_data(const rs_acb *a, const rs_wave *w, size_t *len);  /* the encoded file, NULL if not present */
uint16_t rs_acb_subkey(const rs_acb *a, const rs_wave *w);                       /* the AWB's subkey for ciphered HCA, 0 if none */
#endif
