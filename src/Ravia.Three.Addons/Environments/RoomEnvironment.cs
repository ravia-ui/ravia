// Ported from three.js r186 (examples/jsm/environments/RoomEnvironment.js), MIT License.
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
namespace Ravia.Three.Addons.Environments;

/// <summary>A studio with a point light and six emissive panels for scene-based image lighting.</summary>
/// <remarks>Keep the room alive while a generated lighting target may need to capture it again.</remarks>
public sealed class RoomEnvironment : Scene, IDisposable
{
    private readonly BoxGeometry _geometry = new();
    private readonly List<Material> _materials = [];
    private bool _disposed;

    /// <summary>Builds the r186 room. Six individual meshes share one box material and geometry.</summary>
    public RoomEnvironment()
    {
        Name = nameof(RoomEnvironment);
        Position.Y = -3.5f;
        _geometry.DeleteAttribute("uv");

        var light = new PointLight(0xffffff, 900, 28, 2);
        light.Position.Set(0.418f, 16.199f, 0.300f);
        Add(light);

        var room = new MeshStandardMaterial { Side = Side.Back };
        var boxes = new MeshStandardMaterial();
        _materials.Add(room);
        _materials.Add(boxes);

        Box(room, -0.757f, 13.219f, 0.717f, 31.713f, 28.305f, 28.591f);
        Box(boxes, -10.906f, 2.009f, 1.846f, 2.328f, 7.905f, 4.651f, -0.195f);
        Box(boxes, -5.607f, -0.754f, -0.758f, 1.970f, 1.534f, 3.955f, 0.994f);
        Box(boxes, 6.167f, 0.857f, 7.803f, 3.927f, 6.285f, 3.687f, 0.561f);
        Box(boxes, -2.017f, 0.018f, 6.124f, 2.002f, 4.566f, 2.064f, 0.333f);
        Box(boxes, 2.291f, -0.756f, -2.621f, 1.546f, 1.552f, 1.496f, -0.286f);
        Box(boxes, -2.193f, -0.369f, -5.547f, 3.875f, 3.487f, 2.986f, 0.516f);

        Box(Panel(50), -16.116f, 14.37f, 8.208f, 0.1f, 2.428f, 2.739f);
        Box(Panel(50), -16.109f, 18.021f, -8.207f, 0.1f, 2.425f, 2.751f);
        Box(Panel(17), 14.904f, 12.198f, -1.832f, 0.15f, 4.265f, 6.331f);
        Box(Panel(43), -0.462f, 8.89f, 14.520f, 4.38f, 5.441f, 0.088f);
        Box(Panel(20), 3.235f, 11.486f, -12.541f, 2.5f, 2, 0.1f);
        Box(Panel(100), 0, 20, 0, 1, 0.1f, 1);
    }

    /// <summary>Releases only resources created by this room, including any removed from its graph.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _geometry.Dispose();
        foreach (Material material in _materials)
        {
            material.Dispose();
        }
    }

    private MeshLambertMaterial Panel(float intensity)
    {
        var material = new MeshLambertMaterial { EmissiveIntensity = intensity };
        material.Color = 0;
        material.Emissive = 0xffffff;
        _materials.Add(material);
        return material;
    }

    private void Box(Material material, float x, float y, float z, float sx, float sy, float sz, float yaw = 0)
    {
        var mesh = new Mesh(_geometry, material);
        mesh.Position.Set(x, y, z);
        mesh.Scale.Set(sx, sy, sz);
        mesh.Rotation.Y = yaw;
        Add(mesh);
    }
}
