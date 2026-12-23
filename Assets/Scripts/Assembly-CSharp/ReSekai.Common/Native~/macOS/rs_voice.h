// One playing waveform: HCA decode (vgmstream's clHCA), start offset, loops, and conversion to the output rate with a
// windowed-sinc resampler. No locking here; the mixer calls it under its own lock.
#ifndef RS_VOICE_H
#define RS_VOICE_H
#include <stddef.h>
#include <stdint.h>

#define RS_LOOP_DATA   (-1)   /* CRIATOMEXPLAYER_NO_LOOP_LIMITATION: loop as the data says, without end */
#define RS_LOOP_IGNORE (-2)   /* CRIATOMEXPLAYER_IGNORE_LOOP: play straight through */
#define RS_LOOP_FORCE  (-3)   /* CRIATOMEXPLAYER_FORCE_LOOP: loop the whole waveform when it has no loop points */

typedef struct rs_voice rs_voice;

/* data: the HCA file (must stay alive while the voice exists). start_sample: first source frame to play.
   loop: one of RS_LOOP_* or a count of loops (>= 0). out_rate: mixer rate. speed: source seconds per output second, the pitch
   kept (time stretch) when not 1. keycode: for HCA ciphered with a key (type 56), 0 otherwise. NULL if the data is not a
   usable HCA. */
rs_voice *rs_voice_open(const uint8_t *data, size_t len, int64_t start_sample, int loop, int out_rate, double speed, uint64_t keycode);
uint64_t rs_hca_keycode(uint64_t key, uint16_t subkey);   /* the key a file is decoded with: the game's key with the AWB's subkey */
void rs_voice_free(rs_voice *v);
int rs_voice_rate(const rs_voice *v);
int rs_voice_channels(const rs_voice *v);
int64_t rs_voice_length(const rs_voice *v);     /* source frames without encoder delay/padding */

/* Source frames at the source rate, de-interleaved, stereo (mono is copied to both). Returns frames written; fewer than
   n only at the very end (no loop left). */
int rs_voice_pull(rs_voice *v, float *l, float *r, int n);

/* n frames at the output rate into l/r (overwritten). Returns frames that carried sound; after the last one the voice is done. */
int rs_voice_render(rs_voice *v, float *l, float *r, int n);
int rs_voice_done(const rs_voice *v);
double rs_voice_consumed(const rs_voice *v);    /* source frames advanced since the start (keeps growing over loops) */
void rs_voice_set_pitch(rs_voice *v, float cents);   /* pitch shift in cents (0 = unity) */
#endif
