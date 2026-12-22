// Encodes the ETC1S (BasisLZ) KTX2 test fixture native/ravia_three/tests/fixtures/basisu/helmet-etc1s.ktx2.
// Not built by the repo. Link it with the Basis Universal encoder at the commit pinned in
// native/ravia_three/third_party/basisu/MANIFEST.md, which also records the source image and the crop.
//
//   make-etc1s-fixture <SciFiHelmet_Normal.png> <out.ktx2> <quality 0-100>
#include "encoder/basisu_comp.h"

#include <cstdio>
#include <cstdlib>

int main(int argc, char** argv) {
    constexpr uint32_t kX = 600, kY = 500, kWidth = 768, kHeight = 512;
    if (argc != 4) {
        return 2;
    }

    basisu::basisu_encoder_init();
    basisu::image source;
    if (!basisu::load_png(argv[1], source) || source.get_width() < kX + kWidth || source.get_height() < kY + kHeight) {
        return 3;
    }

    basisu::image crop(kWidth, kHeight);
    for (uint32_t y = 0; y < kHeight; ++y) {
        for (uint32_t x = 0; x < kWidth; ++x) {
            basisu::color_rgba c = source(kX + x, kY + y);
            c.a = 255; // One colour slice, no alpha slice.
            crop(x, y) = c;
        }
    }

    basisu::vector<basisu::image> images;
    images.push_back(crop);
    size_t size = 0;
    // Single-threaded, so that the output does not depend on scheduling.
    void* data = basisu::basis_compress2(basist::basis_tex_format::cETC1S, images,
                                         basisu::cFlagKTX2 | basisu::cFlagSRGB, std::atoi(argv[3]), 2, &size);
    if (data == nullptr) {
        return 4;
    }

    FILE* file = std::fopen(argv[2], "wb");
    const bool written = file != nullptr && std::fwrite(data, 1, size, file) == size;
    const bool closed = file != nullptr && std::fclose(file) == 0;
    basisu::basis_free_data(data);
    return written && closed ? 0 : 5;
}
