using System.Runtime.InteropServices;

namespace Ravia.MapLibre;

public sealed unsafe partial class MockMapLibreEngine
{
    private void RenderProceduralRgba8(uint width, uint height)
    {
        nuint needed = (nuint)width * height * 4u;
        if (_pixelSlab is null || _pixelSlabBytes < needed)
        {
            if (_pixelSlab is not null)
            {
                NativeMemory.Free(_pixelSlab);
            }

            _pixelSlab = (byte*)NativeMemory.Alloc(needed);
            _pixelSlabBytes = needed;
        }

        ProceduralRenderCount++;
        byte* dst = _pixelSlab;
        FillProceduralPixels(dst, (int)width, (int)height, in _renderedCamera, _tileRevision, _layers.Count);
    }

    private static OwnedRgbaBuffer RenderProceduralSnapshotBuffer(
        uint width,
        uint height,
        in MapCameraState camera,
        uint tileRevision,
        int layerCount)
    {
        nuint totalBytes = checked((nuint)width * height * 4u);
        byte* temp = (byte*)NativeMemory.Alloc(totalBytes);
        try
        {
            FillProceduralPixels(temp, (int)width, (int)height, in camera, tileRevision, layerCount);
            return OwnedRgbaBuffer.CreateFromPremultipliedPtr(temp, totalBytes, width, height, width * 4u);
        }
        finally
        {
            NativeMemory.Free(temp);
        }
    }

    private static void FillProceduralPixels(
        byte* dst,
        int w,
        int h,
        in MapCameraState camera,
        uint tileRevision,
        int layerCount)
    {
        bool globe = camera.Projection == MapProjectionKind.Globe;
        double cx = w * 0.5;
        double cy = h * 0.5;
        double globeR = Math.Min(w, h) * 0.42;
        double globeR2 = globeR * globeR;
        int shiftX = (int)Math.Round(camera.Center.Longitude * 4.0) + (int)(tileRevision * 7u);
        int shiftY = (int)Math.Round(camera.Center.Latitude * 4.0);
        int hasCustomLayers = layerCount > 0 ? 1 : 0;

        for (int y = 0; y < h; y++)
        {
            int rowOffset = y * w * 4;
            for (int x = 0; x < w; x++)
            {
                int idx = rowOffset + (x * 4);
                byte r;
                byte g;
                byte b;

                if (globe)
                {
                    double dx = x - cx;
                    double dy = y - cy;
                    double d2 = (dx * dx) + (dy * dy);
                    if (d2 > globeR2)
                    {
                        // Deep space background outside globe limb.
                        r = 14;
                        g = 22;
                        b = 38;
                    }
                    else
                    {
                        double limb = 1.0 - (Math.Sqrt(d2) / Math.Max(1.0, globeR));
                        bool grid = ((x + shiftX) & 31) == 0 || ((y + shiftY) & 31) == 0;
                        bool land = (((x + shiftX) / 24 + (y + shiftY) / 24) & 1) == 0;
                        if (grid)
                        {
                            r = 120;
                            g = 178;
                            b = 220;
                        }
                        else if (land)
                        {
                            r = (byte)Math.Clamp((int)(186 + (limb * 42)), 0, 255);
                            g = (byte)Math.Clamp((int)(206 + (limb * 32)), 0, 255);
                            b = (byte)Math.Clamp((int)(168 + (limb * 24)), 0, 255);
                        }
                        else
                        {
                            r = (byte)Math.Clamp((int)(52 + (limb * 36)), 0, 255);
                            g = (byte)Math.Clamp((int)(122 + (limb * 48)), 0, 255);
                            b = (byte)Math.Clamp((int)(192 + (limb * 40)), 0, 255);
                        }
                    }
                }
                else
                {
                    bool grid = ((x + shiftX) & 31) == 0 || ((y + shiftY) & 31) == 0;
                    bool water = ((x + shiftX + y + shiftY) & 63) < 18;
                    if (grid)
                    {
                        r = 212;
                        g = 218;
                        b = 226;
                    }
                    else if (water)
                    {
                        r = 164;
                        g = 208;
                        b = 236;
                    }
                    else
                    {
                        r = 236;
                        g = (byte)(234 - (hasCustomLayers * 8));
                        b = 224;
                    }
                }

                dst[idx] = r;
                dst[idx + 1] = g;
                dst[idx + 2] = b;
                dst[idx + 3] = 255;
            }
        }
    }
}
