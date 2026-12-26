using System.Text.Json;
using Ravia.Three.Loaders;

namespace Ravia.Three.Addons.Loaders;

public sealed partial class GLTFLoader
{
    /// <summary>Loads a complete scene asset on a bounded worker and publishes it on the manager's owner.</summary>
    public Task<GltfAsset> LoadAsync(string src, CancellationToken cancellationToken = default) =>
        (Task<GltfAsset>)(Subscribe(src, cancellationToken, scene: true) ?? Limit(scene: true));

    private sealed partial class Request
    {
        private GltfLoadException? _sceneFailure;
        private GltfTextures? _images;
        private CancellationTokenSource? _sceneStop;

        // The worker owns this reference until it transfers the document to publication.
        private GltfDocument? _joinableDocument;
        internal bool DocumentOnly => _joinableDocument is not null;

        private void Prepare(GLTFLoader owner, ModelAddress key, GltfDocument document)
        {
            Waiter[] batch;
            CancellationTokenSource construction;
            lock (owner._gate)
            {
                if (_ended) return;
                batch = _waiters.ToArray();
                foreach (var waiter in batch)
                    if (!waiter.WantsScene) waiter.Document = document.Share();

                // Only construction freezes the batch. Document subscribers can otherwise
                // keep joining until owner delivery, but a late scene needs a fresh worker.
                if (!Array.Exists(batch, static waiter => waiter.WantsScene))
                {
                    _joinableDocument = document;
                    return;
                }

                if (owner._inFlight.TryGetValue(key, out var current) && ReferenceEquals(current, this))
                    owner._inFlight.Remove(key);
                if (!Array.Exists(batch, static waiter => waiter.WantsScene && !waiter.IsCancelled)) return;
                _sceneStop = construction = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
            }

            GltfResourceSet? resources = null;
            try
            {
                construction.Token.ThrowIfCancellationRequested();
                resources = new GltfResourceSet(document)
                {
                    Ktx2Mask = owner._ktx2?.Mask,
                    Ktx2Loader = owner._ktx2,
                    Source = key,
                    Transport = owner._transport,
                };
                var builder = new GltfSceneBuilder(resources, _manager, construction.Token);
                _images = resources.Images;
                foreach (var waiter in batch)
                {
                    if (!waiter.WantsScene || waiter.IsCancelled) continue;
                    construction.Token.ThrowIfCancellationRequested();
                    GltfAsset asset = builder.Build();
                    lock (owner._gate)
                    {
                        if (!_ended && !waiter.IsCancelled && _waiters.Contains(waiter)) waiter.Asset = asset;
                        else asset.Dispose();
                    }
                }

                // Construction is over: geometry, animation and re-openable KTX2 bytes leave CPU memory (plan F3a-3
                // K12, §11). A document subscriber of this batch keeps every section.
                if (!Array.Exists(batch, static waiter => !waiter.WantsScene)) resources.Images?.ReleaseSections();
            }
            catch (OperationCanceledException) when (_stop.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException) when (construction.IsCancellationRequested)
            {
                // A surviving document subscriber still receives the validated document.
                _images = null;
            }
            catch (AssetFailure error)
            {
                _sceneFailure = Failure(error, key.Location);
            }
            catch (GltfLoadException error)
            {
                // A stable construction code (KHR_texture_basisu UnsupportedFormat) keeps its category and pointer.
                _sceneFailure = new GltfLoadException(error.Code, key.Location, error.Pointer, error.ResourceIndex);
            }
            catch (Exception error)
            {
                _sceneFailure = new GltfLoadException(error is OutOfMemoryException or OverflowException
                    ? "Limit" : "Malformed", key.Location);
            }
            finally
            {
                lock (owner._gate) _sceneStop = null;
                construction.Dispose();
                resources?.Release();
            }
        }

        private static GltfLoadException Failure(AssetFailure error, string location)
        {
            var info = error.Message.Length == 0 ? null : JsonSerializer.Deserialize(error.Message, AssetJson.Default.AssetDiagnostic);
            string code = error.Status switch { 3 => "Malformed", 4 => "Unsupported", 5 => "Limit", _ => "NativeFailure" };
            return new GltfLoadException(code, location, info?.Pointer ?? "", info?.Resource ?? -1) { Awaits = error.Awaits };
        }
    }
}
