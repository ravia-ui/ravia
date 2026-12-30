using System.Diagnostics.CodeAnalysis;

namespace Ravia.Host.Android;

/// <summary>
/// Turns decoder frames that the CPU cannot read (such as Qualcomm's compressed NV12) into plain NV12. A private OpenGL ES 3
/// context samples the frame's <c>AHardwareBuffer</c>, draws both planes into one RGBA8 texture
/// (<see cref="PackedNv12Layout"/>) and reads that back. Use it on one thread; a frame allocates no managed memory.
/// </summary>
[ExcludeFromCodeCoverage]
internal sealed unsafe partial class AndroidVideoFrameConverter : IDisposable
{
    private readonly nint _display;
    private readonly delegate* unmanaged<nint, nint, uint, nint, int*, nint> _createImage;
    private readonly delegate* unmanaged<nint, nint, uint> _destroyImage;
    private readonly delegate* unmanaged<nint, nint> _getClientBuffer;
    private readonly delegate* unmanaged<uint, nint, void> _bindImage;
    private nint _context;
    private nint _surface;
    private uint _program;
    private uint _frameTexture;
    private uint _packedTexture;
    private uint _framebuffer;
    private int _sizeUniform;
    private int _maxTextureSize;
    private PackedNv12Layout _target;
    private bool _disposed;

    private AndroidVideoFrameConverter(nint display)
    {
        _display = display;
        _createImage = (delegate* unmanaged<nint, nint, uint, nint, int*, nint>)Load("eglCreateImageKHR"u8);
        _destroyImage = (delegate* unmanaged<nint, nint, uint>)Load("eglDestroyImageKHR"u8);
        _getClientBuffer = (delegate* unmanaged<nint, nint>)Load("eglGetNativeClientBufferANDROID"u8);
        _bindImage = (delegate* unmanaged<uint, nint, void>)Load("glEGLImageTargetTexture2DOES"u8);
    }

    /// <summary>Creates a converter, or returns <c>null</c> when the device's OpenGL driver cannot sample decoder frames.</summary>
    public static AndroidVideoFrameConverter? TryCreate()
    {
        // Shared with Android's own UI renderer. Android counts initializations, so Dispose terminates only this one.
        nint display = GetDisplay(0);
        if (display == 0 || Initialize(display, null, null) == 0)
        {
            return null;
        }

        var converter = new AndroidVideoFrameConverter(display);
        if (converter.Setup())
        {
            return converter;
        }

        converter.Dispose();
        return null;
    }

    /// <summary>Computes where the planes of a frame go; <c>false</c> when the frame is too large for this GPU.</summary>
    public bool TryLayout(int width, int height, out PackedNv12Layout layout) =>
        PackedNv12Layout.TryCreate(width, height, _maxTextureSize, out layout);

    /// <summary>
    /// Converts the visible <paramref name="width"/> × <paramref name="height"/> pixels of <paramref name="buffer"/> into
    /// <paramref name="destination"/>, which holds <paramref name="layout"/>'s two planes. Returns once the bytes are there.
    /// </summary>
    public bool TryConvert(nint buffer, int width, int height, in PackedNv12Layout layout, byte* destination)
    {
        nint clientBuffer = _getClientBuffer(buffer);
        if (clientBuffer == 0)
        {
            return false;
        }

        CurrentContext previous = CurrentContext.Capture();
        if (MakeCurrent(_display, _surface, _surface, _context) == 0)
        {
            return false;
        }

        nint image = 0;
        try
        {
            // Without this attribute the driver may discard the decoder's pixels.
            int* imageAttributes = stackalloc int[] { EglImagePreserved, EglTrue, EglNone };
            image = _createImage(_display, 0, EglNativeBufferAndroid, clientBuffer, imageAttributes);
            if (image == 0 || !EnsureTarget(in layout))
            {
                return false;
            }

            _bindImage(GlTextureExternal, image);
            Uniform2(_sizeUniform, width, height);
            DrawArrays(GlTriangles, 0, 3);
            ReadPixels(0, 0, layout.TextureWidth, layout.TextureHeight, GlRgba, GlUnsignedByte, destination);
            return GetError() == 0;
        }
        finally
        {
            if (image != 0)
            {
                _ = _destroyImage(_display, image);
            }

            previous.Restore(_display);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        // Destroying the context also frees its textures, framebuffer and program.
        if (_context != 0)
        {
            _ = DestroyContext(_display, _context);
            _context = 0;
        }

        if (_surface != 0)
        {
            _ = DestroySurface(_display, _surface);
            _surface = 0;
        }

        if (!_disposed)
        {
            _disposed = true;
            _ = Terminate(_display);
        }
    }

    private static nint Load(ReadOnlySpan<byte> name)
    {
        fixed (byte* text = name)
        {
            return GetProcAddress(text);
        }
    }

    private bool Setup()
    {
        if (_createImage == null || _destroyImage == null || _getClientBuffer == null || _bindImage == null)
        {
            return false;
        }

        int* configAttributes = stackalloc int[]
        {
            EglRenderableType, EglOpenGlEs3Bit, EglSurfaceType, EglPbufferBit,
            EglRedSize, 8, EglGreenSize, 8, EglBlueSize, 8, EglAlphaSize, 8, EglNone,
        };
        nint config;
        int configs;
        if (ChooseConfig(_display, configAttributes, &config, 1, &configs) == 0 || configs == 0)
        {
            return false;
        }

        int* contextAttributes = stackalloc int[] { EglContextClientVersion, 3, EglNone };
        int* surfaceAttributes = stackalloc int[] { EglWidth, 1, EglHeight, 1, EglNone };
        _context = CreateContext(_display, config, 0, contextAttributes);
        _surface = CreatePbufferSurface(_display, config, surfaceAttributes);
        if (_context == 0 || _surface == 0)
        {
            return false;
        }

        CurrentContext previous = CurrentContext.Capture();
        if (MakeCurrent(_display, _surface, _surface, _context) == 0)
        {
            return false;
        }

        try
        {
            // Raw YUV sampling returns the decoder's own values. Without it the driver converts to RGB and the shader back.
            _program = BuildProgram(rawYuv: true);
            if (_program == 0)
            {
                _program = BuildProgram(rawYuv: false);
            }

            if (_program == 0)
            {
                return false;
            }

            int maxTextureSize;
            GetInteger(GlMaxTextureSize, &maxTextureSize);
            _maxTextureSize = maxTextureSize;
            uint texture;
            GenTextures(1, &texture);
            _frameTexture = texture;
            uint framebuffer;
            GenFramebuffers(1, &framebuffer);
            _framebuffer = framebuffer;
            BindFramebuffer(GlFramebuffer, _framebuffer);
            BindTexture(GlTextureExternal, _frameTexture);
            TexParameter(GlTextureExternal, GlTextureMinFilter, GlNearest);
            TexParameter(GlTextureExternal, GlTextureMagFilter, GlNearest);
            UseProgram(_program);
            fixed (byte* name = "size"u8)
            {
                _sizeUniform = GetUniformLocation(_program, name);
            }

            Disable(GlDither);
            ClearErrors();
            return true;
        }
        finally
        {
            previous.Restore(_display);
        }
    }

    private bool EnsureTarget(in PackedNv12Layout layout)
    {
        if (_target == layout)
        {
            return true;
        }

        uint texture = _packedTexture;
        if (texture != 0)
        {
            DeleteTextures(1, &texture);
        }

        _target = default;
        GenTextures(1, &texture);
        _packedTexture = texture;
        BindTexture(GlTexture2D, texture);
        TexStorage2D(GlTexture2D, 1, GlRgba8, layout.TextureWidth, layout.TextureHeight);
        FramebufferTexture2D(GlFramebuffer, GlColorAttachment0, GlTexture2D, texture, 0);
        if (CheckFramebufferStatus(GlFramebuffer) != GlFramebufferComplete)
        {
            return false;
        }

        Viewport(0, 0, layout.TextureWidth, layout.TextureHeight);
        _target = layout;
        return true;
    }

    private static uint BuildProgram(bool rawYuv)
    {
        uint vertex = Compile(GlVertexShader, VertexShader, default);
        uint fragment = Compile(GlFragmentShader, rawYuv ? RawYuvHeader : RgbHeader, FragmentShader);
        uint program = 0;
        if (vertex != 0 && fragment != 0)
        {
            program = CreateProgram();
            AttachShader(program, vertex);
            AttachShader(program, fragment);
            LinkProgram(program);
            int linked;
            GetProgram(program, GlLinkStatus, &linked);
            if (linked == 0)
            {
                DeleteProgram(program);
                program = 0;
            }
        }

        DeleteShader(vertex);
        DeleteShader(fragment);
        return program;
    }

    private static uint Compile(uint kind, ReadOnlySpan<byte> header, ReadOnlySpan<byte> body)
    {
        uint shader = CreateShader(kind);
        fixed (byte* first = header)
        fixed (byte* second = body)
        {
            byte** sources = stackalloc byte*[] { first, second };
            int* lengths = stackalloc int[] { header.Length, body.Length };
            ShaderSource(shader, body.IsEmpty ? 1 : 2, sources, lengths);
        }

        CompileShader(shader);
        int compiled;
        GetShader(shader, GlCompileStatus, &compiled);
        if (compiled != 0)
        {
            return shader;
        }

        DeleteShader(shader);
        return 0;
    }

    private static void ClearErrors()
    {
        for (int i = 0; i < 16 && GetError() != 0; i++)
        {
        }
    }

    /// <summary>The calling thread's EGL binding, put back after each conversion.</summary>
    private readonly record struct CurrentContext(nint Display, nint Draw, nint Read, nint Context)
    {
        public static CurrentContext Capture() =>
            new(GetCurrentDisplay(), GetCurrentSurface(EglDraw), GetCurrentSurface(EglRead), GetCurrentContext());

        public void Restore(nint display) =>
            _ = Context != 0 ? MakeCurrent(Display, Draw, Read, Context) : MakeCurrent(display, 0, 0, 0);
    }

    private static ReadOnlySpan<byte> VertexShader =>
        """
        #version 300 es
        void main() {
            gl_Position = vec4(float((gl_VertexID & 1) << 2) - 1.0, float((gl_VertexID & 2) << 1) - 1.0, 0.0, 1.0);
        }
        """u8;

    private static ReadOnlySpan<byte> RawYuvHeader =>
        """
        #version 300 es
        #extension GL_OES_EGL_image_external_essl3 : require
        #extension GL_EXT_YUV_target : require
        precision highp float;
        precision highp int;
        uniform highp __samplerExternal2DY2YEXT frame;
        vec3 toYuv(vec3 yuv) { return yuv; }

        """u8;

    // Undoes the driver's BT.601 conversion, which restores the decoder's own values for limited-range video, whatever matrix
    // it uses. Full-range video comes out as limited range, which is how the frame is tagged. No clamping: saturated colors
    // leave the 0..1 range.
    private static ReadOnlySpan<byte> RgbHeader =>
        """
        #version 300 es
        #extension GL_OES_EGL_image_external_essl3 : require
        precision highp float;
        precision highp int;
        uniform highp samplerExternalOES frame;
        vec3 toYuv(vec3 rgb) {
            float luma = dot(rgb, vec3(0.299, 0.587, 0.114));
            return vec3(16.0 + 219.0 * luma, 128.0 + 224.0 * vec2((rgb.b - luma) / 1.772, (rgb.r - luma) / 1.402)) / 255.0;
        }

        """u8;

    // Four output bytes per pixel: Y0..Y3 in the first size.y rows, then U0 V0 U1 V1. Row 0 is the top of the picture.
    private static ReadOnlySpan<byte> FragmentShader =>
        """
        uniform ivec2 size;
        out vec4 bytes;
        vec3 yuv(int x, int y) { return toYuv(texelFetch(frame, min(ivec2(x, y), size - 1), 0).rgb); }
        vec2 chroma(int x, int y) {
            return (yuv(x, y).yz + yuv(x + 1, y).yz + yuv(x, y + 1).yz + yuv(x + 1, y + 1).yz) * 0.25;
        }
        void main() {
            ivec2 at = ivec2(gl_FragCoord.xy);
            int x = at.x * 4;
            if (at.y < size.y) {
                bytes = vec4(yuv(x, at.y).x, yuv(x + 1, at.y).x, yuv(x + 2, at.y).x, yuv(x + 3, at.y).x);
            } else {
                int y = (at.y - size.y) * 2;
                bytes = vec4(chroma(x, y), chroma(x + 2, y));
            }
        }
        """u8;
}
