#include "rs_utf.h"
#include <string.h>
static uint16_t be16(const uint8_t *p) { return (uint16_t)(p[0] << 8 | p[1]); }
static uint32_t be32(const uint8_t *p) { return (uint32_t)p[0] << 24 | (uint32_t)p[1] << 16 | (uint32_t)p[2] << 8 | p[3]; }
static const int SZ[16] = { 1, 1, 2, 2, 4, 4, 8, 8, 4, 8, 4, 8, 0, 0, 0, 0 };

int rs_utf_open(rs_utf *t, const uint8_t *d, size_t size, size_t off) {
	memset(t, 0, sizeof *t);
	if (off + 32 > size || memcmp(d + off, "@UTF", 4)) return -1;
	t->d = d; t->size = size; t->base = off + 8;
	const uint8_t *h = d + t->base;
	t->rows_off = be16(h + 2); t->str_off = be32(h + 4); t->data_off = be32(h + 8);
	t->ncols = be16(h + 16); t->row_w = be16(h + 18); t->nrows = be32(h + 20);
	if (t->ncols > 96) return -1;
	size_t p = t->base + 24; int32_t roff = 0;
	for (int i = 0; i < t->ncols; i++) {
		if (p + 5 > size) return -1;
		uint8_t flag = d[p++]; uint8_t type = flag & 0x0F;
		t->col[i].type = type; t->col[i].konst = -1; t->col[i].row = -1; t->col[i].name = "";
		if (flag & 0x10) { size_t s = t->base + t->str_off + be32(d + p); p += 4; if (s < size) t->col[i].name = (const char *)d + s; }
		if (flag & 0x20) { t->col[i].konst = (int32_t)p; p += SZ[type]; }
		if (flag & 0x40) { t->col[i].row = roff; roff += SZ[type]; }
	}
	return 0;
}
static const uint8_t *cell(const rs_utf *t, uint32_t row, const char *col, uint8_t *type) {
	for (int i = 0; i < t->ncols; i++) if (!strcmp(t->col[i].name, col)) {
		*type = t->col[i].type;
		if (t->col[i].konst >= 0) return t->d + t->col[i].konst;
		if (t->col[i].row >= 0 && row < t->nrows) { size_t p = t->base + t->rows_off + (size_t)row * t->row_w + t->col[i].row; return p + 8 <= t->size ? t->d + p : NULL; }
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
const char *rs_utf_str(const rs_utf *t, uint32_t row, const char *col) {
	uint8_t ty; const uint8_t *p = cell(t, row, col, &ty); if (!p || ty != 10) return NULL;
	size_t s = t->base + t->str_off + be32(p); return s < t->size ? (const char *)t->d + s : NULL;
}
int rs_utf_data(const rs_utf *t, uint32_t row, const char *col, size_t *off, size_t *len) {
	uint8_t ty; const uint8_t *p = cell(t, row, col, &ty); if (!p || ty != 11) return 0;
	*off = t->base + t->data_off + be32(p); *len = be32(p + 4);
	return *off + *len <= t->size;
}
int rs_utf_sub(const rs_utf *t, uint32_t row, const char *col, rs_utf *sub) {
	size_t off, len; if (!rs_utf_data(t, row, col, &off, &len) || len < 32) return -1;
	return rs_utf_open(sub, t->d, off + len, off);
}
