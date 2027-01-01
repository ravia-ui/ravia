using Ravia.Camera;

namespace Ravia.Tests;

/// <summary>Helpers of the <c>M6a2CameraTests</c> cases, used by more than one suite.</summary>
internal static class M6a2CameraTestsSupport
{
    internal sealed class CameraHostRoot : RaviaComponent
    {
        public CameraFacing Facing { get; set; } = CameraFacing.Back;
        public CameraPreviewMode PreviewMode { get; set; } = CameraPreviewMode.GpuViewport;
        public BarcodeFormat BarcodeFormats { get; set; } = BarcodeFormat.None;
        public StyleOverride CameraStyle { get; set; }
        public bool Active { get; set; } = true;
        public bool Torch { get; set; }
        public bool MountCamera { get; set; } = true;
        public CameraView? MountedCamera { get; private set; }
        public List<BarcodeDetection> Barcodes { get; } = [];
        public List<CameraState> States { get; } = [];

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Direction = FlexDirection.Column,
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
            };
            _ = b.OpenCol(in root, selfId.Value);
            if (MountCamera)
            {
                if (!b.TryGetChild(selfId, 1u, 0u, out CameraView? cam, out ComponentId camId))
                {
                    cam = new CameraView
                    {
                        OnBarcodeDetected = new RaviaCallback<BarcodeDetection>(
                            this,
                            static (owner, d) => ((CameraHostRoot)owner).Barcodes.Add(d)),
                        OnStateChanged = new RaviaCallback<CameraState>(
                            this,
                            static (owner, s) => ((CameraHostRoot)owner).States.Add(s)),
                    };
                    camId = b.MountChild(selfId, 1u, 0u, cam);
                }

                cam.Facing = Facing;
                cam.PreviewMode = PreviewMode;
                cam.BarcodeFormats = BarcodeFormats;
                cam.Style = CameraStyle;
                cam.Active = Active;
                cam.Torch = Torch;
                MountedCamera = cam;
                b.RenderChild(cam, camId, paramsChanged: false, forceRender: true);
            }
            else
            {
                MountedCamera = null;
            }

            b.CloseCol();
        }
    }
}
