using OpenDreamShared.Dream;
using Robust.Client.Graphics;
using Robust.Shared.Timing;

namespace OpenDreamClient.Rendering.View3D;

/// <summary>
/// Draws the fog (<see cref="Fog"/>)
/// </summary>
internal sealed class FogDrawer(IView3DOverlay overlay, QuadBatch batch, ClientView3DRulesManager rules, View3DTiles tiles, Fog fog, IClyde clyde,
    IGameTiming timing) {
    /// <summary>
    /// How bright fog is at each distance into it, from next to what the player sees. As it shows on the screen.
    /// </summary>
    private static readonly float[] Brightness = [0.109f, 0.087f, 0.07f, 0.059f];

    private static readonly Color Tint = new(0.94f, 0.96f, 1.12f);

    /// <summary>
    /// The color fog has where it meets what's seen
    /// </summary>
    public static readonly Color EdgeColor = new(Tint.R * Brightness[0], Tint.G * Brightness[0], Tint.B * Brightness[0]);

    /// <summary>
    /// The color dark floor (<see cref="Fog.DarkPatches"/>) is filled in with, as it shows on the screen
    /// </summary>
    private static readonly Color DarkFillColor = new(0.011f, 0.011f, 0.0115f);

    /// <summary>
    /// How many tiles the fog's pattern repeats over, and how fast it drifts, in repeats a second
    /// </summary>
    private const float MistSize = 7f, MistDrift = 0.006f;

    /// <summary>
    /// How dark the edge of the floor the player sees gets next to fog
    /// </summary>
    private const float EdgeAlpha = 0.21f;

    /// <summary>
    /// How much the lighting is brightened all over the view, as night vision does
    /// </summary>
    private Color _vision;

    /// <summary>The fog's pattern. It repeats, so its texture coordinates can go past it.</summary>
    public Texture Mist => field ??= GeneratedTextures.CreateMist(clyde);

    /// <summary>
    /// The point of the fog's pattern over a point of the map
    /// </summary>
    public Vector2 MistUVAt(Vector2 position) {
        var drift = (float)(timing.RealTime.TotalSeconds * MistDrift % 1);

        return position / MistSize + new Vector2(drift, drift * 0.6f);
    }

    /// <summary>
    /// Finds the light added by screen objects covering the whole view on the lighting plane. The fog isn't any easier to see
    /// through with night vision, so it has to look the same.
    /// </summary>
    public void FindVision() {
        float r = 0, g = 0, b = 0;
        if (tiles.LightingPlane != int.MaxValue && overlay.Planes.TryGetValue(tiles.LightingPlane, out var lightPlane)) {
            foreach (var sprite in lightPlane.Sprites) {
                if (!sprite.IsScreen || sprite.BlendMode != BlendMode.Add || !AtomShapes.CoversView(sprite, overlay.View, overlay.IconSize))
                    continue;

                var strength = sprite.AlphaToApply * sprite.ColorToApply.A;
                r += sprite.ColorToApply.R * strength;
                g += sprite.ColorToApply.G * strength;
                b += sprite.ColorToApply.B * strength;
            }
        }

        _vision = new Color(r, g, b);
    }

    /// <summary>
    /// Draws what lies on the ground under everything else: dark floor, the ground under fog that slopes down, and fog on the
    /// ground
    /// </summary>
    public void DrawUnder(PlanePass pass) {
        foreach (var patch in fog.DarkPatches) {
            SetGround(patch.Right, patch.Ahead, patch.Length);
            QueuePlain(pass == PlanePass.Light ? LightColor(TileLighting.LeastLight) : Unlit(DarkFillColor, LightOn(TileLighting.LeastLight)));
        }

        // Where fog slopes down away from the camera, the ground under it shows beyond it
        foreach (var patch in fog.Patches) {
            if (patch.Length == 1 && !fog.Cover.IsLevel(patch.Right, patch.Ahead, darkest: false))
                Draw(patch, 0, pass);
        }

        // Lit like the floor around it, or there'd be a dark patch on the smoke in front of it
        foreach (var (patch, light) in fog.Low) {
            SetGround(patch.Right, patch.Ahead, patch.Length);
            if (pass == PlanePass.Light) {
                QueuePlain(LightColor(light));
                continue;
            }

            batch.Colors[0] = ColorAt(patch.Right, patch.Ahead, light);
            batch.Colors[1] = ColorAt(patch.Right + 1, patch.Ahead, light);
            batch.Colors[2] = ColorAt(patch.Right + 1, patch.Ahead + 1, light);
            batch.Colors[3] = ColorAt(patch.Right, patch.Ahead + 1, light);
            batch.Queue(Mist, null, batch.Colors, batch.World, batch.UV);
        }
    }

    /// <summary>
    /// Darkens the floor the player sees where fog comes down next to it
    /// </summary>
    public void DrawEdges() {
        var white = SourceTexture.Find(Texture.White, out var uv);

        foreach (var (right, ahead) in fog.Edges) {
            SetGround(right, ahead, 1);
            Array.Fill(batch.UV, uv.Center);
            batch.Colors[0] = EdgeAt(right, ahead);
            batch.Colors[1] = EdgeAt(right + 1, ahead);
            batch.Colors[2] = EdgeAt(right + 1, ahead + 1);
            batch.Colors[3] = EdgeAt(right, ahead + 1);
            QueueCreased(white, null, batch.Colors[0].A, batch.Colors[1].A, batch.Colors[2].A, batch.Colors[3].A);
        }

        return;

        Color EdgeAt(int right, int ahead) => Color.Black.WithAlpha(fog.Cover.IsEdge(right, ahead) ? EdgeAlpha : 0);
    }

    /// <summary>
    /// Draws a patch of fog as high as a wall, where it doesn't come down to something seen
    /// </summary>
    public void Draw(Fog.Patch patch, PlanePass pass) {
        Draw(patch, rules.Current.WallHeight, pass);
    }

    private void Draw(Fog.Patch patch, float height, PlanePass pass) {
        SetGround(patch.Right, patch.Ahead, patch.Length);
        SetFogCorner(0, patch.Right, patch.Ahead);
        SetFogCorner(1, patch.Right + patch.Length, patch.Ahead);
        SetFogCorner(2, patch.Right + patch.Length, patch.Ahead + 1);
        SetFogCorner(3, patch.Right, patch.Ahead + 1);

        // All of them split the same way, or a part of it would only be in one of them
        Texture texture;
        ShaderInstance? shader = null;
        if (pass == PlanePass.World) {
            texture = Mist;
        } else {
            texture = SourceTexture.Find(Texture.White, out var uv);
            Array.Fill(batch.UV, uv.Center);
            Array.Fill(batch.Colors, pass == PlanePass.Light ? LightColor(Fog.Light) : Color.Black);
            if (pass == PlanePass.MouseMap)
                shader = overlay.BlockColorInstance;
        }

        QueueCreased(texture, shader, batch.World[0].Z, batch.World[1].Z, batch.World[2].Z, batch.World[3].Z);
        return;

        void SetFogCorner(int corner, int right, int ahead) {
            if (fog.Cover.IsHigh(right, ahead))
                batch.World[corner].Z = height;
            if (pass == PlanePass.World)
                batch.Colors[corner] = ColorAt(right, ahead, Fog.Light);
        }
    }

    /// <summary>
    /// The light to put on what hides the ground. None if light isn't multiplied, as it shows without any then.
    /// </summary>
    public Color LightOn(Color light) {
        return tiles.ShowsUnlit ? Color.Black : light;
    }

    /// <summary>
    /// The color to draw something in for it to look like this once it's lit
    /// </summary>
    public Color Unlit(Color shown, Color light) {
        if (tiles.LightingBlend == BlendMode.Subtract) // LightOn() leaves nothing to subtract
            return shown;
        if (tiles.LightingBlend == BlendMode.Add) {
            return new Color(
                Math.Max(0, shown.R - light.R - _vision.R),
                Math.Max(0, shown.G - light.G - _vision.G),
                Math.Max(0, shown.B - light.B - _vision.B));
        }

        return new Color(
            Divide(shown.R, light.R + _vision.R),
            Divide(shown.G, light.G + _vision.G),
            Divide(shown.B, light.B + _vision.B));

        static float Divide(float value, float by) => Math.Min(1, value / Math.Clamp(by, TileLighting.LeastLight.R, 1));
    }

    /// <summary>
    /// The color to draw something onto the lighting plane in
    /// </summary>
    private Color LightColor(Color light) {
        return overlay.IsDrawingCoverage ? Color.White : LightOn(light); // It covers the plane completely
    }

    /// <summary>
    /// The color to draw fog in at a corner of the tiles, in some light
    /// </summary>
    private Color ColorAt(int right, int ahead, Color light) {
        var brightness = fog.Cover.EndsAt(right, ahead) ? 0 : Brightness[Math.Min(fog.Cover.DepthAt(right, ahead), Brightness.Length - 1)];

        return Unlit(new Color(Tint.R * brightness, Tint.G * brightness, Tint.B * brightness), LightOn(light));
    }

    /// <summary>
    /// Sets the quad's corners to those of a tile on the ground, or several across the view: near left, near right, far
    /// right and far left. Its texture coordinates are the fog's pattern.
    /// </summary>
    private void SetGround(int right, int ahead, int length) {
        SetCorner(0, right, ahead);
        SetCorner(1, right + length, ahead);
        SetCorner(2, right + length, ahead + 1);
        SetCorner(3, right, ahead + 1);
        return;

        void SetCorner(int corner, int cornerRight, int cornerAhead) {
            var position = fog.Cover.CornerAt(cornerRight, cornerAhead);

            batch.SetCorner(corner, new Vector3(position, 0), MistUVAt(position));
        }
    }

    private void QueuePlain(Color color) {
        var white = SourceTexture.Find(Texture.White, out var uv);

        Array.Fill(batch.UV, uv.Center);
        batch.Queue(white, null, color);
    }

    /// <summary>
    /// Queues a quad whose corners differ in some value, such as height, split so the corner that differs from the
    /// others has a triangle to itself
    /// </summary>
    private void QueueCreased(Texture source, ShaderInstance? shader, float value0, float value1, float value2, float value3) {
        // The batch splits from corner 0 to 2
        if (MathF.Abs(value0 - value2) > MathF.Abs(value1 - value3)) {
            RotateCorners(batch.World);
            RotateCorners(batch.UV);
            RotateCorners(batch.Colors);
        }

        batch.Queue(source, shader, batch.Colors, batch.World, batch.UV);
        return;

        static void RotateCorners<T>(T[] corners) =>
            (corners[0], corners[1], corners[2], corners[3]) = (corners[1], corners[2], corners[3], corners[0]);
    }
}
