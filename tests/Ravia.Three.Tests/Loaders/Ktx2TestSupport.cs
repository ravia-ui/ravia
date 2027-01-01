using Ravia.Three.Addons.Loaders;
using Xunit;

namespace Ravia.Three.Tests.Loaders;

/// <summary>A file store the tests can edit between loads (recipe re-open).</summary>
internal class Ktx2TestStore
{
    internal readonly Dictionary<string, byte[]> Files = [];
    internal int Opens;
    private long _bytesRead;

    /// <summary>Hands out forward-only streams (an asset pack that cannot seek).</summary>
    internal bool ForwardOnly { get; set; }

    /// <summary>Bytes read from every stream handed out.</summary>
    internal long BytesRead => Interlocked.Read(ref _bytesRead);

    internal Stream? Open(string package, string path)
    {
        Opens++;
        return Files.TryGetValue(path, out byte[]? bytes) ? new Counting(this, bytes, ForwardOnly) : null;
    }

    // A wrapper (not a MemoryStream subclass): MemoryStream's async and span reads call back into its other
    // overloads for derived types, which would count one read several times.
    private sealed class Counting(Ktx2TestStore store, byte[] bytes, bool forwardOnly) : Stream
    {
        private readonly MemoryStream _inner = new(bytes, writable: false);

        public override bool CanRead => true;
        public override bool CanSeek => !forwardOnly;
        public override bool CanWrite => false;
        public override long Length => forwardOnly ? throw new NotSupportedException() : _inner.Length;

        public override long Position
        {
            get => forwardOnly ? throw new NotSupportedException() : _inner.Position;
            set => _inner.Position = forwardOnly ? throw new NotSupportedException() : value;
        }

        public override long Seek(long offset, SeekOrigin origin) =>
            forwardOnly ? throw new NotSupportedException() : _inner.Seek(offset, origin);

        public override int Read(byte[] buffer, int offset, int count) => Count(_inner.Read(buffer, offset, count));

        public override int Read(Span<byte> buffer) => Count(_inner.Read(buffer));

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Count(_inner.Read(buffer.Span)));

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            Task.FromResult(Count(_inner.Read(buffer, offset, count)));

        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing) _inner.Dispose();
            base.Dispose(disposing);
        }

        private int Count(int read)
        {
            Interlocked.Add(ref store._bytesRead, read);
            return read;
        }
    }
}

internal static class Ktx2TestSupport
{
    internal static CompressedTexture Load(DocumentLoop loop, KTX2Loader loader, string path)
    {
        var task = loader.LoadAsync("asset://Demo/" + path);
        loop.Wait(() => task.IsCompleted);
        return task.GetAwaiter().GetResult();
    }

    internal static Ktx2LoadException Fails(DocumentLoop loop, KTX2Loader loader, string path)
    {
        var task = loader.LoadAsync("asset://Demo/" + path);
        loop.Wait(() => task.IsCompleted);
        return Assert.Throws<Ktx2LoadException>(() => task.GetAwaiter().GetResult());
    }
}
