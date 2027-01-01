using Xunit;

namespace Ravia.Runtime.Tests.Images;

public sealed class ImagePipelineTests
{
    [Fact]
    public void ImageSource_ImplicitConversion_And_Equality_WorkZeroBoxing()
    {
        ImageSource empty = (string?)null;
        Assert.True(empty.IsEmpty);
        Assert.Equal(ImageSourceKind.None, empty.Kind);

        ImageSource local = "assets/avatar.png";
        Assert.Equal(ImageSourceKind.File, local.Kind);
        Assert.Equal("assets/avatar.png", local.Location);
        Assert.Equal(ImageSource.FromFile("assets/avatar.png"), local);

        ImageSource https = "https://example.com/a.jpg";
        Assert.Equal(ImageSourceKind.Uri, https.Kind);
        Assert.Equal(ImageSource.FromUri("https://example.com/a.jpg"), https);

        ImageSource http = "http://example.com/b.png";
        Assert.Equal(ImageSourceKind.Uri, http.Kind);

        byte[] payload = [1, 2, 3, 4];
        ImageSource mem = ImageSource.FromBytes("ravia://mem", payload);
        Assert.Equal(ImageSourceKind.Memory, mem.Kind);
        Assert.Equal(4, mem.Bytes.Length);
        Assert.True(ImageSource.FromBytes("ravia://mem", ReadOnlyMemory<byte>.Empty).IsEmpty);
        Assert.NotEqual(local, https);
        Assert.True(local != https);
    }

    [Fact]
    public void UnmanagedByteBuffer_Appends_EnforcesCap_And_IsDoubleDisposeSafe()
    {
        using var buf = new UnmanagedByteBuffer(16);
        Assert.True(buf.TryAppend("hello "u8, maxBytes: 32));
        Assert.True(buf.TryAppend("world"u8, maxBytes: 32));
        Assert.Equal(11, buf.Length);
        Assert.True(buf.WrittenSpan.SequenceEqual("hello world"u8));

        // Rejects chunk exceeding maxBytes without corrupting written bytes.
        byte[] huge = new byte[40];
        Assert.False(buf.TryAppend(huge, maxBytes: 32));
        Assert.Equal(11, buf.Length);

        // Double dispose must be a clean no-op.
        buf.Dispose();
        buf.Dispose();
        Assert.Equal(0, buf.Length);
        Assert.True(buf.WrittenSpan.IsEmpty);
    }
}
