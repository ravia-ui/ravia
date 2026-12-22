// Ravia UI (Apache-2.0). Own code: a unity wrapper around the vendored, unmodified Basis Universal transcoder
// (plan m10c F3a-3 3b, K3/K17) and its narrow C entry points for `ravia_three::loaders::basis`.
//
// Not rerouted: global `operator new`/`delete` (replacing them would replace them for the whole app). In this
// translation unit they are called only by `basisu::string_format` and the `std::string(const char*)` constructor
// (checked with objdump on the pinned tag). The one call on an entry path, `ktx2_transcoder::init` building
// `find_key("DeblockFilterID")`, runs only for the ASTC/XUASTC LDR Basis formats, which `basis::validate` rejects
// (DFD models 163 ETC1S and 166 UASTC only), and its 15 characters fit libc++'s inline string buffer anyway. The
// transcode paths allocate through `basisu::vector`, which uses the macros below.
//
// Every system header the vendored translation unit uses is included first, then malloc/calloc/realloc/free are
// redefined to the job-arena hooks, so only vendored code is rerouted. Formats outside the plan's targets (ASTC 4x4,
// BC7, ETC2 RGBA8, RGBA32) are compiled out where the pinned tag allows it.
#define BASISD_SUPPORT_KTX2 1
#define BASISD_SUPPORT_KTX2_ZSTD 1
#define BASISD_SUPPORT_DXT1 0
#define BASISD_SUPPORT_DXT5A 0
#define BASISD_SUPPORT_PVRTC1 0
#define BASISD_SUPPORT_PVRTC2 0
#define BASISD_SUPPORT_ATC 0
#define BASISD_SUPPORT_FXT1 0
#define BASISD_SUPPORT_ETC2_EAC_RG11 0
#define BASISD_SUPPORT_BC7 1
#define BASISD_SUPPORT_BC7_MODE5 1
#define BASISD_SUPPORT_ASTC 1
#define BASISD_SUPPORT_ETC2_EAC_A8 1
#define BASISD_SUPPORT_UASTC 1
#define BASISU_VECTOR_DETERMINISTIC 1

#if defined(__linux__) || defined(__ANDROID__)
#include <malloc.h> // before the allocation macros below: vendored basisu_containers.h includes it on Linux
#endif
#include <assert.h>
#include <ctype.h>
#include <float.h>
#include <inttypes.h>
#include <limits.h>
#include <math.h>
#include <memory.h>
#include <stdarg.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#include <algorithm>
#include <cfloat>
#include <exception>
#include <functional>
#include <iterator>
#include <limits>
#include <new>
#include <random>
#include <string>
#include <type_traits>
#include <utility>

#include "ravia_basisu_alloc.h"

// K17: a vendored container that cannot grow (the job arena refused it) or fails a range check calls
// `basisu::container_abort`, which writes its message with `fputs(buf, stderr)` and then calls `std::terminate`.
// `fputs` is rerouted here: while this thread is inside a wrapper entry point, a write to stderr is that abort and
// throws `Abort`, which the entry point catches and turns into a return code. This translation unit alone is built
// with C++ exceptions (build.rs), so the vendored frames between the abort and the entry point unwind normally and
// run their destructors, which free their arena blocks. No exception leaves an `extern "C"` function: every entry
// point catches everything. The vendored `elemental_vector` also prints "Allocation failed!" with `fprintf(stderr)`
// before it aborts; that write is dropped while an entry point is active, so a refusal is silent.
//
// `astc_ldr_t::g_base_ofs_nudges` (basisu_transcoder.cpp) is the only function-scope or namespace-scope
// `basisu::vector` the transcoder grows after start-up. It is built by `compute_base_ofs_requantize_tabs` from
// `astc_ldr_t::init`, which `ravia_basisu_init` never calls, and read only by the XUASTC LDR decoder, which
// `basis::validate` rejects (DFD models 163 ETC1S and 166 UASTC only). An abort therefore never leaves a global
// vector half-grown.
namespace
{
    struct Abort
    {
    };

    thread_local bool t_active = false;

    struct Active
    {
        Active() { t_active = true; }
        ~Active() { t_active = false; }
        Active(const Active&) = delete;
        Active& operator=(const Active&) = delete;
    };
}

// Internal C++ linkage on purpose: `ravia_basisu_fputs` throws, and MSVC /EHsc assumes `extern "C"` functions never
// throw. Both are only reached through the macros below, inside this translation unit.
namespace
{
    int ravia_basisu_fputs(const char* s, FILE* f)
    {
        if (t_active && f == stderr) throw Abort{};
        return fputs(s, f);
    }

    int ravia_basisu_fprintf(FILE* f, const char* format, ...)
    {
        if (t_active && f == stderr) return 0;
        va_list args;
        va_start(args, format);
        const int n = vfprintf(f, format, args);
        va_end(args);
        return n;
    }
}

#define malloc(n) ravia_basisu_malloc(n)
#define calloc(n, s) ravia_basisu_calloc((n), (s))
#define realloc(p, n) ravia_basisu_realloc((p), (n))
#define free(p) ravia_basisu_free(p)
#define fputs(s, f) ravia_basisu_fputs((s), (f))
#define fprintf(...) ravia_basisu_fprintf(__VA_ARGS__)

#include "basisu/transcoder/basisu_transcoder.cpp"

namespace
{
    // Mirrors loaders::basis::Target.
    basist::transcoder_texture_format target_format(uint32_t target, bool& raster)
    {
        raster = false;
        switch (target)
        {
        case 0: return basist::transcoder_texture_format::cTFASTC_4x4_RGBA;
        case 1: return basist::transcoder_texture_format::cTFBC7_RGBA;
        case 2: return basist::transcoder_texture_format::cTFETC2_RGBA;
        default: raster = true; return basist::transcoder_texture_format::cTFRGBA32;
        }
    }

    // Constructs the per-call transcoder in its arena block and destroys and frees it on every exit, including an
    // unwinding `Abort`.
    struct Owned
    {
        // Frees `memory` itself if the constructor throws, so no path leaks the block (the arena would also
        // release it, but the wrapper does not rely on that).
        explicit Owned(void* memory) : t(construct(memory)) {}
        static basist::ktx2_transcoder* construct(void* memory)
        {
            try
            {
                return new (memory) basist::ktx2_transcoder();
            }
            catch (...)
            {
                free(memory);
                throw;
            }
        }
        ~Owned()
        {
            t->~ktx2_transcoder();
            free(t);
        }
        Owned(const Owned&) = delete;
        Owned& operator=(const Owned&) = delete;
        basist::ktx2_transcoder* t;
    };

    int run(basist::ktx2_transcoder& t, const uint8_t* data, uint32_t len, uint32_t target, uint8_t* out, size_t out_len,
        size_t* written)
    {
        if (!t.init(data, len)) return 1;
        if (t.get_faces() != 1 || t.get_layers() > 1 || !(t.is_etc1s() || t.is_uastc())) return 1;
        if (!t.start_transcoding()) return 1;
        bool raster = false;
        const basist::transcoder_texture_format fmt = target_format(target, raster);
        const uint32_t levels = t.get_levels() ? t.get_levels() : 1;
        size_t offset = 0;
        for (uint32_t level = 0; level < levels; level++)
        {
            basist::ktx2_image_level_info info;
            if (!t.get_image_level_info(info, level, 0, 0)) return 1;
            const size_t units = raster ? size_t(info.m_orig_width) * info.m_orig_height : size_t(info.m_total_blocks);
            const size_t bytes = units * (raster ? 4 : 16);
            if (bytes > out_len - offset) return 1;
            if (!t.transcode_image_level(level, 0, 0, out + offset, uint32_t(units), fmt, 0,
                    raster ? info.m_orig_width : 0, raster ? info.m_orig_height : 0))
                return 1;
            offset += bytes;
        }
        *written = offset;
        return 0;
    }

    void init_tables()
    {
        using namespace basist;
#if RAVIA_BASISU_FULL_INIT
        basisu_transcoder_init();
#else
        uastc_init();
        transcoder_init_astc();
        uint8_t bc1_expand5[32];
        for (int i = 0; i < 32; i++) bc1_expand5[i] = static_cast<uint8_t>((i << 3) | (i >> 2));
        prepare_bc1_single_color_table(g_bc1_match5_equals_1, bc1_expand5, 32, 32, 1);
        prepare_bc1_single_color_table(g_bc1_match5_equals_0, bc1_expand5, 1, 32, 0);
        uint8_t bc1_expand6[64];
        for (int i = 0; i < 64; i++) bc1_expand6[i] = static_cast<uint8_t>((i << 2) | (i >> 4));
        prepare_bc1_single_color_table(g_bc1_match6_equals_1, bc1_expand6, 64, 64, 1);
        prepare_bc1_single_color_table(g_bc1_match6_equals_0, bc1_expand6, 1, 64, 0);
        transcoder_init_bc7_mode5();
        bc7_mode_5_encoder::encode_bc7_mode5_init();
        g_transcoder_initialized = true;
#endif
    }
}

extern "C"
{
    // Builds the global tables of the LDR paths this wrapper uses, once, before any transcode. Mirrors
    // basist::basisu_transcoder_init() without its UASTC HDR, BC6H and XUASTC tables: the pinned tag cannot compile
    // with those formats disabled, and their tables would keep about 15 MiB resident (plan K17). `tests_basis.rs`
    // pins the outputs of every target to the hashes produced with the full initialization. Returns 0 when the
    // tables are built and 1 when a vendored container aborted (the init arena refused a growth); never terminates.
    int ravia_basisu_init(void)
    {
        using namespace basist;
        if (g_transcoder_initialized) return 0;
        try
        {
            Active active;
            init_tables();
            return 0;
        }
        catch (...)
        {
            return 1;
        }
    }

    // Size of the per-call transcoder object (part of the K17 bound).
    size_t ravia_basisu_state_bytes(void) { return sizeof(basist::ktx2_transcoder); }

    // Transcodes every level of a validated 2D Basis KTX2 file, largest first, into `out`. `target`: 0 ASTC 4x4,
    // 1 BC7, 2 ETC2 RGBA8, 3 RGBA32 raster. Returns 0 on success (`*written` bytes), 1 when the transcoder rejects
    // the file, 2 when the arena refused the transcoder object and 3 when a vendored container aborted (the arena
    // refused a growth or a range check failed). After 3 the unwound frames have freed their blocks; the caller
    // still checks that the arena is empty.
    int ravia_basisu_transcode(const uint8_t* data, uint32_t len, uint32_t target, uint8_t* out, size_t out_len,
        size_t* written)
    {
        *written = 0;
        void* memory = malloc(sizeof(basist::ktx2_transcoder));
        if (!memory) return 2;
        try
        {
            Active active;
            Owned owned(memory);
            return run(*owned.t, data, len, target, out, out_len, written);
        }
        catch (...)
        {
            *written = 0;
            return 3;
        }
    }
}
