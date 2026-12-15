using Ravia.Three.Interop;

namespace Ravia.Three;

/// <summary>Immutable reload recipe. The worker holds no reference to a renderer or a live texture.</summary>
internal sealed class EnvironmentDecode(ImageSource[] origins, IImageFetcher? fetcher, int type)
{
    internal IImageFetcher? Fetcher => fetcher;

    internal static DecodeJob Create<T>(T texture, ImageSource[] origins, IImageFetcher? fetcher,
        Action<T>? onLoad, Action<Exception>? onError, CancellationToken token, TaskCompletionSource<T>? completion)
        where T : Texture
    {
        foreach (ImageSource origin in origins)
        {
            ImageBytesReader.Validate(origin, nameof(origins));
        }

        TextureSource source = texture.Source;
        source.Data = null;
        source.Origin = origins[0];
        source.EnvironmentDecode = new EnvironmentDecode(origins, fetcher, texture.Type);
        var job = new DecodeJob(source, origins[0], fetcher, token)
        {
            Texture = texture,
            OnLoad = onLoad is null ? null : value => onLoad((T)value),
            OnError = onError,
            TypedCompletion = completion is null ? null : new EnvironmentCompletion<T>(completion),
        };
        if (token.CanBeCanceled)
        {
            job.Registration = token.Register(static state => DecodeScheduler.CancelQueued((DecodeJob)state!), job);
        }

        return job;
    }

    internal static Task<T> StartAsync<T>(T texture, ImageSource[] origins, IImageFetcher? fetcher, CancellationToken token)
        where T : Texture
    {
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        DecodeJob job = Create(texture, origins, fetcher, null, null, token, completion);
        DecodeScheduler.EnqueueLoad(job);
        return completion.Task;
    }

    internal async Task<EnvironmentPixels> ReadAsync(CancellationToken token)
    {
        bool cube = origins.Length == 6;
        int remaining = DecodeScheduler.MaxEncodedBytes;
        long budget = DecodeScheduler.PendingBytesCap;
        uint max = DecodeScheduler.MaxDecodeEdge;
        uint fit = Math.Min(max, (uint)Math.Sqrt(Math.Max(0, budget) / 24));
        var result = new EnvironmentPixels(origins.Length);
        try
        {
            for (int i = 0; i < origins.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                using UnmanagedByteBuffer buffer = await ImageBytesReader.ReadAsync(origins[i], fetcher, remaining, token)
                    .ConfigureAwait(false);
                remaining -= buffer.Length;
                bool hdr = RadianceDecoder.Matches(buffer.WrittenSpan);
                int faceType = hdr ? (cube ? ThreeConstants.HalfFloatType : type) : ThreeConstants.UnsignedByteType;
                if (remaining < 0 || (!cube && !hdr) || (i != 0 && result.Type != faceType))
                {
                    throw new InvalidDataException("Invalid environment image set or mixed pixel types.");
                }

                result.Type = faceType;
                TextureImage image;
                if (hdr)
                {
                    DecodedSourceImage view = RadianceDecoder.Decode(buffer.WrittenSpan, faceType, max, budget - result.Bytes, token);
                    result.Views[i] = view;
                    result.Bytes += ((RadiancePixels)view.Handle).ByteCount;
                    image = new TextureImage(view.Width, view.Height);
                }
                else
                {
                    if (fit == 0)
                    {
                        throw new InvalidDataException("No capacity for a cube.");
                    }

                    DecodedImageHandle native = DecodeScheduler.Decode(buffer, fit, out RaviaThreeDecodedImageInfo info);
                    result.Views[i] = new DecodedSourceImage(native, native.Width, native.Height);
                    result.Bytes += native.ByteCount;
                    image = new TextureImage(native.Width, native.Height)
                    {
                        NaturalWidth = (int)info.NaturalWidth,
                        NaturalHeight = (int)info.NaturalHeight,
                    };
                }

                result.Images[i] = image;
                if (result.Bytes > budget || (cube && (image.Width != image.Height ||
                    image.NaturalWidth != image.NaturalHeight || image.Width != result.Images[0].Width ||
                    image.NaturalWidth != result.Images[0].NaturalWidth)))
                {
                    throw new InvalidDataException("Cube faces must have identical square natural and decoded extents.");
                }
            }

            return result;
        }
        catch
        {
            result.Dispose();
            throw;
        }
    }
}

internal abstract class EnvironmentCompletion
{
    internal abstract void Cancel(CancellationToken token);
    internal abstract void Fail(Exception error);
    internal abstract void Succeed(Texture texture);
}

internal sealed class EnvironmentCompletion<T>(TaskCompletionSource<T> completion) : EnvironmentCompletion where T : Texture
{
    internal override void Cancel(CancellationToken token) => completion.TrySetCanceled(token);
    internal override void Fail(Exception error) => completion.TrySetException(error);
    internal override void Succeed(Texture texture) => completion.TrySetResult((T)texture);
}
