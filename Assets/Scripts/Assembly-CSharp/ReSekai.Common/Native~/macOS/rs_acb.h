// What the players need from a CRI .acb / .acf: cues, waveforms, and AISAC volume graphs.
// Table and column names as documented by vgmstream's acb.c / awb.c.
#ifndef RS_ACB_H
#define RS_ACB_H
#include "rs_utf.h"

#define RS_MAX_AISAC_PTS   16
#define RS_MAX_WAVE_AISACS 8

typedef struct {
	int npts;
	float x[RS_MAX_AISAC_PTS];
	float y[RS_MAX_AISAC_PTS];
} rs_aisac_graph;

typedef struct {
	const char *name;        /* GlobalAisac name (in ACF) or NULL (local ACB AISAC) */
	uint16_t control_id;
	int has_default;
	float def_val;
	int has_vol;
	rs_aisac_graph vol;
} rs_aisac;

typedef struct {
	const char *name;
	uint16_t id;
} rs_aisac_ctrl;

typedef struct rs_acf {
	uint8_t *data; size_t size;
	rs_aisac_ctrl *ctrls; int nctrls;
	rs_aisac *globals; int nglobals;
} rs_acf;

rs_acf *rs_acf_open(const uint8_t *data, size_t size);
void rs_acf_free(rs_acf *acf);
int rs_acf_find_control(const rs_acf *acf, const char *name);                     /* control id (0..65535) or -1 */
const rs_aisac *rs_acf_find_global_aisac(const rs_acf *acf, const char *name);    /* NULL if not found */
float rs_aisac_eval_vol(const rs_aisac *a, int has_val, float val);               /* volume multiplier (0..1+) */

typedef struct { int id; const char *name; int64_t length_ms; int ref_type, ref_index; int waves; int limit, limit_first; } rs_cue;   /* limit: how many may sound at once, 0 = any number; limit_first: the new one gives way, not the oldest */
typedef struct {
	int awb_id; int streaming; int encode; int channels; int rate; int64_t samples; int loop;
	const char *global_aisac[RS_MAX_WAVE_AISACS]; int nglobal_aisac;
	int local_aisac[RS_MAX_WAVE_AISACS]; int nlocal_aisac;
} rs_wave;
typedef struct rs_acb {
	uint8_t *data; size_t size;                 /* own copy of the .acb */
	uint8_t *awb; size_t awb_size;              /* own copy of the streaming .awb, if a path was given and it exists */
	rs_utf head, cue, cuename, wave, synth, seq, track, event, blockseq, seqcmd, ga_ref;
	int has_synth, has_seq, has_track, has_event, has_blockseq, has_seqcmd, has_ga_ref;
	rs_aisac *locals; int nlocals;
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
