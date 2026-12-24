using OpenDreamShared.Dream;
using Robust.Client.Graphics;

namespace OpenDreamClient.Rendering.View3D;

/// <summary>
/// Draws what's under the floor (<see cref="UnderFloor"/>): the sides of the holes that show it, and the parts of the sprites
/// down there that the camera sees through them
/// </summary>
internal sealed class HoleDrawer(IView3DOverlay overlay, QuadBatch batch, View3DCamera camera, ClientView3DRulesManager rules,
    View3DTiles tiles) {
    /// <summary>
    /// How far out from the sides the bottom is darker, in tiles
    /// </summary>
    private const float ShadeWidth = 0.2f;

    private static readonly Color ShadeColor = Color.Black.WithAlpha(0.45f);

    /// <summary>The edge of the floor, at the top of the sides</summary>
    private static readonly Color LipColor = TileLighting.Gray(0.42f);

    private static readonly Color TopColor = TileLighting.Gray(0.26f);
    private static readonly Color BottomColor = TileLighting.Gray(0.1f);

    /// <summary>
    /// Fills the slivers that are left at corners where a hole goes round the floor
    /// </summary>
    private static readonly Color BackColor = TileLighting.Gray(0.16f);

    private readonly HoleClipper _clipper = new(camera);
    private readonly HoleClipper.Corner[] _corners = new HoleClipper.Corner[4];

    /// <summary>
    /// The plane the sides go on, under everything there. Null until it's looked for.
    /// </summary>
    private DreamPlane? _plane;

    /// <summary>
    /// Forgets the last frame's planes
    /// </summary>
    public void Clear() {
        _plane = null;
    }

    /// <summary>
    /// Draws the sides of the holes, if a plane is the one they go on
    /// </summary>
    public void DrawSides(DreamPlane plane) {
        if (tiles.Holes.Count == 0 || plane != (_plane ??= FindPlane()))
            return;

        var pixel = 1f / camera.IconSize;
        var bottom = -rules.Current.UnderFloorDepth - pixel; // The bottom is drawn over the rest

        foreach (var hole in tiles.Holes.Values) {
            if (!hole.IsClear) {
                DrawFade(hole, new Vector3(hole.Corner, 0), new Vector3(hole.Corner + Vector2.UnitX, 0), new Vector3(hole.Corner + Vector2.One, 0),
                    new Vector3(hole.Corner + Vector2.UnitY, 0), BackColor, BackColor);
            }
        }

        foreach (var hole in tiles.Holes.Values) {
            foreach (var step in BoxSides.Steps) {
                if ((hole.Closed & View3DTurn.DirectionOf(step)) == 0)
                    continue;

                var (left, right) = EdgeOf(hole, step);
                if (Vector2.Dot(camera.GroundPosition - left, step) >= 0)
                    continue; // The camera's behind it

                DrawFade(hole, new Vector3(left, -pixel), new Vector3(right, -pixel), new Vector3(right, 0), new Vector3(left, 0),
                    LipColor, LipColor);
                DrawFade(hole, new Vector3(left, bottom), new Vector3(right, bottom), new Vector3(right, -pixel), new Vector3(left, -pixel),
                    BottomColor, TopColor);
            }
        }
    }

    /// <summary>
    /// Draws the bottom of a hole again where it goes on under the tiles beside it that aren't drawn, as far as it's seen
    /// through this one
    /// </summary>
    /// <param name="quad">The bottom of the hole</param>
    /// <param name="hole">The hole</param>
    /// <param name="height">How high the bottom is</param>
    public void DrawPastUnseen(SpriteQuad quad, UnderFloor.Hole hole, float height) {
        if (hole.Unseen == AtomDirection.None)
            return;

        foreach (var step in BoxSides.Steps) {
            var side = View3DTurn.DirectionOf(step);
            if ((hole.Unseen & side) == 0)
                continue;

            for (var i = 0; i < 4; i++)
                _corners[i] = new HoleClipper.Corner(new Vector3(quad.Corners[i] + step, height), quad.CornerUVs[i], quad.Color);

            QueueCut(hole with { Closed = hole.Closed | side }, quad.Source, quad.Shader);
        }
    }

    /// <summary>
    /// Darkens the bottom of a hole along its sides
    /// </summary>
    /// <param name="hole">The hole</param>
    /// <param name="height">How high the bottom is</param>
    public void DrawShade(UnderFloor.Hole hole, float height) {
        foreach (var step in BoxSides.Steps) {
            if ((hole.Closed & View3DTurn.DirectionOf(step)) == 0)
                continue;

            var (left, right) = EdgeOf(hole, step);
            var inward = (Vector2)step * -ShadeWidth;
            DrawFade(hole, new Vector3(left + inward, height), new Vector3(right + inward, height), new Vector3(right, height),
                new Vector3(left, height), ShadeColor.WithAlpha(0f), ShadeColor);
        }
    }

    /// <summary>
    /// The ends of one edge of a hole, as someone in it sees them
    /// </summary>
    private static (Vector2 Left, Vector2 Right) EdgeOf(UnderFloor.Hole hole, Vector2i outward) {
        var middle = hole.Corner + new Vector2(0.5f) + (Vector2)outward / 2;
        var toRight = new Vector2(outward.Y, -outward.X) / 2;

        return (middle - toRight, middle + toRight);
    }

    /// <summary>
    /// Queues the part of a quad under the floor that the camera sees
    /// </summary>
    /// <param name="sprite">The sprite it belongs to</param>
    /// <param name="source">Its texture. Not part of an atlas, see <see cref="SourceTexture"/>.</param>
    /// <param name="shader">Draws it, or null for the default</param>
    /// <param name="color">Multiplies the texture's colors</param>
    /// <param name="corners">Its corners, going round it</param>
    /// <param name="uvs">Their texture coordinates</param>
    public void Queue(View3DSprite sprite, Texture source, ShaderInstance? shader, Color color, Vector3[] corners, Vector2[] uvs) {
        if (!tiles.Holes.TryGetValue(sprite.AtomTile, out var hole) || hole.Closed == AtomDirection.None) {
            batch.Queue(source, shader, color, corners, uvs);
            return;
        }

        for (var i = 0; i < 4; i++)
            _corners[i] = new HoleClipper.Corner(corners[i], uvs[i], color);

        QueueCut(hole, source, shader);
    }

    private void DrawFade(UnderFloor.Hole hole, Vector3 bottomLeft, Vector3 bottomRight, Vector3 topRight, Vector3 topLeft, Color bottom,
        Color top) {
        var white = SourceTexture.Find(Texture.White, out var uv);

        _corners[0] = new HoleClipper.Corner(bottomLeft, uv.Center, bottom);
        _corners[1] = new HoleClipper.Corner(bottomRight, uv.Center, bottom);
        _corners[2] = new HoleClipper.Corner(topRight, uv.Center, top);
        _corners[3] = new HoleClipper.Corner(topLeft, uv.Center, top);
        QueueCut(hole, white, null);
    }

    private void QueueCut(UnderFloor.Hole hole, Texture source, ShaderInstance? shader) {
        var corners = _clipper.Cut(_corners, hole.Corner, hole.Closed);

        // A fan of quads: two triangles each, the last with no area if there's an odd one left
        for (var i = 1; i + 1 < corners.Count; i += 2) {
            SetCorner(0, corners[0]);
            SetCorner(1, corners[i]);
            SetCorner(2, corners[i + 1]);
            SetCorner(3, corners[Math.Min(i + 2, corners.Count - 1)]);
            batch.Queue(source, shader, batch.Colors, batch.World, batch.UV);
        }

        return;

        void SetCorner(int index, HoleClipper.Corner corner) {
            batch.SetCorner(index, corner.World, corner.UV);
            batch.Colors[index] = corner.Color;
        }
    }

    /// <summary>
    /// The lowest plane of what's under the floor that has anything on it, or the floor's own if none does
    /// </summary>
    private DreamPlane? FindPlane() {
        var lowest = int.MaxValue;
        foreach (var (index, plane) in overlay.Planes) {
            if (index >= rules.Current.UnderFloorPlane && index < lowest && plane.Sprites.Count > 0)
                lowest = index;
        }

        return overlay.Planes.GetValueOrDefault(lowest);
    }
}
