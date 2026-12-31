using System.Runtime.InteropServices;
using Robust.Client.Graphics;

namespace OpenDreamClient.Rendering.View3D;

/// <summary>
/// Puts quads of the 3D world through the camera, and draws those that share a texture and shader together. While the click
/// map is being filled they go on that instead.
/// </summary>
internal sealed class QuadBatch(IView3DOverlay overlay, View3DCamera camera) {
    private const int MaxVertices = 6 * 2048;

    /// <summary>
    /// The corners of the quad about to be queued: map coordinates, and height in tiles. Each quad sets them again.
    /// </summary>
    public readonly Vector3[] World = new Vector3[4];

    /// <summary>The texture coordinates of its corners</summary>
    public readonly Vector2[] UV = new Vector2[4];

    /// <summary>The colors of its corners, if they differ</summary>
    public readonly Color[] Colors = new Color[4];

    private readonly Vector2[] _projected = new Vector2[4];
    private readonly List<DrawVertexUV2DColor> _vertices = new();
    private Texture? _texture;
    private ShaderInstance? _shader;

    private DrawingHandleWorld _handle = default!;
    private Vector2i _targetSize;

    /// <summary>
    /// Quads are drawn as the water reflects them: upside down, below its surface
    /// </summary>
    public bool IsMirrored;

    /// <summary>
    /// Sets what's drawn onto
    /// </summary>
    /// <param name="handle">Draws onto the current render target</param>
    /// <param name="targetSize">The render target's size, in icon pixels</param>
    public void SetTarget(DrawingHandleWorld handle, Vector2i targetSize) {
        _handle = handle;
        _targetSize = targetSize;
    }

    /// <summary>
    /// Forgets the queued quads
    /// </summary>
    public void Clear() {
        _vertices.Clear();
        _texture = null;
        _shader = null;
    }

    public void SetCorner(int corner, Vector3 world, Vector2 uv) {
        World[corner] = world;
        UV[corner] = uv;
    }

    /// <summary>
    /// Queues the quad in <see cref="World"/> and <see cref="UV"/> with a sprite's texture, color and shader
    /// </summary>
    public void Queue(SpriteQuad quad) {
        Queue(quad.Source, quad.Shader, quad.Color, World, UV);
    }

    /// <summary>
    /// Queues the quad in <see cref="World"/> showing a whole sprite
    /// </summary>
    public void QueueWhole(SpriteQuad quad) {
        Queue(quad.Source, quad.Shader, quad.Color, World, quad.CornerUVs);
    }

    /// <summary>
    /// Queues the quad in <see cref="World"/> and <see cref="UV"/>
    /// </summary>
    /// <param name="source">Its texture. Not part of an atlas, see <see cref="SourceTexture"/>.</param>
    /// <param name="shader">Draws it, or null to draw it like an icon</param>
    /// <param name="color">Multiplies the texture's colors</param>
    public void Queue(Texture source, ShaderInstance? shader, Color color) {
        Queue(source, shader, color, World, UV);
    }

    public void Queue(Texture source, ShaderInstance? shader, Color color, Vector3[] corners, Vector2[] uvs) {
        Array.Fill(Colors, color);
        Queue(source, shader, Colors, corners, uvs);
    }

    public void Queue(Texture source, ShaderInstance? shader, Color[] colors, Vector3[] corners, Vector2[] uvs) {
        if (IsMirrored && corners[0].Z > WaterDrawer.Level && corners[0].Z == corners[2].Z && corners[1].Z == corners[2].Z)
            return; // The top of something, which can't be seen from the water

        var projected = _projected;
        for (var i = 0; i < 4; i++) {
            var corner = corners[i];
            if (IsMirrored)
                corner.Z = WaterDrawer.Mirror(corner.Z);
            if (!camera.Project(corner, out var point, out _))
                return;

            projected[i] = camera.MapToTarget(point, _targetSize) * overlay.DrawScale;
        }

        if (overlay.IsFillingClickMap) {
            overlay.AddClickable(source, projected, uvs, colors[0], shader);
            return;
        }

        if (_vertices.Count > 0 && (_texture != source || _shader != shader || _vertices.Count >= MaxVertices))
            Flush();

        _texture = source;
        _shader = shader;
        _vertices.Add(new(projected[0], uvs[0], colors[0]));
        _vertices.Add(new(projected[1], uvs[1], colors[1]));
        _vertices.Add(new(projected[2], uvs[2], colors[2]));
        _vertices.Add(new(projected[0], uvs[0], colors[0]));
        _vertices.Add(new(projected[2], uvs[2], colors[2]));
        _vertices.Add(new(projected[3], uvs[3], colors[3]));
    }

    /// <summary>
    /// Draws the queued quads. Anything else drawn onto the same render target must come after this.
    /// </summary>
    public void Flush() {
        if (_vertices.Count == 0)
            return;

        _handle.UseShader(_shader ?? overlay.IconInstance);
        _handle.SetTransform(Matrix3x2.Identity);
        _handle.DrawPrimitives(DrawPrimitiveTopology.TriangleList, _texture!, CollectionsMarshal.AsSpan(_vertices));
        Clear();
    }
}
