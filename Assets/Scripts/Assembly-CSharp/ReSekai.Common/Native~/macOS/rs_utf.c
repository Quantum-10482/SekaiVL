#include "rs_utf.h"
#include <string.h>
static uint16_t be16(const uint8_t *p) { return (uint16_t)(p[0] << 8 | p[1]); }
static uint32_t be32(const uint8_t *p) { return (uint32_t)p[0] << 24 | (uint32_t)p[1] << 16 | (uint32_t)p[2] << 8 | p[3]; }
static const int SZ[16] = { 1, 1, 2, 2, 4, 4, 8, 8, 4, 8, 4, 8, 0, 0, 0, 0 };

int rs_utf_open(rs_utf *t, const uint8_t *d, size_t size, size_t off) {
	memset(t, 0, sizeof *t);
	if (off > size || size - off < 32 || memcmp(d + off, "@UTF", 4)) return -1;
	uint32_t tsz = be32(d + off + 4);
	size_t base = off + 8;
	if (tsz < 24 || (size_t)tsz > size - base) return -1;
	size_t tend = base + (size_t)tsz;
	t->d = d; t->size = tend; t->base = base;
	const uint8_t *h = d + t->base;
	t->rows_off = be16(h + 2); t->str_off = be32(h + 4); t->data_off = be32(h + 8);
	t->ncols = be16(h + 16); t->row_w = be16(h + 18); t->nrows = be32(h + 20);
	if (t->ncols > 96) return -1;
	if ((size_t)t->rows_off > (size_t)tsz || (size_t)t->str_off > (size_t)tsz || (size_t)t->data_off > (size_t)tsz) return -1;
	if (t->nrows > 0 && t->row_w > 0 && (uint64_t)t->nrows * (uint64_t)t->row_w > (uint64_t)(tsz - t->rows_off)) return -1;
	size_t p = t->base + 24; int32_t roff = 0;
	for (int i = 0; i < t->ncols; i++) {
		if (p + 1 > tend) return -1;
		uint8_t flag = d[p++]; uint8_t type = flag & 0x0F;
		t->col[i].type = type; t->col[i].konst = -1; t->col[i].row = -1; t->col[i].name = "";
		if (flag & 0x10) {
			if (p + 4 > tend) return -1;
			uint32_t so = be32(d + p); p += 4;
			if ((size_t)so < (size_t)tsz - t->str_off) {
				size_t s = t->base + t->str_off + so;
				if (memchr(d + s, '\0', tend - s)) t->col[i].name = (const char *)d + s;
			}
		}
		if (flag & 0x20) {
			size_t sz = (size_t)SZ[type];
			if (sz > tend - p) return -1;
			t->col[i].konst = (int32_t)p; p += sz;
		}
		if (flag & 0x40) {
			t->col[i].row = roff; roff += SZ[type];
		}
	}
	return 0;
}
static const uint8_t *cell(const rs_utf *t, uint32_t row, const char *col, uint8_t *type) {
	for (int i = 0; i < t->ncols; i++) if (!strcmp(t->col[i].name, col)) {
		*type = t->col[i].type;
		size_t sz = (size_t)SZ[t->col[i].type];
		if (!sz) return NULL;
		if (t->col[i].konst >= 0) return (size_t)t->col[i].konst <= t->size - sz ? t->d + t->col[i].konst : NULL;
		if (t->col[i].row >= 0 && row < t->nrows) {
			size_t p = t->base + t->rows_off + (size_t)row * t->row_w + (size_t)t->col[i].row;
			return p <= t->size - sz ? t->d + p : NULL;
		}
		return NULL;
	}
	return NULL;
}
int rs_utf_int(const rs_utf *t, uint32_t row, const char *col, int64_t *out) {
	uint8_t ty; const uint8_t *p = cell(t, row, col, &ty); if (!p) return 0;
	switch (ty) {
	case 0: *out = p[0]; return 1; case 1: *out = (int8_t)p[0]; return 1;
	case 2: *out = be16(p); return 1; case 3: *out = (int16_t)be16(p); return 1;
	case 4: *out = be32(p); return 1; case 5: *out = (int32_t)be32(p); return 1;
	case 6: case 7: *out = (int64_t)((uint64_t)be32(p) << 32 | be32(p + 4)); return 1;
	}
	return 0;
}
int rs_utf_float(const rs_utf *t, uint32_t row, const char *col, float *out) {
	uint8_t ty; const uint8_t *p = cell(t, row, col, &ty); if (!p) return 0;
	if (ty == 8) { uint32_t u = be32(p); float f; memcpy(&f, &u, 4); *out = f; return 1; }
	if (ty == 9) { uint64_t u = (uint64_t)be32(p) << 32 | be32(p + 4); double d; memcpy(&d, &u, 8); *out = (float)d; return 1; }
	return 0;
}
const char *rs_utf_str(const rs_utf *t, uint32_t row, const char *col) {
	uint8_t ty; const uint8_t *p = cell(t, row, col, &ty); if (!p || ty != 10) return NULL;
	uint32_t so = be32(p);
	size_t sbase = t->base + t->str_off;
	if (sbase >= t->size || (size_t)so >= t->size - sbase) return NULL;
	size_t s = sbase + so;
	return memchr(t->d + s, '\0', t->size - s) ? (const char *)t->d + s : NULL;
}
int rs_utf_data(const rs_utf *t, uint32_t row, const char *col, size_t *off, size_t *len) {
	uint8_t ty; const uint8_t *p = cell(t, row, col, &ty); if (!p || ty != 11) return 0;
	uint32_t d_o = be32(p), d_l = be32(p + 4);
	size_t dbase = t->base + t->data_off;
	if (dbase > t->size || (size_t)d_o > t->size - dbase || (size_t)d_l > t->size - dbase - d_o) return 0;
	*off = dbase + d_o; *len = d_l;
	return 1;
}
int rs_utf_sub(const rs_utf *t, uint32_t row, const char *col, rs_utf *sub) {
	size_t off, len; if (!rs_utf_data(t, row, col, &off, &len) || len < 32) return -1;
	return rs_utf_open(sub, t->d, off + len, off);
}
