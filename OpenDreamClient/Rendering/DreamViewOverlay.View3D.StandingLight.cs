using OpenDreamShared.Dream;
using Robust.Client.Graphics;

namespace OpenDreamClient.Rendering;

// What stands up in the 3D view is lit by the light where it stands. Otherwise it'd have the light of what's behind it on
// the screen: someone at the edge of a lit room, with darkness behind them, would only have their feet lit.
internal sealed partial class DreamViewOverlay {
    /// <summary>
    /// What stands up, with the light on it. In the order it's drawn.
    /// </summary>
    private readonly List<(RendererMetaData Sprite, Color Light)> _standing = new();

    private int _nextStanding;
    private readonly ShaderInstance _silhouetteInstance;

    /// <summary>
    /// Finds the light on what stands up, once the 3D world plane is sorted
    /// </summary>
    private void CollectStandingLight3D() {
        RendererMetaData? lastAtom = null;
        Color? light = null;

        _standing.Clear();
        _nextStanding = 0;
        var unlit = FindUnlit3D();
        foreach (var sprite in _world3DPlane!.Sprites) {
            if (sprite.Atom3D is not { } atom || sprite.BlendMode is not (BlendMode.Default or BlendMode.Overlay))
                continue;

            // Boxes have their tile's lighting sprite on them, so they only need this if there's none. What hangs on a box or
            // is in one has the box's light.
            if (sprite.Kind3D == View3DKind.Block) {
                if (unlit == null || _view3DLitTiles.ContainsKey(sprite.AtomTile))
                    continue;
            } else if (sprite.Kind3D is not (View3DKind.Upright or View3DKind.Model or View3DKind.Fence) ||
                       _view3DBoxTiles.Contains(sprite.AtomTile)) {
                continue;
            }

            if (atom != lastAtom) {
                lastAtom = atom;
                light = _view3DLitTiles.ContainsKey(atom.AtomTile) ? FindLight3D(atom) : unlit;
            }

            if (light != null)
                _standing.Add((sprite, light.Value));
        }
    }

    /// <summary>
    /// The light on a tile without a lighting sprite, if the game lights those through its plane master: a color matrix that
    /// makes the plane opaque where nothing's drawn on it
    /// </summary>
    private Color? FindUnlit3D() {
        if (!Planes.TryGetValue(_view3DLightingPlane, out var lighting) || lighting.Master is not { } master ||
            master.ColorMatrixToApply.c54 < 1)
            return null;

        return Color.Black; // The matrix adds the color to everything on the plane
    }

    /// <summary>
    /// The light where a map atom stands, if there's a lighting sprite there
    /// </summary>
    private Color? FindLight3D(RendererMetaData atom) {
        if (!_view3DLitTiles.TryGetValue(atom.AtomTile, out var lighting))
            return null;

        // It may be moved onto the next tile
        var point = atom.Ground3D - lighting.AtomBase;
        var moved = new Vector2i((int)MathF.Floor(point.X), (int)MathF.Floor(point.Y));
        if (moved != Vector2i.Zero && !_view3DBoxTiles.Contains(atom.AtomTile + moved) &&
            _view3DLitTiles.TryGetValue(atom.AtomTile + moved, out var next)) {
            lighting = next;
            point = atom.Ground3D - lighting.AtomBase;
        }

        if (lighting.ShowsLightmap)
            return LightmapAt(atom.Ground3D);

        if (lighting.MainIcon is not { DMI: { } dmi } icon || dmi.IconSize != new Vector2i(IconSize, IconSize))
            return LightAt(atom.AtomTile);

        var column = Math.Clamp((int)(point.X * IconSize), 0, IconSize - 1);
        var row = Math.Clamp((int)((1 - point.Y) * IconSize), 0, IconSize - 1);
        if (dmi.GetPixel(icon.IconState, icon.Direction, new Vector2i(column, row)) is not { A: > 0 } pixel)
            return null;

        // As the shaders do it. Games that light tiles smoothly give each corner one of the pixels' channels.
        var matrix = lighting.ColorMatrixToApply;
        var color = lighting.ColorToApply;

        return new Color(
            Math.Clamp((pixel.R * matrix.c11 + pixel.G * matrix.c21 + pixel.B * matrix.c31 + pixel.A * matrix.c41 + matrix.c51) * color.R, 0, 1),
            Math.Clamp((pixel.R * matrix.c12 + pixel.G * matrix.c22 + pixel.B * matrix.c32 + pixel.A * matrix.c42 + matrix.c52) * color.G, 0, 1),
            Math.Clamp((pixel.R * matrix.c13 + pixel.G * matrix.c23 + pixel.B * matrix.c33 + pixel.A * matrix.c43 + matrix.c53) * color.B, 0, 1));
    }

    /// <summary>
    /// Draws a sprite's shape onto the lighting plane, filled with the light on it
    /// </summary>
    private void DrawStandingLight3D(DrawingHandleWorld handle, RendererMetaData sprite, Color light, Vector2i renderTargetSize) {
        // As it was just drawn onto the 3D world plane
        if (sprite.MainIcon is not { LastRenderedTexture: { } texture } icon)
            return;

        var position = (sprite.Position - _camWorldAABB.BottomLeft + sprite.RenderPosOffset) * IconSize + icon.TextureRenderOffset;

        DrawSpriteQuad(handle, texture, texture.Size,
            CalculateDrawingMatrix(sprite.TransformToApply, position, texture.Size, renderTargetSize),
            light.WithAlpha(sprite.AlphaToApply * sprite.ColorToApply.A), sprite, renderTargetSize, _silhouetteInstance, project3D: true);
    }
}
