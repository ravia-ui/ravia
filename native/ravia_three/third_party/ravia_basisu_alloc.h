// Ravia UI (Apache-2.0). Own code, not part of the vendored Basis Universal sources.
//
// Plan m10c F3a-3 K17: the vendored transcoder and Zstd decoder allocate only through these functions, which
// `ravia_three::loaders::basis` implements over a per-job arena with a pre-computed cap. Nothing here reaches the
// system heap outside that arena.
#ifndef RAVIA_BASISU_ALLOC_H
#define RAVIA_BASISU_ALLOC_H

#include <stddef.h>

#ifdef __cplusplus
extern "C" {
#endif

void* ravia_basisu_malloc(size_t size);
void* ravia_basisu_calloc(size_t count, size_t size);
void* ravia_basisu_realloc(void* ptr, size_t size);
void ravia_basisu_free(void* ptr);

#ifdef __cplusplus
}
#endif

#endif
