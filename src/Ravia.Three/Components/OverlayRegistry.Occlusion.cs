namespace Ravia.Three.Components;

internal sealed partial class OverlayRegistry
{
    /// <summary>Labels that may use <c>Occlude</c> in one canvas; each casts one ray per canvas frame.</summary>
    internal const int OcclusionLimit = 8;

    private Raycaster? _rays;
    private bool _warnedOcclusion;

    /// <summary>What casts the rays and holds their trees (tests).</summary>
    internal Raycaster? OcclusionRays => _rays;

    /// <summary>Rays cast so far (tests).</summary>
    internal long Rays { get; private set; }

    /// <summary>Casts one ray for each of the eight oldest <c>Occlude</c> labels. The rest are shown as if nothing hid them.</summary>
    private void TestOcclusion(Camera camera)
    {
        uint last = 0;
        int next = NextOccluded(last);
        if (next < 0) return;

        _rays ??= new Raycaster { WakeRenderer = state.Renderer };
        _rays.BeginOcclusion();
        for (int i = 0; i < OcclusionLimit && next >= 0; i++)
        {
            ref HtmlSlot slot = ref Html[next];
            last = slot.Sequence;
            if (slot.Placed) Cast(ref slot, _rays, camera);
            next = NextOccluded(last);
        }

        _rays.EndOcclusion();
        if (next < 0) return;
        Warn(ref _warnedOcclusion, "THREE.Html: at most 8 labels per canvas use Occlude; the others are always shown.");
        for (; next >= 0; next = NextOccluded(last))
        {
            ref HtmlSlot slot = ref Html[next];
            last = slot.Sequence;
            slot.Occluded = false;
            slot.OcclusionKnown = true;
        }
    }

    /// <summary>
    /// Returns the acceleration trees when no label uses <c>Occlude</c> any longer. Called once a render and its removals are
    /// over: in between, one label may have stopped before another starts. It cannot wait for a canvas frame, as none may follow.
    /// </summary>
    internal void ReleaseUnusedRays()
    {
        if (_rays is not null && NextOccluded(0) < 0) ReleaseRays();
    }

    private void ReleaseRays()
    {
        _rays?.Dispose();
        _rays = null;
    }

    /// <summary>The oldest <c>Occlude</c> label newer than <paramref name="after"/>, so the choice of eight is stable.</summary>
    private int NextOccluded(uint after)
    {
        int best = -1;
        for (int i = 0; i < HtmlCount; i++)
        {
            int index = HtmlOrder[i];
            ref HtmlSlot slot = ref Html[index];
            if (slot.Occlude && slot.Sequence > after && (best < 0 || slot.Sequence < Html[best].Sequence)) best = index;
        }

        return best;
    }

    private void Cast(ref HtmlSlot slot, Raycaster rays, Camera camera)
    {
        Vector3 origin = default, anchor = default, direction;
        anchor.SetFromMatrixPosition(slot.Anchor.MatrixWorld);
        origin.SetFromMatrixPosition(camera.MatrixWorld);
        float distance;
        if (camera is Three.PerspectiveCamera)
        {
            direction = anchor;
            direction.Sub(origin);
            distance = direction.Length();
        }
        else
        {
            // Parallel rays: start on the camera plane, straight in front of the label.
            direction = new Vector3(0, 0, -1);
            direction.TransformDirection(camera.MatrixWorld);
            Vector3 offset = anchor;
            offset.Sub(origin);
            distance = offset.Dot(direction);
            origin = anchor;
            origin.AddScaledVector(direction, -distance);
        }

        float far = distance - MathF.Max(1e-4f, distance * 1e-5f);
        if (!(far > 0)) return;
        Rays++;

        // A label on a mesh sits at its surface or inside it: the mesh itself must not hide it.
        OcclusionResult result = rays.TestOcclusion(state.Scene, camera, slot.Anchor.Parent as Three.Mesh, origin, direction, far);
        if (result == OcclusionResult.Pending) return;
        slot.Occluded = result == OcclusionResult.Blocked;
        slot.OcclusionKnown = true;
    }
}
