using System.Runtime.InteropServices;
using OpenDreamClient.Resources.ResourceTypes;
using OpenDreamShared;
using OpenDreamShared.Dream;
using OpenDreamShared.Rendering;
using Robust.Client.Graphics;
using Robust.Shared.Graphics;
using SixLabors.ImageSharp.PixelFormats;

namespace OpenDreamClient.Rendering;

/// <summary>
/// Not BYOND behaviour: sprites with OPENDREAM_GLOW in their appearance_flags light up what's around them in their own colors.
/// It's for what's bright, thin and short-lived, like laser beams, which would need far too many of opendream_light()'s lights.
/// </summary>
/// <remarks>
/// The color and the strength come from the sprite's pixels, with its color and alpha, so a beam that fades out takes its glow
/// with it. Nothing gets through walls. It has two parts:
/// <list type="bullet">
/// <item>Light on the ground close by. It's added to the lightmap, so what's in the dark is lit by it.</item>
/// <item>A wider and fainter halo over the lighting, a sprite on each tile in sight. It shows where it's already bright, and
/// fades out over tiles that are too dark to be seen, without showing what's there.</item>
/// </list>
/// Only what the player can see glows, so a beam round a corner doesn't give itself away. Maps other than the default one, like
/// a camera's, have no halo. The server knows nothing of it, so it doesn't count for opendream_lumcount(), nor for which
/// tiles are bright enough to be seen.
/// </remarks>
internal sealed partial class DreamViewOverlay {
    /// <summary>
    /// How far a glow reaches from a point of what glows, in tiles. As in glow.swsl.
    /// </summary>
    private const float GlowReach = 3f;

    /// <summary>
    /// How strong the glow of a sprite is with as many pixels as a tile has
    /// </summary>
    private const float GlowOfFullTile = 2f;

    /// <summary>
    /// How much of that a sprite with fewer pixels has. With 1, a thin beam would hardly glow beside a thick one.
    /// </summary>
    private const float GlowPower = 0.35f;

    /// <summary>
    /// How strong the light on the ground is, and how fast it fades. BYOND shows a tile around a beam in the dark (its luminosity
    /// is 2), so there's next to nothing left of this past that.
    /// </summary>
    private static readonly Vector4 GroundGlow = new(0.8f, 2.5f, 0f, 1f);

    /// <summary>
    /// The same for the halo: the bright part right around what glows, then the faint one
    /// </summary>
    private static readonly Vector4 HaloGlow = new(1.5f, 7f, 0.28f, 0.45f);

    private float _glowSetting;
    private ShaderInstance _groundGlowInstance = default!;
    private ShaderInstance _haloGlowInstance = default!;
    private ShaderInstance _haloInstance = default!;

    private List<Glow> _glows = new(), _lastGlows = new();
    private readonly Dictionary<(DMIResource, string?, AtomDirection), Emission> _emissions = new();
    private readonly List<DrawVertexUV2DColor> _glowVertices = new();
    private IRenderTexture? _groundGlowRenderTarget;
    private IRenderTexture? _haloGlowRenderTarget;
    private IRenderTexture? _haloRenderTarget;
    private AtlasTexture[] _haloTextures = [];

    /// <summary>
    /// Whether any glow gets near each tile of the lightmap
    /// </summary>
    private bool[] _tilesGlowing = [];

    /// <summary>
    /// Which tiles of <see cref="_lightWalls"/> stop light, a pixel each
    /// </summary>
    private OwnedTexture? _glowWallsTexture;
    private Rgba32[] _glowWallPixels = [];
    private uint _glowWallsVersion;

    /// <summary>
    /// Where the halo is drawn: right behind what glows
    /// </summary>
    private int _haloPlane;
    private float _haloLayer;
    private DreamIcon? _haloIcon;

    /// <param name="Middle">In tiles from the bottom-left corner of <see cref="_lightWalls"/></param>
    /// <param name="Axis">From there to the end of the sprite, the way it's long</param>
    /// <param name="Color">Its color times its strength</param>
    /// <param name="NearWalls">There are walls it might not get past</param>
    private readonly record struct Glow(Vector2 Middle, Vector2 Axis, Vector3 Color, bool NearWalls);

    /// <summary>
    /// The light an icon gives off
    /// </summary>
    /// <param name="Color">The average color of its pixels</param>
    /// <param name="Amount">How many pixels there are, as a part of a tile</param>
    /// <param name="Middle">The middle of them from that of the icon, in tiles</param>
    /// <param name="Axis">From there to about the end of them, the way they're long</param>
    private readonly record struct Emission(Vector3 Color, float Amount, Vector2 Middle, Vector2 Axis);

    private bool AnyGlows => _glows.Count > 0;

    /// <summary>
    /// There may be something that glows, so there has to be a lightmap
    /// </summary>
    private bool WantsGlow => _glowSetting > 0 && _spriteSystem.GlowingEntities.Count > 0;

    private void InitGlow() {
        _groundGlowInstance = _protoManager.Index<ShaderPrototype>(OdShaderId.Glow).InstanceUnique();
        _haloGlowInstance = _protoManager.Index<ShaderPrototype>(OdShaderId.Glow).InstanceUnique();
        _haloInstance = _protoManager.Index<ShaderPrototype>(OdShaderId.Lightmap).InstanceUnique();
        _cvars.OnValueChanged(OpenDreamCVars.Glow, value => _glowSetting = Math.Clamp(value, 0f, 2f), true);
    }

    /// <summary>
    /// Finds everything that glows around the view, and draws the light of it
    /// </summary>
    /// <returns>Whether it's any different from last frame</returns>
    private bool UpdateGlow(DrawingHandleWorld handle, sbyte seeVis) {
        (_glows, _lastGlows) = (_lastGlows, _glows);
        _glows.Clear();

        if (WantsGlow)
            FindGlows(seeVis);

        var wallsChanged = AnyGlows && RefreshGlowTextures();
        if (!wallsChanged && CollectionsMarshal.AsSpan(_glows).SequenceEqual(CollectionsMarshal.AsSpan(_lastGlows)))
            return false;

        if (!AnyGlows) // The last of it is gone
            return true;

        _glowVertices.Clear();
        foreach (var glow in _glows)
            AddGlowQuad(glow);

        FindTilesGlowing();
        DrawGlows(handle, _groundGlowRenderTarget!, _groundGlowInstance, GroundGlow);
        if (_secondaryMap == null)
            DrawGlows(handle, _haloGlowRenderTarget!, _haloGlowInstance, HaloGlow);
        return true;
    }

    /// <summary>
    /// Adds up the light of everything that glows on a picture of the ground
    /// </summary>
    private void DrawGlows(DrawingHandleWorld handle, IRenderTexture target, ShaderInstance shader, Vector4 falloff) {
        shader.SetParameter("wallsSize", new Vector2(_lightWalls.Width, _lightWalls.Height));
        shader.SetParameter("falloff", falloff);
        handle.RenderInRenderTarget(target, () => {
            handle.UseShader(shader);
            handle.SetTransform(Matrix3x2.CreateTranslation(-LightMargin, -LightMargin) * Matrix3x2.CreateScale(IconSize) *
                                CreateRenderTargetFlipMatrix(target.Size, Vector2.Zero));
            handle.DrawPrimitives(DrawPrimitiveTopology.TriangleList, _glowWallsTexture!, CollectionsMarshal.AsSpan(_glowVertices));
            handle.UseShader(null);
        }, Color.Black);
    }

    private void FindGlows(sbyte seeVis) {
        var nearest = new Vector2(LightMargin - GlowReach - 1);
        var furthest = _lightmapTiles + new Vector2(LightMargin + GlowReach + 1);
        (_haloPlane, _haloLayer) = (int.MaxValue, float.MaxValue);
        if (_lastView is { } view)
            UpdateSightLines(view);

        foreach (var uid in _spriteSystem.GlowingEntities) {
            if (!_spriteQuery.TryGetComponent(uid, out var sprite) || !_xformQuery.TryGetComponent(uid, out var transform))
                continue;
            if (transform.ParentUid != _lightmapGrid || sprite.Icon is not { Appearance: { } appearance, DMI: { } dmi } icon)
                continue;
            if (appearance.Invisibility > seeVis || appearance.Alpha == 0) // An infrared beam only glows for who can see it
                continue;

            var emission = EmissionOf(dmi, icon.IconState, icon.Direction);
            if (emission.Amount <= 0)
                continue;

            // Icons are drawn from the bottom-left corner of their tile, and transformed around their middle
            var matrix = CreateTransformMatrix(appearance.Transform);
            var worldPosition = _transformSystem.GetWorldPosition(transform);
            var middle = worldPosition - _lightmapOrigin + new Vector2(LightMargin) +
                         (appearance.TotalPixelOffset + (Vector2)dmi.IconSize / 2 + matrix.Translation) / IconSize +
                         Vector2.TransformNormal(emission.Middle, matrix);
            if (middle.X < nearest.X || middle.Y < nearest.Y || middle.X > furthest.X || middle.Y > furthest.Y)
                continue;

            var axis = Vector2.TransformNormal(emission.Axis, matrix);
            if (!SeesGlowing(uid, worldPosition, middle, axis))
                continue;

            var color = emission.Color;
            if (!appearance.ColorMatrix.Equals(ColorMatrix.Identity))
                color = ApplyMatrix(appearance.ColorMatrix, color);
            color *= new Vector3(appearance.Color.R, appearance.Color.G, appearance.Color.B);

            var amount = emission.Amount * Math.Abs(matrix.GetDeterminant());
            color *= MathF.Pow(amount, GlowPower) * GlowOfFullTile * _glowSetting * (appearance.Alpha / 255f);

            _glows.Add(new(middle, axis, color, IsNearWalls(middle, axis)));
            var plane = ResolvePlane(appearance.Plane);
            if (plane < _haloPlane)
                (_haloPlane, _haloLayer) = (plane, appearance.Layer);
            else if (plane == _haloPlane)
                _haloLayer = Math.Min(_haloLayer, appearance.Layer);
        }
    }

    /// <summary>
    /// Whether the player sees any of a sprite that glows
    /// </summary>
    /// <param name="uid">What it's of</param>
    /// <param name="worldPosition">Where that is</param>
    /// <param name="middle">See <see cref="Glow"/></param>
    /// <param name="axis">See <see cref="Glow"/></param>
    private bool SeesGlowing(EntityUid uid, Vector2 worldPosition, Vector2 middle, Vector2 axis) {
        if (_secondaryMap != null)
            return _visTurfTiles.Contains(LightGrid.TileOf(worldPosition));
        if (_lastView is not { } view)
            return false;

        // With shadows per pixel, some of it may show while the rest doesn't
        var position = middle + _lightmapOrigin - new Vector2(LightMargin + 0.5f);
        return SeesMovableAt(view, uid, position) ||
               (_shadowMaskActive && (SeesMovableAt(view, uid, position - axis) || SeesMovableAt(view, uid, position + axis)));
    }

    private static Vector3 ApplyMatrix(in ColorMatrix matrix, Vector3 color) {
        return Vector3.Clamp(new Vector3(
            color.X * matrix.c11 + color.Y * matrix.c21 + color.Z * matrix.c31 + matrix.c41 + matrix.c51,
            color.X * matrix.c12 + color.Y * matrix.c22 + color.Z * matrix.c32 + matrix.c42 + matrix.c52,
            color.X * matrix.c13 + color.Y * matrix.c23 + color.Z * matrix.c33 + matrix.c43 + matrix.c53), Vector3.Zero, Vector3.One);
    }

    private bool IsNearWalls(Vector2 middle, Vector2 axis) {
        var reach = new Vector2(GlowReach) + Vector2.Abs(axis);
        var low = LightGrid.TileOf(middle - reach);
        var high = LightGrid.TileOf(middle + reach);
        for (var y = low.Y; y <= high.Y; y++) {
            for (var x = low.X; x <= high.X; x++) {
                if (_lightWalls.Contains(new(x, y)) && _lightWalls.IsOpaque(new(x, y)))
                    return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The light an icon gives off, from its first frame
    /// </summary>
    private Emission EmissionOf(DMIResource dmi, string? iconState, AtomDirection direction) {
        var key = (dmi, iconState, direction);
        if (_emissions.TryGetValue(key, out var emission))
            return emission;

        var size = dmi.IconSize;
        var light = Vector3.Zero;
        var amount = 0f;
        var sum = Vector2.Zero;
        float sumXX = 0, sumYY = 0, sumXY = 0;
        for (var y = 0; y < size.Y; y++) {
            for (var x = 0; x < size.X; x++) {
                if (dmi.GetPixel(iconState, direction, new(x, y)) is not { A: > 0 } pixel)
                    continue;

                var at = new Vector2(x + 0.5f - size.X / 2f, size.Y / 2f - y - 0.5f) / IconSize; // Icons are measured from the top
                light += new Vector3(pixel.R, pixel.G, pixel.B) * pixel.A;
                amount += pixel.A;
                sum += at * pixel.A;
                sumXX += at.X * at.X * pixel.A;
                sumYY += at.Y * at.Y * pixel.A;
                sumXY += at.X * at.Y * pixel.A;
            }
        }

        if (amount > 0) {
            var middle = sum / amount;
            var (xx, yy, xy) = (sumXX / amount - middle.X * middle.X, sumYY / amount - middle.Y * middle.Y, sumXY / amount - middle.X * middle.Y);

            // The way the pixels are spread the most. A line's ends are sqrt(3) times as far from its middle as its pixels are.
            var angle = 0.5f * MathF.Atan2(2 * xy, xx - yy);
            var spread = (xx + yy) / 2 + MathF.Sqrt((xx - yy) * (xx - yy) / 4 + xy * xy);
            var axis = new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * MathF.Sqrt(Math.Max(0, spread) * 3);

            emission = new(light / amount, amount / (IconSize * IconSize), middle, axis);
        }

        _emissions.Add(key, emission);
        return emission;
    }

    private void AddGlowQuad(in Glow glow) {
        var (middle, axis, light, nearWalls) = glow;
        var reach = new Vector2(GlowReach) + Vector2.Abs(axis);
        var color = new Color(light.X, light.Y, light.Z, nearWalls ? 1 : 0);

        AddCorner(-1, -1);
        AddCorner(1, -1);
        AddCorner(1, 1);
        AddCorner(-1, -1);
        AddCorner(1, 1);
        AddCorner(-1, 1);
        return;

        void AddCorner(int x, int y) {
            _glowVertices.Add(new(middle + new Vector2(x, y) * reach, axis, color) { UV2 = middle });
        }
    }

    private void FindTilesGlowing() {
        Array.Clear(_tilesGlowing);
        foreach (var glow in _glows) {
            var middle = glow.Middle - new Vector2(LightMargin);
            var reach = new Vector2(GlowReach) + Vector2.Abs(glow.Axis);
            var low = Vector2i.ComponentMax(LightGrid.TileOf(middle - reach), Vector2i.Zero);
            var high = Vector2i.ComponentMin(LightGrid.TileOf(middle + reach), _lightmapTiles - Vector2i.One);
            for (var y = low.Y; y <= high.Y; y++) {
                for (var x = low.X; x <= high.X; x++)
                    _tilesGlowing[y * _lightmapTiles.X + x] = true;
            }
        }
    }

    /// <returns>Whether the glow has to be drawn again</returns>
    private bool RefreshGlowTextures() {
        var pixels = _lightmapTiles * IconSize;
        var changed = false;
        if (_groundGlowRenderTarget?.Size != pixels) {
            changed = true;
            _groundGlowRenderTarget?.Dispose();
            _haloGlowRenderTarget?.Dispose();
            _haloRenderTarget?.Dispose();
            var smooth = new TextureSampleParameters { Filter = true };
            _groundGlowRenderTarget = _clyde.CreateRenderTarget(pixels, new(RenderTargetColorFormat.Rgba16F), smooth, "Ground Glow");
            _haloGlowRenderTarget = _clyde.CreateRenderTarget(pixels, new(RenderTargetColorFormat.Rgba16F), smooth, "Halo Glow");
            _haloRenderTarget = _clyde.CreateRenderTarget(pixels, new(RenderTargetColorFormat.Rgba8Srgb), smooth, "Halo");
            _tilesGlowing = new bool[_lightmapTiles.X * _lightmapTiles.Y];
            _haloTextures = SplitIntoTiles(_haloRenderTarget.Texture);
        }

        var size = new Vector2i(_lightWalls.Width, _lightWalls.Height);
        if (_glowWallsTexture?.Size != size) {
            _glowWallsTexture?.Dispose();
            _glowWallsTexture = _clyde.CreateBlankTexture<Rgba32>(size, "Glow Walls", TextureLoadParameters.Default with { Srgb = false });
            _glowWallPixels = new Rgba32[size.X * size.Y];
        } else if (_glowWallsVersion == _lightWallsVersion) {
            return changed;
        }

        _glowWallsVersion = _lightWallsVersion;
        for (var y = 0; y < size.Y; y++) {
            for (var x = 0; x < size.X; x++) // Textures are measured from the top
                _glowWallPixels[(size.Y - 1 - y) * size.X + x] = _lightWalls.IsOpaque(new(x, y)) ? new(255, 255, 255, 255) : new(0, 0, 0, 255);
        }

        _glowWallsTexture.SetSubImage(Vector2i.Zero, size, _glowWallPixels);
        return true;
    }

    /// <summary>
    /// Draws the halo, with walls taking the glow from the floor beside them as they do on the lightmap
    /// </summary>
    private void DrawHalo(DrawingHandleWorld handle) {
        DrawLightmapTo(handle, _haloRenderTarget!, _haloInstance, _haloGlowRenderTarget, isHalo: true);
    }

    /// <summary>
    /// Adds the halo over a tile in sight, if there is any on it
    /// </summary>
    /// <param name="tile">The tile</param>
    /// <param name="worldPosition">Its bottom-left corner</param>
    /// <param name="shadowMasked">It's hidden where the player has no line of sight to</param>
    private void AddHalo(Vector2i tile, Vector2 worldPosition, bool shadowMasked) {
        var position = tile - _lightmapOrigin;
        if (position.X < 0 || position.Y < 0 || position.X >= _lightmapTiles.X || position.Y >= _lightmapTiles.Y)
            return;

        var index = position.Y * _lightmapTiles.X + position.X;
        if (!_tilesGlowing[index])
            return;

        _haloIcon ??= new(_renderTargetPool, _interfaceManager, _gameTiming, _clyde, _appearanceSystem);
        var firstSprite = Sprites.Count;
        var halo = RentRendererMetaData();
        halo.MainIcon = _haloIcon;
        halo.Position = worldPosition;
        halo.TextureOverride = _haloTextures[index];
        halo.Plane = _haloPlane;
        halo.Layer = _haloLayer - 0.01f;
        Sprites.Add(halo);

        if (shadowMasked)
            MarkShadowMasked(firstSprite);
        if (View3D.IsActive)
            View3D.Classify(firstSprite, worldPosition, tile, isTurf: false, opaque: false);
    }

    /// <summary>
    /// The light of what glows on a point of the ground, as glow.swsl and lightmap.swsl have it. It has faded before it could
    /// get past a wall.
    /// </summary>
    /// <param name="point">In tiles from the bottom-left corner of <see cref="_lightWalls"/></param>
    private Vector3 GlowAt(Vector2 point) {
        var light = Vector3.Zero;
        foreach (var glow in _glows) {
            var squared = (glow.Middle - point).LengthSquared();
            if (squared < GlowReach * GlowReach)
                light += glow.Color * (GroundGlow.X * MathF.Exp(-squared * GroundGlow.Y));
        }

        var brightest = Math.Max(light.X, Math.Max(light.Y, light.Z));
        return brightest <= 0.0001f ? Vector3.Zero : light * ((1 - MathF.Exp(-brightest)) / brightest);
    }
}
