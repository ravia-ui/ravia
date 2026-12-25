// The label scale is the objectScale helper of drei's Html (src/web/Html.tsx) times distanceFactor.
namespace Ravia.Three.Components;

internal sealed partial class OverlayRegistry
{
    private const float PixelTolerance = .01f;
    private const float ScaleTolerance = 1e-4f;

    // Smallest clip-space w kept when a box crosses the camera plane.
    private const float NearW = 1e-5f;

    private float _pixelRatio;

    /// <summary>A projected label anchor: logical pixels from the view's top left, scale, and distance from the camera.</summary>
    internal readonly record struct Projected(float X, float Y, float Scale, float Distance);

    /// <summary>
    /// Projects a world point into a view of the given logical size. False behind the camera, outside its near and far
    /// planes, for a non-finite result and for an empty view. A <paramref name="factor"/> of zero means no distance scaling.
    /// </summary>
    internal static bool TryProject(Camera camera, in Vector3 world, float width, float height, float factor, out Projected result)
    {
        result = default;
        if (!(width > 0) || !(height > 0)) return false;
        Vector3 view = world;
        view.ApplyMatrix4(camera.MatrixWorldInverse);
        Vector4 clip = new(view.X, view.Y, view.Z, 1);
        clip.ApplyMatrix4(camera.ProjectionMatrix);
        if (!(view.Z < 0) || !Raycaster.IsInDepthRange(camera, clip)) return false;

        bool perspective = camera is Three.PerspectiveCamera;
        float distance = -view.Z;
        if (perspective)
        {
            Vector3 eye = default;
            eye.SetFromMatrixPosition(camera.MatrixWorld);
            distance = eye.DistanceTo(world);
        }

        float scale = 1;
        if (factor > 0)
        {
            scale = camera switch
            {
                Three.PerspectiveCamera p => factor / (2 * MathF.Tan(p.Fov * MathF.PI / 360) * distance),
                Three.OrthographicCamera o => o.Zoom * factor,
                _ => 1,
            };
        }

        float x = ((clip.X / clip.W) + 1) * width / 2, y = (1 - (clip.Y / clip.W)) * height / 2;
        if (!float.IsFinite(x) || !float.IsFinite(y) || !float.IsFinite(scale) || !float.IsFinite(distance)) return false;
        result = new Projected(x, y, scale, distance);
        return true;
    }

    /// <summary>Rounds to a whole device pixel so text stays sharp.</summary>
    internal static float Snap(float value, float dpr)
    {
        float ratio = dpr > 0 && float.IsFinite(dpr) ? dpr : 1;
        return MathF.Round(value * ratio) / ratio;
    }

    /// <summary>Whether a label is drawn: placed, not occluded, and at least partly inside the view.</summary>
    internal bool IsShown(in HtmlSlot slot)
    {
        if (!slot.Placed || !(slot.Width > 0) || !(slot.Height > 0) || (slot.Occlude && (slot.Occluded || !slot.OcclusionKnown))) return false;
        float dpr = state.View?.HostPixelRatio ?? 1;
        return Overlaps(slot.Place.X, slot.Width, slot.Place.Scale, state.Size.X, dpr) &&
            Overlaps(slot.Place.Y, slot.Height, slot.Place.Scale, state.Size.Y, dpr);

        // The label host snaps the unscaled box, then scales it around its centre.
        static bool Overlaps(float anchor, float size, float scale, float view, float dpr)
        {
            float centre = Snap(anchor - (size / 2), dpr) + (size / 2), half = size * scale / 2;
            return centre + half > 0 && centre - half < view;
        }
    }

    /// <summary>
    /// Runs after the canvas rendered, when world and camera matrices are current: places every label and proxy, tests
    /// occlusion, and asks the layers for one render if anything differs from what they last drew.
    /// </summary>
    internal void Update()
    {
        if (HtmlCount + ProxyCount == 0) return;
        Camera camera = state.Camera;
        for (int i = 0; i < HtmlCount; i++)
        {
            ref HtmlSlot slot = ref Html[HtmlOrder[i]];
            Vector3 world = default;
            world.SetFromMatrixPosition(slot.Anchor.MatrixWorld);
            slot.Placed = IsVisibleInScene(slot.Anchor, state.Scene) &&
                TryProject(camera, world, state.Size.X, state.Size.Y, slot.Factor, out slot.Place);
        }

        TestOcclusion(camera);
        bool changed = SortByDepth();

        // Labels sit on whole device pixels: a window that moves to another screen needs them placed again.
        float ratio = state.View?.HostPixelRatio ?? 1;
        changed |= ratio != _pixelRatio && HtmlCount > 0;
        _pixelRatio = ratio;
        for (int i = 0; i < HtmlCount; i++) changed |= Differs(Html[HtmlOrder[i]]);

        for (int i = 0; i < ProxyCount; i++)
        {
            ref ProxySlot slot = ref Proxies[ProxyOrder[i]];
            slot.Visible = IsVisibleInScene(slot.Target, state.Scene) && TryCover(slot.Target, camera, out slot.Area);
            changed |= slot.Visible != slot.Drawn || (slot.Visible && Moved(slot.Area, slot.DrawnArea));
        }

        if (changed) RefreshLayers();
    }

    private bool Differs(in HtmlSlot slot)
    {
        bool shown = IsShown(slot);
        if (shown != slot.Drawn) return true;
        return shown && (MathF.Abs(slot.Place.X - slot.DrawnPlace.X) > PixelTolerance ||
            MathF.Abs(slot.Place.Y - slot.DrawnPlace.Y) > PixelTolerance ||
            MathF.Abs(slot.Place.Scale - slot.DrawnPlace.Scale) > ScaleTolerance);
    }

    private static bool Moved(in Bounds a, in Bounds b) =>
        MathF.Abs(a.Left - b.Left) > PixelTolerance || MathF.Abs(a.Top - b.Top) > PixelTolerance ||
        MathF.Abs(a.Right - b.Right) > PixelTolerance || MathF.Abs(a.Bottom - b.Bottom) > PixelTolerance;

    /// <summary>Orders labels far to near (the nearest paints last), oldest first at equal distance. True if the order changed.</summary>
    private bool SortByDepth()
    {
        bool moved = false;
        for (int i = 1; i < HtmlCount; i++)
        {
            int index = HtmlOrder[i], j = i;
            while (j > 0 && Before(Html[index], Html[HtmlOrder[j - 1]]))
            {
                HtmlOrder[j] = HtmlOrder[j - 1];
                j--;
            }

            moved |= j != i;
            HtmlOrder[j] = index;
        }

        return moved;

        static bool Before(in HtmlSlot a, in HtmlSlot b) => a.Place.Distance != b.Place.Distance
            ? a.Place.Distance > b.Place.Distance
            : a.Sequence < b.Sequence;
    }

    /// <summary>Whether a node belongs to a scene and neither it nor an ancestor is hidden.</summary>
    internal static bool IsVisibleInScene(Object3D node, Object3D scene)
    {
        for (Object3D? at = node; at != null; at = at.Parent)
        {
            if (!at.Visible) return false;
            if (ReferenceEquals(at, scene)) return true;
        }

        return false;
    }

    /// <summary>The part of the view covered by the boxes of an object's drawn meshes; false when none of it is in view.</summary>
    private bool TryCover(Object3D target, Camera camera, out Bounds area)
    {
        area = default;
        float width = state.Size.X, height = state.Size.Y;
        Box3 box = new();
        Enclose(target, camera, ref box);
        if (box.IsEmpty() || !(width > 0) || !(height > 0)) return false;

        Matrix4 toClip = camera.ProjectionMatrix;
        toClip.Multiply(camera.MatrixWorldInverse);
        Span<Vector4> corners = stackalloc Vector4[8];
        bool beforeDepth = true, pastDepth = true;
        bool halfDepth = camera.ReversedDepth || camera.CoordinateSystem != CoordinateSystem.WebGL;
        for (int i = 0; i < 8; i++)
        {
            Vector4 corner = new((i & 1) == 0 ? box.Min.X : box.Max.X, (i & 2) == 0 ? box.Min.Y : box.Max.Y, (i & 4) == 0 ? box.Min.Z : box.Max.Z, 1);
            corner.ApplyMatrix4(toClip);
            corners[i] = corner;
            beforeDepth &= corner.Z < (halfDepth ? 0 : -corner.W);
            pastDepth &= corner.Z > corner.W;
        }

        if (beforeDepth || pastDepth) return false;
        float left = float.PositiveInfinity, top = float.PositiveInfinity, right = float.NegativeInfinity, bottom = float.NegativeInfinity;
        for (int i = 0; i < 8; i++)
        {
            // The three edges leaving corner i towards a higher index; cut where they pass behind the camera.
            for (int bit = 1; bit < 8; bit <<= 1)
            {
                if ((i & bit) != 0) continue;
                Vector4 a = corners[i], b = corners[i | bit];
                if (a.W < NearW && b.W < NearW) continue;
                if (a.W < NearW) a = Cut(a, b);
                else if (b.W < NearW) b = Cut(b, a);
                Add(a);
                Add(b);
            }
        }

        left = MathF.Max(left, 0);
        top = MathF.Max(top, 0);
        right = MathF.Min(right, width);
        bottom = MathF.Min(bottom, height);
        if (!(right > left) || !(bottom > top)) return false;
        area = new Bounds(left, top, right, bottom);
        return true;

        void Add(in Vector4 p)
        {
            float x = ((p.X / p.W) + 1) * width / 2, y = (1 - (p.Y / p.W)) * height / 2;
            left = MathF.Min(left, x);
            right = MathF.Max(right, x);
            top = MathF.Min(top, y);
            bottom = MathF.Max(bottom, y);
        }

        static Vector4 Cut(in Vector4 behind, in Vector4 front)
        {
            float t = (NearW - behind.W) / (front.W - behind.W);
            return new Vector4(behind.X + ((front.X - behind.X) * t), behind.Y + ((front.Y - behind.Y) * t),
                behind.Z + ((front.Z - behind.Z) * t), NearW);
        }
    }

    /// <summary>Unites the world boxes of the meshes the camera draws under <paramref name="node"/>.</summary>
    private static void Enclose(Object3D node, Camera camera, ref Box3 box)
    {
        if (!node.Visible) return;
        if (node is Three.Mesh { Material.Visible: true } mesh && camera.Layers.Test(mesh.Layers))
        {
            BufferGeometry geometry = mesh.Geometry;
            if (Raycaster.TryGetTriangles(geometry, out _, out _, out _))
            {
                if (geometry.BoundingBox is null) geometry.ComputeBoundingBox();
                if (geometry.BoundingBox is { } local && !local.IsEmpty())
                {
                    local.ApplyMatrix4(mesh.MatrixWorld);
                    box.Union(local);
                }
            }
        }

        List<Object3D> children = node.Children.Items;
        for (int i = 0; i < children.Count; i++) Enclose(children[i], camera, ref box);
    }
}
