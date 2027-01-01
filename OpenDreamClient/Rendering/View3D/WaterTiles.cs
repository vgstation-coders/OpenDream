using OpenDreamShared.Rendering;
using Robust.Client.Graphics;
using Robust.Shared.Graphics;
using Robust.Shared.Map.Components;
using SixLabors.ImageSharp.PixelFormats;

namespace OpenDreamClient.Rendering.View3D;

/// <summary>
/// Finds the water in view (<see cref="View3DRules.Water"/>): which tiles it's on, how deep it is and what color. The sprites
/// a game draws water with are taken out, as <see cref="WaterDrawer"/> draws a surface of its own.
/// </summary>
internal sealed class WaterTiles(IView3DOverlay overlay, ClientView3DRulesManager rules, View3DSettings settings, View3DTiles tiles,
    TurfMatcher water, TurfMatcher deepWater, IClyde clyde) {
    /// <summary>
    /// How many tiles the field is across, with the player's in the middle: what the camera can see, and some more
    /// </summary>
    public const int FieldSize = 64;

    /// <summary>
    /// How far from land the field tells, in tiles
    /// </summary>
    private const float MaxDistance = 4;

    /// <summary>
    /// What a tile's water looks like
    /// </summary>
    /// <param name="Color">The average color of its sprite. The alpha is how much it hides what's under it.</param>
    /// <param name="IsSurface">It's from a sprite of the surface, rather than from the turf</param>
    private readonly record struct Look(Color Color, bool IsSurface);

    /// <summary>
    /// The tiles of water that are drawn
    /// </summary>
    public readonly HashSet<Vector2i> Tiles = new();

    /// <summary>
    /// The plane its surface is on in 2D
    /// </summary>
    public int Plane { get; private set; }

    /// <summary>
    /// The bottom-left corner of the field, in map coordinates
    /// </summary>
    public Vector2 FieldCorner { get; private set; }

    /// <summary>
    /// The bottom-left tile of the field
    /// </summary>
    public Vector2i FieldTile { get; private set; }

    /// <summary>
    /// A pixel for each tile. In the bottom half red is water, green how far it is to land and blue how deep it is. The top
    /// half has the water's color.
    /// </summary>
    public Texture? Field => _texture;

    /// <summary>The game says what water is, and the player wants to see it</summary>
    public bool IsOn => settings.Water && rules.Current.Water.Count > 0;

    /// <summary>Some of it is in view</summary>
    public bool IsInView => Tiles.Count > 0;

    private readonly Dictionary<Vector2i, Look> _looks = new();

    /// <summary>
    /// The colors seen so far of the surface on turfs that look the same, for the tiles that aren't drawn or whose surface
    /// hasn't loaded yet
    /// </summary>
    private readonly Dictionary<int, Color> _turfColors = new();
    private readonly bool[] _isWater = new bool[FieldSize * FieldSize];
    private readonly bool[] _isDeep = new bool[FieldSize * FieldSize];
    private readonly float[] _distances = new float[FieldSize * FieldSize];
    private readonly Vector4[] _colors = new Vector4[FieldSize * FieldSize];
    private readonly Vector4[] _depths = new Vector4[FieldSize * FieldSize];
    private readonly Rgba32[] _pixels = new Rgba32[FieldSize * FieldSize * 2];
    private OwnedTexture? _texture;

    private Vector2 _tileToMap; // From a tile's indices to its bottom-left corner
    private (int Tiles, Vector2i Corner, View3DRules Rules)? _filledFor;

    /// <summary>
    /// Starts another frame
    /// </summary>
    public void Begin() {
        Tiles.Clear();
        _looks.Clear();
    }

    /// <summary>
    /// Lets go of the texture, when the 3D view is turned off
    /// </summary>
    public void Dispose() {
        _texture?.Dispose();
        _texture = null;
        _filledFor = null;
        _turfColors.Clear();
        Begin();
    }

    /// <summary>
    /// Finds the water in an atom's sprites, and takes its surface out of them
    /// </summary>
    /// <param name="firstSprite">The atom's first sprite in the sprite list, which its sprites are at the end of</param>
    /// <param name="atomBase">The bottom-left corner of the atom's tile, in map coordinates</param>
    /// <param name="tile">Its tile</param>
    /// <param name="isTurf">It's a turf. Those come first.</param>
    /// <returns>Whether there's anything left of the atom</returns>
    public bool Take(int firstSprite, Vector2 atomBase, Vector2i tile, bool isTurf) {
        if (!IsOn)
            return true;

        var sprites = overlay.Sprites;
        var last = sprites.Count - 1;
        if (isTurf && water.Contains(tile)) {
            if (Tiles.Count == 0)
                Plane = sprites[last].Plane;

            Tiles.Add(tile);
            _tileToMap = atomBase - tile;
            _looks[tile] = new Look(FindColor(sprites[last]) ?? Color.White, false);
        }

        var hadSurface = false;
        for (var i = last; i >= firstSprite; i--) {
            var sprite = sprites[i];
            if ((isTurf && i == last) || !rules.Current.WaterSurfaces.Match(sprite))
                continue;

            if (_looks.TryGetValue(tile, out var look) && !look.IsSurface && FindColor(sprite) is { } color) {
                _looks[tile] = new Look(color, true);
                Plane = Math.Max(Plane, sprite.Plane);
            }

            if (i == last) { // All of the atom
                sprites.RemoveRange(firstSprite, sprites.Count - firstSprite);
                return false;
            }

            sprites.RemoveAt(i);
            hadSurface = true;
        }

        return !hadSurface || sprites.Count > firstSprite;
    }

    /// <summary>
    /// Whether a sprite is part of a surface that's drawn as the game has it, so it has to lie flat: the player turned this off
    /// </summary>
    public bool IsPlainSurface(RendererMetaData sprite) {
        return !IsOn && rules.Current.WaterSurfaces.Match(sprite);
    }

    /// <summary>
    /// Fills in the field, once all the water in view is known
    /// </summary>
    public void Fill() {
        if (!IsInView)
            return;

        FieldTile = tiles.EyeTile - new Vector2i(FieldSize / 2, FieldSize / 2);
        FieldCorner = FieldTile + _tileToMap;

        var key = (HashTiles(), FieldTile, rules.Current);
        if (_filledFor == key && _texture != null)
            return;

        if (_filledFor?.Rules != rules.Current)
            _turfColors.Clear();

        _filledFor = key;
        for (var y = 0; y < FieldSize; y++) {
            for (var x = 0; x < FieldSize; x++) {
                var tile = FieldTile + new Vector2i(x, y);
                var index = y * FieldSize + x;

                _isDeep[index] = deepWater.Contains(tile);
                _isWater[index] = _isDeep[index] || water.Contains(tile);
            }
        }

        WaterField.FindDistances(_isWater, _distances, FieldSize, MaxDistance);
        FillPixels();

        _texture ??= clyde.CreateBlankTexture<Rgba32>(new Vector2i(FieldSize, FieldSize * 2), "3D View Water",
            TextureLoadParameters.Default with { Srgb = false });
        _texture.SetSubImage(Vector2i.Zero, new Vector2i(FieldSize, FieldSize * 2), _pixels);
    }

    /// <summary>
    /// How far below the ground the bottom of the water is where something stands, in tiles
    /// </summary>
    /// <param name="ground">Where it stands, in map coordinates</param>
    public float WadeDepthAt(Vector2 ground) {
        if (!IsInView)
            return 0;

        var depth = WaterField.Interpolate(ground - _tileToMap, tile => !water.Contains(tile) ? 0
            : WaterDrawer.Level + (deepWater.Contains(tile) ? rules.Current.DeepWaterDepth : rules.Current.WaterDepth));

        // Whole pixels, or what wades would shimmer
        return MathF.Round(depth * overlay.IconSize) / overlay.IconSize;
    }

    /// <summary>
    /// Whether a tile has water, drawn this frame or not
    /// </summary>
    public bool IsWater(Vector2i tile) => water.Contains(tile);

    /// <summary>
    /// The bottom-left corner of a tile, in map coordinates
    /// </summary>
    public Vector2 CornerOf(Vector2i tile) => tile + _tileToMap;

    private int HashTiles() {
        var hash = Tiles.Count;
        foreach (var (tile, look) in _looks)
            hash ^= HashCode.Combine(tile, look, deepWater.Contains(tile)); // In any order

        return hash;
    }

    private void FillPixels() {
        foreach (var (tile, look) in _looks) {
            if (look.IsSurface && water.FindId(tile) is { } turf)
                _turfColors[turf] = look.Color;
        }

        var usual = UsualColor();
        for (var y = 0; y < FieldSize; y++) {
            for (var x = 0; x < FieldSize; x++) {
                var index = y * FieldSize + x;
                var color = _isWater[index] ? ColorOf(FieldTile + new Vector2i(x, y)) ?? usual : usual;

                _colors[index] = new Vector4(color.R, color.G, color.B, color.A);
                _depths[index] = new Vector4(_isDeep[index] ? 1 : 0);
            }
        }

        WaterField.Smooth(_isWater, _colors, FieldSize);
        WaterField.Smooth(_isWater, _depths, FieldSize);
        for (var y = 0; y < FieldSize; y++) {
            for (var x = 0; x < FieldSize; x++) {
                var index = y * FieldSize + x;

                // Textures are measured from the top
                _pixels[(FieldSize * 2 - 1 - y) * FieldSize + x] = new Rgba32(_isWater[index] ? 1f : 0f, _distances[index] / MaxDistance,
                    _depths[index].X, 1f);
                _pixels[(FieldSize - 1 - y) * FieldSize + x] = new Rgba32(_colors[index]);
            }
        }
    }

    private Color UsualColor() {
        var first = Color.White;
        foreach (var look in _looks.Values) {
            first = look.Color;
            if (look.IsSurface)
                break;
        }

        return first;
    }

    private Color? ColorOf(Vector2i tile) {
        var isDrawn = _looks.TryGetValue(tile, out var look);
        if (isDrawn && look.IsSurface)
            return look.Color;
        if (water.FindId(tile) is { } turf && _turfColors.TryGetValue(turf, out var color))
            return color;

        return isDrawn ? look.Color : null;
    }

    private static Color? FindColor(RendererMetaData sprite) {
        if (sprite.MainIcon is not { DMI: { } dmi } icon || dmi.GetAverageColor(icon.IconState, icon.Direction) is not { } color)
            return null;

        return color * sprite.ColorToApply.WithAlpha(sprite.ColorToApply.A * sprite.AlphaToApply);
    }
}
