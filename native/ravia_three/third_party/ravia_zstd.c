// Ravia UI (Apache-2.0). Own code: compiles the vendored, unmodified single-file Zstd decoder (plan m10c F3a-3 3b)
// with its allocation hooks routed to the job arena (K17). The decoder is only reached through the Basis transcoder's
// ZSTD_decompress / ZSTD_getFrameContentSize / ZSTD_isError calls.
#include <stddef.h>
#include <string.h>
#include "ravia_basisu_alloc.h"

#define ZSTD_DEPS_MALLOC
#define ZSTD_malloc(s) ravia_basisu_malloc(s)
#define ZSTD_calloc(n, s) ravia_basisu_calloc((n), (s))
#define ZSTD_free(p) ravia_basisu_free(p)
#define ZSTD_NO_INTRINSICS_UNLESS_NEEDED 1
#define DEBUGLEVEL 0

#include "basisu/zstd/zstddeclib.c"
