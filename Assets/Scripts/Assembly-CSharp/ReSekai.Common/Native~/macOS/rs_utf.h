// Reader for CRI "@UTF" tables (the container inside .acb files). Format as documented by vgmstream's cri_utf.c.
#ifndef RS_UTF_H
#define RS_UTF_H
#include <stddef.h>
#include <stdint.h>
typedef struct {
	const uint8_t *d; size_t size;      /* whole buffer */
	size_t base;                        /* offset of the table body (after "@UTF" + size) */
	uint32_t rows_off, str_off, data_off; uint16_t ncols, row_w; uint32_t nrows;
	struct { const char *name; uint8_t type; int32_t konst; int32_t row; } col[96];   /* offsets of a constant / per-row value, -1 if none */
} rs_utf;
int rs_utf_open(rs_utf *t, const uint8_t *d, size_t size, size_t off);          /* 0 on success */
int rs_utf_int(const rs_utf *t, uint32_t row, const char *col, int64_t *out);   /* 1 if the column has a value */
int rs_utf_float(const rs_utf *t, uint32_t row, const char *col, float *out);   /* 1 if the column holds a float/double */
const char *rs_utf_str(const rs_utf *t, uint32_t row, const char *col);         /* NULL if none */
int rs_utf_data(const rs_utf *t, uint32_t row, const char *col, size_t *off, size_t *len);   /* offset into the buffer */
int rs_utf_sub(const rs_utf *t, uint32_t row, const char *col, rs_utf *sub);    /* 0 if the column holds a table */
#endif
