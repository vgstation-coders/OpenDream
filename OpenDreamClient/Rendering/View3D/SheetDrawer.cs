namespace OpenDreamClient.Rendering.View3D;

/// <summary>
/// Draws sprites that are still flat in 3D: on the ground, on top of a bed, or against the side of a box
/// </summary>
internal sealed class SheetDrawer(IView3DOverlay overlay, QuadBatch batch, View3DCamera camera, View3DTiles tiles, Fog fog, HoleDrawer holes) {
    private readonly Vector3[] _piece = new Vector3[4];

    /// <summary>
    /// Draws a sprite lying on the ground, or under the floor
    /// </summary>
    public void DrawFlat(SpriteQuad quad) {
        var sprite = quad.Sprite;
        var lift = sprite.View3D.Lift;
        if (lift < 0 && sprite.View3D.IsTurf && overlay.IsMouseMapShader(quad.Shader))
            lift = 0; // Its whole tile can be clicked, with the sides of the hole
        if (sprite.View3D.IsBoxyRelief && sprite != sprite.View3D.Atom)
            lift += SpriteRelief.BoxHeight / (float)camera.IconSize; // The lights on a valve or pump are on top of it

        for (var i = 0; i < 4; i++)
            batch.World[i] = new Vector3(quad.Corners[i], lift);

        QueueInPieces(quad, isUnderFloor: lift < 0);
        if (lift < 0 && sprite.View3D.IsTurf && tiles.Holes.TryGetValue(sprite.View3D.AtomTile, out var hole) &&
            hole.IsClear == (sprite != sprite.View3D.Atom)) { // Under a catwalk, the plating is an overlay
            holes.DrawPastUnseen(quad, hole, lift);
            holes.DrawShade(hole, lift);
        }
    }

    /// <summary>
    /// Draws someone lying on a bed, turned the way it is
    /// </summary>
    public void DrawLying(SpriteQuad quad) {
        var lying = quad.Sprite.View3D;

        for (var i = 0; i < 4; i++)
            batch.World[i] = new Vector3(lying.ModelToGround(quad.Corners[i] + lying.LyingShift - lying.ModelOrigin), lying.Lift);

        QueueInPieces(quad);
    }

    /// <summary>
    /// Draws a card hung flat against the side of a box, read left to right by someone facing that side
    /// </summary>
    public void DrawMounted(SpriteQuad quad) {
        var mounted = quad.Sprite.View3D;
        var normal = mounted.MountNormal;
        var ground = mounted.Ground;
        if (Vector2.Dot(camera.GroundPosition - ground, normal) <= 0)
            return; // The camera's behind the side it hangs on

        // Fog doesn't cover what glows, as that's drawn after the lighting
        var outward = new Vector2i((int)MathF.Round(normal.X), (int)MathF.Round(normal.Y));
        var front = mounted.AtomTile + (ground + normal * 0.5f - mounted.AtomBase).Floored();
        if (fog.IsHighAgainst(front - outward, front))
            return;

        var along = new Vector2(-normal.Y, normal.X);
        for (var i = 0; i < 4; i++) {
            var offset = quad.Corners[i] - mounted.Anchor2D;
            batch.World[i] = new Vector3(ground + along * offset.X, offset.Y);
        }

        QueueInPieces(quad);
    }

    /// <summary>
    /// Queues the sprite with its corners in <see cref="QuadBatch.World"/>, in pieces about the size of a tile. Textures are
    /// drawn onto a quad without regard to distance, so on a larger one they'd be well out of place.
    /// </summary>
    /// <param name="quad">The sprite</param>
    /// <param name="isUnderFloor">It's seen through a hole in the floor</param>
    private void QueueInPieces(SpriteQuad quad, bool isUnderFloor = false) {
        const int maxPieces = 16; // Each way

        var world = batch.World;
        var uvs = quad.CornerUVs;
        var columns = Math.Clamp((int)MathF.Round((world[1] - world[0]).Length()), 1, maxPieces);
        var rows = Math.Clamp((int)MathF.Round((world[3] - world[0]).Length()), 1, maxPieces);
        if (columns == 1 && rows == 1) {
            if (isUnderFloor)
                holes.Queue(quad.Sprite.View3D, quad.Source, quad.Shader, quad.Color, world, uvs);
            else
                batch.QueueWhole(quad);
            return;
        }

        for (var row = 0; row < rows; row++) {
            for (var column = 0; column < columns; column++) {
                SetCorner(0, column, row);
                SetCorner(1, column + 1, row);
                SetCorner(2, column + 1, row + 1);
                SetCorner(3, column, row + 1);
                if (isUnderFloor)
                    holes.Queue(quad.Sprite.View3D, quad.Source, quad.Shader, quad.Color, _piece, batch.UV);
                else
                    batch.Queue(quad.Source, quad.Shader, quad.Color, _piece, batch.UV);
            }
        }

        return;

        void SetCorner(int corner, int column, int row) {
            var across = (float)column / columns;
            var up = (float)row / rows;

            _piece[corner] = world[0] + (world[1] - world[0]) * across + (world[3] - world[0]) * up;
            batch.UV[corner] = uvs[0] + (uvs[1] - uvs[0]) * across + (uvs[3] - uvs[0]) * up;
        }
    }
}
