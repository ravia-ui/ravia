using System.Runtime.InteropServices;

namespace Ravia.Host.Android;

/// <summary>EGL and OpenGL ES 3 entry points used by the converter.</summary>
internal sealed unsafe partial class AndroidVideoFrameConverter
{
    private const int EglNone = 0x3038;
    private const int EglTrue = 1;
    private const int EglImagePreserved = 0x30D2;
    private const int EglAlphaSize = 0x3021;
    private const int EglBlueSize = 0x3022;
    private const int EglGreenSize = 0x3023;
    private const int EglRedSize = 0x3024;
    private const int EglSurfaceType = 0x3033;
    private const int EglPbufferBit = 0x0001;
    private const int EglRenderableType = 0x3040;
    private const int EglOpenGlEs3Bit = 0x0040;
    private const int EglContextClientVersion = 0x3098;
    private const int EglHeight = 0x3056;
    private const int EglWidth = 0x3057;
    private const int EglDraw = 0x3059;
    private const int EglRead = 0x305A;
    private const uint EglNativeBufferAndroid = 0x3140;
    private const uint GlTriangles = 0x0004;
    private const uint GlDither = 0x0BD0;
    private const uint GlMaxTextureSize = 0x0D33;
    private const uint GlTexture2D = 0x0DE1;
    private const uint GlUnsignedByte = 0x1401;
    private const uint GlRgba = 0x1908;
    private const int GlNearest = 0x2600;
    private const uint GlTextureMagFilter = 0x2800;
    private const uint GlTextureMinFilter = 0x2801;
    private const uint GlRgba8 = 0x8058;
    private const uint GlFragmentShader = 0x8B30;
    private const uint GlVertexShader = 0x8B31;
    private const uint GlCompileStatus = 0x8B81;
    private const uint GlLinkStatus = 0x8B82;
    private const uint GlFramebufferComplete = 0x8CD5;
    private const uint GlColorAttachment0 = 0x8CE0;
    private const uint GlFramebuffer = 0x8D40;
    private const uint GlTextureExternal = 0x8D65;

    [LibraryImport("EGL", EntryPoint = "eglGetDisplay")]
    private static partial nint GetDisplay(nint nativeDisplay);

    [LibraryImport("EGL", EntryPoint = "eglInitialize")]
    private static partial uint Initialize(nint display, int* major, int* minor);

    [LibraryImport("EGL", EntryPoint = "eglTerminate")]
    private static partial uint Terminate(nint display);

    [LibraryImport("EGL", EntryPoint = "eglChooseConfig")]
    private static partial uint ChooseConfig(nint display, int* attributes, nint* configs, int size, int* count);

    [LibraryImport("EGL", EntryPoint = "eglCreateContext")]
    private static partial nint CreateContext(nint display, nint config, nint share, int* attributes);

    [LibraryImport("EGL", EntryPoint = "eglCreatePbufferSurface")]
    private static partial nint CreatePbufferSurface(nint display, nint config, int* attributes);

    [LibraryImport("EGL", EntryPoint = "eglMakeCurrent")]
    private static partial uint MakeCurrent(nint display, nint draw, nint read, nint context);

    [LibraryImport("EGL", EntryPoint = "eglDestroyContext")]
    private static partial uint DestroyContext(nint display, nint context);

    [LibraryImport("EGL", EntryPoint = "eglDestroySurface")]
    private static partial uint DestroySurface(nint display, nint surface);

    [LibraryImport("EGL", EntryPoint = "eglGetCurrentDisplay")]
    private static partial nint GetCurrentDisplay();

    [LibraryImport("EGL", EntryPoint = "eglGetCurrentSurface")]
    private static partial nint GetCurrentSurface(int which);

    [LibraryImport("EGL", EntryPoint = "eglGetCurrentContext")]
    private static partial nint GetCurrentContext();

    [LibraryImport("EGL", EntryPoint = "eglGetProcAddress")]
    private static partial nint GetProcAddress(byte* name);

    [LibraryImport("GLESv3", EntryPoint = "glGetError")]
    private static partial uint GetError();

    [LibraryImport("GLESv3", EntryPoint = "glGetIntegerv")]
    private static partial void GetInteger(uint name, int* value);

    [LibraryImport("GLESv3", EntryPoint = "glDisable")]
    private static partial void Disable(uint capability);

    [LibraryImport("GLESv3", EntryPoint = "glViewport")]
    private static partial void Viewport(int x, int y, int width, int height);

    [LibraryImport("GLESv3", EntryPoint = "glGenTextures")]
    private static partial void GenTextures(int count, uint* textures);

    [LibraryImport("GLESv3", EntryPoint = "glDeleteTextures")]
    private static partial void DeleteTextures(int count, uint* textures);

    [LibraryImport("GLESv3", EntryPoint = "glBindTexture")]
    private static partial void BindTexture(uint target, uint texture);

    [LibraryImport("GLESv3", EntryPoint = "glTexParameteri")]
    private static partial void TexParameter(uint target, uint name, int value);

    [LibraryImport("GLESv3", EntryPoint = "glTexStorage2D")]
    private static partial void TexStorage2D(uint target, int levels, uint format, int width, int height);

    [LibraryImport("GLESv3", EntryPoint = "glGenFramebuffers")]
    private static partial void GenFramebuffers(int count, uint* framebuffers);

    [LibraryImport("GLESv3", EntryPoint = "glBindFramebuffer")]
    private static partial void BindFramebuffer(uint target, uint framebuffer);

    [LibraryImport("GLESv3", EntryPoint = "glFramebufferTexture2D")]
    private static partial void FramebufferTexture2D(uint target, uint attachment, uint textureTarget, uint texture, int level);

    [LibraryImport("GLESv3", EntryPoint = "glCheckFramebufferStatus")]
    private static partial uint CheckFramebufferStatus(uint target);

    [LibraryImport("GLESv3", EntryPoint = "glCreateShader")]
    private static partial uint CreateShader(uint kind);

    [LibraryImport("GLESv3", EntryPoint = "glShaderSource")]
    private static partial void ShaderSource(uint shader, int count, byte** sources, int* lengths);

    [LibraryImport("GLESv3", EntryPoint = "glCompileShader")]
    private static partial void CompileShader(uint shader);

    [LibraryImport("GLESv3", EntryPoint = "glGetShaderiv")]
    private static partial void GetShader(uint shader, uint name, int* value);

    [LibraryImport("GLESv3", EntryPoint = "glDeleteShader")]
    private static partial void DeleteShader(uint shader);

    [LibraryImport("GLESv3", EntryPoint = "glCreateProgram")]
    private static partial uint CreateProgram();

    [LibraryImport("GLESv3", EntryPoint = "glAttachShader")]
    private static partial void AttachShader(uint program, uint shader);

    [LibraryImport("GLESv3", EntryPoint = "glLinkProgram")]
    private static partial void LinkProgram(uint program);

    [LibraryImport("GLESv3", EntryPoint = "glGetProgramiv")]
    private static partial void GetProgram(uint program, uint name, int* value);

    [LibraryImport("GLESv3", EntryPoint = "glDeleteProgram")]
    private static partial void DeleteProgram(uint program);

    [LibraryImport("GLESv3", EntryPoint = "glUseProgram")]
    private static partial void UseProgram(uint program);

    [LibraryImport("GLESv3", EntryPoint = "glGetUniformLocation")]
    private static partial int GetUniformLocation(uint program, byte* name);

    [LibraryImport("GLESv3", EntryPoint = "glUniform2i")]
    private static partial void Uniform2(int location, int x, int y);

    [LibraryImport("GLESv3", EntryPoint = "glDrawArrays")]
    private static partial void DrawArrays(uint mode, int first, int count);

    [LibraryImport("GLESv3", EntryPoint = "glReadPixels")]
    private static partial void ReadPixels(int x, int y, int width, int height, uint format, uint type, void* pixels);
}
