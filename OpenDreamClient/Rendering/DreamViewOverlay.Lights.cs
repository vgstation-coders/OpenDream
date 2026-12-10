using System.Runtime.InteropServices;
using OpenDreamClient.Resources.ResourceTypes;
using OpenDreamShared;
using OpenDreamShared.Dream;
using OpenDreamShared.Rendering;
using Robust.Client.Graphics;
using Robust.Shared.Graphics;
using Robust.Shared.Map.Components;
using SixLabors.ImageSharp.PixelFormats;

namespace OpenDreamClient.Rendering;

/// <summary>
/// opendream.lights, which isn't BYOND behaviour: the client draws the lights DM code makes with opendream_light(), instead
/// of the game drawing light with a sprite on each tile.
/// </summary>
/// <remarks>
/// All the light on the tiles around the view is drawn into one picture of the ground from above, the lightmap. The game
/// still has its lighting sprites (OPENDREAM_LIGHTMAP in their appearance_flags), and each shows its tile's part of the
/// lightmap. So what the game does with those sprites and their plane keeps working: night vision, colored sight, areas
/// without lighting, and the 3D view.
///
/// Making the lightmap:
/// <list type="number">
/// <item>Every light gets a row of the shadow texture: how far its light gets in each direction. Rows are kept for as long as
/// the light and the walls around it stay put.</item>
/// <item>Light bouncing off floors and walls is worked out per tile, and drawn as a soft glow.</item>
/// <item>Every light is drawn on top, as bright as the game has it, with soft shadows from its row. That's one draw call.</item>
/// <item>The lightmap is made from that: the sum is fitted into what can be shown, and walls take the light from the floor on
/// the sides of them that the player sees.</item>
/// </list>
/// The lightmap is kept too, until something changes.
/// </remarks>
internal sealed partial class DreamViewOverlay {
    /// <summary>
    /// How far outside the lightmap walls are kept track of, in tiles. Lights don't shine any further than this either.
    /// </summary>
    private const int LightMargin = 16;

    /// <summary>
    /// How far outside the lightmap bounced light is worked out, in tiles. Little of it gets any further.
    /// </summary>
    private const int BounceMargin = 12;

    private const int MaxLightRows = 256;

    /// <summary>
    /// What depths in the shadow texture are fractions of, as in light.swsl
    /// </summary>
    private const float LightMaxDepth = 32f;

    /// <summary>
    /// The invisibility of the lighting in vgstation13. Anything harder to see than this doesn't stop light.
    /// </summary>
    private const int LightSeeInvisibility = 20;

    /// <summary>
    /// How much of the color of a floor gets into the light it reflects
    /// </summary>
    private const float BounceTint = 0.7f;

    private bool _lightsEnabled;
    private float _lightSoftness;
    private float _lightBounce;

    /// <summary>
    /// The lightmap was made for this frame
    /// </summary>
    private bool _lightmapActive;

    /// <summary>
    /// The z-level the lightmap is of
    /// </summary>
    private EntityUid _lightmapGrid;

    private bool _lightWallsDirty = true;
    private uint _lightWallsVersion;
    private bool _lightSettingsDirty;

    /// <summary>
    /// The grid tile in the bottom-left corner of the lightmap, and its size in tiles
    /// </summary>
    private Vector2i _lightmapOrigin, _lightmapTiles;

    /// <summary>
    /// The walls around the lightmap, with <see cref="LightMargin"/> tiles more on each side
    /// </summary>
    private readonly LightGrid _lightWalls = new();

    private List<ShownLight> _shownLights = new();
    private List<ShownLight> _lastShownLights = new();
    private readonly LightRow?[] _lightRows = new LightRow?[MaxLightRows];
    private readonly Dictionary<LightRowKey, LightRow> _lightRowOf = new();
    private uint _lightFrame;
    private readonly Rgba32[] _lightRowPixels = new Rgba32[LightGrid.Directions];
    private OwnedTexture? _lightShadowTexture;

    private Vector3[] _directLight = [];
    private Vector3[] _bounceTints = [];
    private Vector3[] _bouncedLight = [];
    private readonly Dictionary<(DMIResource, string?, AtomDirection), Vector3> _iconTints = new();

    private IRenderTexture? _lightSumRenderTarget;
    private IRenderTexture? _lightmapRenderTarget;
    private AtlasTexture[] _lightmapTextures = [];
    private readonly List<DrawVertexUV2DColor> _lightVertices = new();
    private List<DrawVertexUV2DColor> _wallLightVertices = new();
    private List<DrawVertexUV2DColor> _lastWallLightVertices = new();
    private ShaderInstance _lightInstance = default!;
    private ShaderInstance _lightmapInstance = default!;

    /// <summary>
    /// A light this frame
    /// </summary>
    /// <param name="Position">In tiles from the bottom-left corner of <see cref="_lightWalls"/></param>
    /// <param name="Range">In tiles</param>
    /// <param name="Color">Its color times its power</param>
    /// <param name="Row">Its row in the shadow texture</param>
    private record struct ShownLight(Vector2 Position, float Range, Vector3 Color, int Row);

    /// <param name="X">In 256ths of a tile, in map coordinates</param>
    /// <param name="Y">In 256ths of a tile, in map coordinates</param>
    /// <param name="Range">In tiles</param>
    private record struct LightRowKey(int X, int Y, float Range);

    /// <summary>
    /// Where the lights in one place with one range shine
    /// </summary>
    private sealed class LightRow(int index) {
        public readonly int Index = index;

        /// <summary>
        /// How far the light gets in each direction
        /// </summary>
        public readonly float[] Depths = new float[LightGrid.Directions];

        /// <summary>
        /// How brightly it lights the tiles within <see cref="TileReach"/> of its own, by rows
        /// </summary>
        public float[] Tiles = [];

        /// <summary>
        /// How many tiles <see cref="Tiles"/> reaches past the light's own on each side
        /// </summary>
        public int TileReach;

        public LightRowKey Key;
        public uint WallsVersion;
        public int WallsHash;
        public uint LastUsed;
    }

    private void InitLights() {
        _lightInstance = _protoManager.Index<ShaderPrototype>(OdShaderId.Light).InstanceUnique();
        _lightmapInstance = _protoManager.Index<ShaderPrototype>(OdShaderId.Lightmap).InstanceUnique();

        _configurationManager.OnValueChanged(OpenDreamCVars.Lights, value => _lightsEnabled = value, true);
        _configurationManager.OnValueChanged(OpenDreamCVars.LightSoftness, value => {
            _lightSoftness = Math.Clamp(value, 0.02f, 1f);
            _lightSettingsDirty = true;
        }, true);
        _configurationManager.OnValueChanged(OpenDreamCVars.LightBounce, value => {
            _lightBounce = Math.Clamp(value, 0f, 1f);
            _lightSettingsDirty = true;
        }, true);
    }

    /// <summary>
    /// Makes this frame's lightmap, unless the last one is still right
    /// </summary>
    /// <param name="handle">Draws the lightmap</param>
    /// <param name="gridUid">The z-level the eye is on</param>
    /// <param name="grid">The z-level the eye is on</param>
    /// <param name="eyeTile">The tile the eye is on</param>
    /// <param name="eyePosition">World position of the eye's centre, mid-glide included</param>
    /// <param name="tiles">The tiles around the view</param>
    /// <param name="seeTurfs">The eye sees every turf, whatever is in the way</param>
    private void UpdateLightmap(DrawingHandleWorld handle, EntityUid gridUid, MapGridComponent grid, Vector2i eyeTile,
        Vector2 eyePosition, ViewAlgorithm.Tile?[,] tiles, bool seeTurfs) {
        _lightmapActive = false;
        if (!_lightsEnabled || _entityManager.Count<DreamLightsComponent>() == 0)
            return;

        using var _ = _prof.Group("lightmap");

        var size = new Vector2i(tiles.GetLength(0), tiles.GetLength(1));
        var origin = eyeTile - _tileViewRange.Center - Vector2i.One;
        var moved = origin != _lightmapOrigin || size != _lightmapTiles || gridUid != _lightmapGrid;
        _lightmapGrid = gridUid;
        _lightmapOrigin = origin;
        _lightmapTiles = size;
        _lightmapActive = true;
        _lightFrame++;

        var redraw = RefreshLightTextures() || _lightSettingsDirty || moved;
        _lightSettingsDirty = false;
        if (moved || _lightWallsDirty)
            redraw |= FindLightWalls(gridUid, grid);

        redraw |= FindLights(gridUid);
        if (redraw) {
            FindBouncedLight();
            DrawLights(handle);
        }

        // Tiles are drawn around whole coordinates, so a tile's corner is half a tile from them
        FindWallLight(tiles, eyePosition - origin + new Vector2(0.5f), seeTurfs);
        if (redraw || !SameVertices(_wallLightVertices, _lastWallLightVertices))
            DrawLightmap(handle);

        (_wallLightVertices, _lastWallLightVertices) = (_lastWallLightVertices, _wallLightVertices);
    }

    /// <summary>
    /// Has the sprites added to the sprite container since <paramref name="firstSprite"/> show their tile's light, if they're
    /// the game's lighting
    /// </summary>
    private void ShowLightmap(int firstSprite, Vector2i tile) {
        if (!_lightmapActive)
            return;

        var position = tile - _lightmapOrigin;
        if (position.X < 0 || position.Y < 0 || position.X >= _lightmapTiles.X || position.Y >= _lightmapTiles.Y)
            return;

        for (var i = firstSprite; i < _spriteContainer.Count; i++) {
            var sprite = _spriteContainer[i];
            if ((sprite.AppearanceFlags & AppearanceFlags.Lightmap) == 0)
                continue;

            sprite.TextureOverride = _lightmapTextures[position.Y * _lightmapTiles.X + position.X];
            sprite.ColorMatrixToApply = ColorMatrix.Identity;
            sprite.ColorToApply = Color.White;
            sprite.ShowsLightmap = true;
        }
    }

    /// <summary>
    /// About what light is on a point of the ground, as it'd show
    /// </summary>
    /// <param name="position">In map coordinates</param>
    private Color LightmapAt(Vector2 position) {
        var point = position - _lightmapOrigin + new Vector2(LightMargin + 0.5f);
        var light = Vector3.Zero;
        foreach (var shown in _shownLights)
            light += shown.Color * StrengthAt(_lightRows[shown.Row]!, point - shown.Position);

        var tile = LightGrid.TileOf(point);
        if (_lightWalls.Contains(tile))
            light += _bouncedLight[tile.Y * _lightWalls.Width + tile.X];

        // As lightmap.swsl does it
        light = Vector3.Max(light, Vector3.Zero);
        var brightest = Math.Max(light.X, Math.Max(light.Y, light.Z));
        if (brightest > 0.6f)
            light *= (1 - 0.4f * MathF.Exp((0.6f - brightest) / 0.4f)) / brightest;

        return new Color(light.X, light.Y, light.Z);
    }

    /// <returns>Whether the light has to be drawn again</returns>
    private bool RefreshLightTextures() {
        if (_lightShadowTexture == null) {
            var parameters = TextureLoadParameters.Default;
            parameters.Srgb = false;
            _lightShadowTexture = _clyde.CreateBlankTexture<Rgba32>(new(LightGrid.Directions, MaxLightRows), "Light Shadows", parameters);
        }

        var pixels = _lightmapTiles * IconSize;
        if (_lightmapRenderTarget?.Size == pixels)
            return false;

        _lightSumRenderTarget?.Dispose();
        _lightmapRenderTarget?.Dispose();
        // Smoothed, for walls taking light from between pixels and for the 3D view. In 2D each pixel is one of an icon's.
        var smooth = new TextureSampleParameters { Filter = true };
        _lightSumRenderTarget = _clyde.CreateRenderTarget(pixels, new(RenderTargetColorFormat.Rgba16F), smooth, "Light Sum");
        _lightmapRenderTarget = _clyde.CreateRenderTarget(pixels, new(RenderTargetColorFormat.Rgba8Srgb), smooth, "Lightmap");

        _lightmapTextures = new AtlasTexture[_lightmapTiles.X * _lightmapTiles.Y];
        for (var y = 0; y < _lightmapTiles.Y; y++) {
            for (var x = 0; x < _lightmapTiles.X; x++) {
                // Textures are measured from the top
                _lightmapTextures[y * _lightmapTiles.X + x] = new(_lightmapRenderTarget.Texture,
                    UIBox2.FromDimensions(x * IconSize, pixels.Y - (y + 1) * IconSize, IconSize, IconSize));
            }
        }

        return true;
    }

    /// <summary>
    /// Finds the tiles that stop light, and the color of the floors
    /// </summary>
    /// <returns>Whether there's any change to them</returns>
    private bool FindLightWalls(EntityUid gridUid, MapGridComponent grid) {
        _lightWallsDirty = false;

        var size = _lightmapTiles + new Vector2i(LightMargin * 2, LightMargin * 2);
        var origin = _lightmapOrigin - new Vector2i(LightMargin, LightMargin);
        if (_bounceTints.Length != size.X * size.Y) {
            _directLight = new Vector3[size.X * size.Y];
            _bounceTints = new Vector3[size.X * size.Y];
            _bouncedLight = new Vector3[size.X * size.Y];
        }

        _lightWalls.Begin(size.X, size.Y);

        var tintsChanged = false;
        var tileRefs = _mapSystem.GetTilesIntersecting(gridUid, grid, Box2.FromDimensions(origin, size));
        while (tileRefs.MoveNext(out var tileRef)) {
            var position = tileRef.GridIndices - origin;
            if (!_lightWalls.Contains(position))
                continue;

            var icon = _appearanceSystem.GetTurfIcon((uint)tileRef.Tile.TypeId);
            if (icon.Appearance?.Opacity is true)
                _lightWalls.SetOpaque(position);

            var tint = TintOf(icon);
            ref var oldTint = ref _bounceTints[position.Y * size.X + position.X];
            tintsChanged |= tint != oldTint;
            oldTint = tint;
        }

        foreach (var uid in _spriteSystem.OpaqueEntities) {
            if (!_spriteQuery.TryGetComponent(uid, out var sprite) || !_xformQuery.TryGetComponent(uid, out var transform))
                continue;

            // Only what's right on the map, and not in something else
            if (transform.ParentUid != gridUid || sprite.Icon.Appearance is not { Opacity: true, Invisibility: <= LightSeeInvisibility })
                continue;

            _lightWalls.SetOpaque(_mapSystem.WorldToTile(gridUid, grid, _transformSystem.GetWorldPosition(transform)) - origin);
        }

        if (_lightWalls.End())
            _lightWallsVersion++;
        else if (!tintsChanged)
            return false;

        return true;
    }

    /// <summary>
    /// The color of the light a floor reflects: that of its icon, as bright as if it were white
    /// </summary>
    private Vector3 TintOf(DreamIcon icon) {
        if (icon.DMI is not { } dmi || icon.Appearance == null)
            return Vector3.One;

        var key = (dmi, icon.IconState, icon.Direction);
        if (_iconTints.TryGetValue(key, out var tint))
            return tint;

        var sum = Vector3.Zero;
        for (var y = 2; y < dmi.IconSize.Y; y += 4) {
            for (var x = 2; x < dmi.IconSize.X; x += 4) {
                if (dmi.GetPixel(icon.IconState, icon.Direction, new(x, y)) is { } pixel)
                    sum += new Vector3(pixel.R, pixel.G, pixel.B) * pixel.A;
            }
        }

        var brightest = Math.Max(sum.X, Math.Max(sum.Y, sum.Z));
        tint = brightest < 0.01f ? Vector3.One : Vector3.Lerp(Vector3.One, sum / brightest, BounceTint);
        _iconTints.Add(key, tint);
        return tint;
    }

    /// <summary>
    /// Finds the lights that shine on the lightmap, and their shadows
    /// </summary>
    /// <returns>Whether anything is different from last frame</returns>
    private bool FindLights(EntityUid gridUid) {
        (_shownLights, _lastShownLights) = (_lastShownLights, _shownLights);
        _shownLights.Clear();

        var changed = false;
        var mapId = _xformQuery.GetComponent(gridUid).MapID;
        var lightmap = Box2.FromDimensions(new Vector2(LightMargin), _lightmapTiles);
        var query = _entityManager.EntityQueryEnumerator<DreamLightsComponent, TransformComponent>();
        while (query.MoveNext(out var lights, out var transform)) {
            if (transform.MapID != mapId)
                continue;

            var mapPosition = _transformSystem.GetWorldPosition(transform);
            foreach (var light in lights.Lights) {
                var range = Math.Min(light.Range, LightMargin);
                var reach = LightReach(range);
                var lightPosition = mapPosition + light.Offset;
                var position = lightPosition - _lightmapOrigin + new Vector2(LightMargin + 0.5f);
                var nearest = Vector2.Clamp(position, lightmap.BottomLeft, lightmap.TopRight);
                if (reach <= 0 || (nearest - position).LengthSquared() >= reach * reach)
                    continue;

                if (GetLightRow(lightPosition, position, range, ref changed) is { } row)
                    _shownLights.Add(new(position, range, light.Color, row.Index));
            }
        }

        if (changed || _shownLights.Count != _lastShownLights.Count)
            return true;

        for (var i = 0; i < _shownLights.Count; i++) {
            if (_shownLights[i] != _lastShownLights[i])
                return true;
        }

        return false;
    }

    /// <summary>
    /// How far from a light its brightness is 0, see <see cref="LightGrid.Falloff"/>
    /// </summary>
    private static float LightReach(float range) {
        return MathF.Sqrt(Math.Max(0, range * range - 1));
    }

    /// <summary>
    /// Where a light shines, which is the same for every light with its range in the same place
    /// </summary>
    /// <param name="mapPosition">Where the light is, in map coordinates</param>
    /// <param name="position">Where the light is on <see cref="_lightWalls"/></param>
    /// <param name="range">Its range</param>
    /// <param name="changed">Set if this had to be worked out</param>
    /// <returns>Null if there are too many lights</returns>
    private LightRow? GetLightRow(Vector2 mapPosition, Vector2 position, float range, ref bool changed) {
        var key = new LightRowKey((int)MathF.Round(mapPosition.X * 256), (int)MathF.Round(mapPosition.Y * 256), range);
        var isNew = !_lightRowOf.TryGetValue(key, out var row);
        if (row == null) {
            row = TakeLightRow();
            if (row == null)
                return null;

            row.Key = key;
            _lightRowOf.Add(key, row);
        }

        row.LastUsed = _lightFrame;
        if (!isNew && row.WallsVersion == _lightWallsVersion)
            return row;

        var reach = LightReach(range);
        var wallsHash = _lightWalls.HashAround(position, reach);
        row.WallsVersion = _lightWallsVersion;
        if (!isNew && row.WallsHash == wallsHash)
            return row;

        changed = true;
        row.WallsHash = wallsHash;
        _lightWalls.CastShadows(position, reach + 1, row.Depths);
        for (var i = 0; i < row.Depths.Length; i++) {
            var depth = (int)(Math.Clamp(row.Depths[i] / LightMaxDepth, 0, 1) * ushort.MaxValue);

            _lightRowPixels[i] = new((byte)(depth >> 8), (byte)depth, 0, 255);
        }

        _lightShadowTexture!.SetSubImage(new(0, row.Index), new(LightGrid.Directions, 1), _lightRowPixels);

        // Several points on each tile, so it changes smoothly as the light moves
        var tile = LightGrid.TileOf(position);
        row.TileReach = (int)MathF.Ceiling(reach);
        var width = row.TileReach * 2 + 1;
        if (row.Tiles.Length != width * width)
            row.Tiles = new float[width * width];
        for (var y = 0; y < width; y++) {
            for (var x = 0; x < width; x++) {
                var corner = new Vector2(tile.X + x - row.TileReach, tile.Y + y - row.TileReach) - position;

                row.Tiles[y * width + x] = (
                    StrengthAt(row, corner + new Vector2(0.25f, 0.25f)) + StrengthAt(row, corner + new Vector2(0.75f, 0.25f)) +
                    StrengthAt(row, corner + new Vector2(0.25f, 0.75f)) + StrengthAt(row, corner + new Vector2(0.75f, 0.75f))) / 4;
            }
        }

        return row;
    }

    /// <summary>
    /// A row that's free, or that hasn't been used for the longest
    /// </summary>
    private LightRow? TakeLightRow() {
        LightRow? oldest = null;
        for (var i = 0; i < MaxLightRows; i++) {
            if (_lightRows[i] is not { } row)
                return _lightRows[i] = new(i);

            if (oldest == null || row.LastUsed < oldest.LastUsed)
                oldest = row;
        }

        if (oldest!.LastUsed == _lightFrame)
            return null;

        _lightRowOf.Remove(oldest.Key);
        return oldest;
    }

    /// <summary>
    /// How bright a light is somewhere, from 0 to 1
    /// </summary>
    /// <param name="row">The light</param>
    /// <param name="offset">From the light to there</param>
    private static float StrengthAt(LightRow row, Vector2 offset) {
        var strength = LightGrid.Falloff(offset.LengthSquared(), row.Key.Range);

        return strength > 0 && LightGrid.Reaches(row.Depths, offset) ? strength : 0;
    }

    private void FindBouncedLight() {
        Array.Clear(_bouncedLight);
        if (_lightBounce <= 0)
            return;

        var area = UIBox2i.FromDimensions(new Vector2i(LightMargin - BounceMargin, LightMargin - BounceMargin),
            _lightmapTiles + new Vector2i(BounceMargin * 2, BounceMargin * 2));

        Array.Clear(_directLight);
        foreach (var light in _shownLights) {
            var row = _lightRows[light.Row]!;
            var corner = LightGrid.TileOf(light.Position) - new Vector2i(row.TileReach, row.TileReach);
            var width = row.TileReach * 2 + 1;
            for (var y = Math.Max(corner.Y, area.Top); y < Math.Min(corner.Y + width, area.Bottom); y++) {
                for (var x = Math.Max(corner.X, area.Left); x < Math.Min(corner.X + width, area.Right); x++)
                    _directLight[y * _lightWalls.Width + x] += light.Color * row.Tiles[(y - corner.Y) * width + x - corner.X];
            }
        }

        _lightWalls.Bounce(_directLight, _bounceTints, _lightBounce, area, _bouncedLight);
    }

    /// <summary>
    /// Adds up all the light there is
    /// </summary>
    private void DrawLights(DrawingHandleWorld handle) {
        _lightVertices.Clear();

        if (_lightBounce > 0) {
            for (var y = 0; y < _lightmapTiles.Y; y++) {
                for (var x = 0; x < _lightmapTiles.X; x++) {
                    if (!_lightWalls.IsOpaque(new(x + LightMargin, y + LightMargin)))
                        AddBouncedLight(x, y);
                }
            }
        }

        foreach (var light in _shownLights) {
            var position = light.Position - new Vector2(LightMargin);
            var reach = LightReach(light.Range);
            var row = 1 - (light.Row + 0.5f) / MaxLightRows; // Textures are measured from the top

            AddCorner(-1, -1);
            AddCorner(1, -1);
            AddCorner(1, 1);
            AddCorner(-1, -1);
            AddCorner(1, 1);
            AddCorner(-1, 1);

            void AddCorner(int x, int y) {
                var offset = new Vector2(x, y) * reach;

                AddLightVertex(position + offset, offset, light.Range, row, light.Color);
            }
        }

        handle.RenderInRenderTarget(_lightSumRenderTarget!, () => {
            if (_lightVertices.Count == 0)
                return;

            handle.UseShader(_lightInstance);
            handle.SetTransform(Matrix3x2.CreateScale(IconSize) * CreateRenderTargetFlipMatrix(_lightSumRenderTarget!.Size, Vector2.Zero));
            handle.DrawPrimitives(DrawPrimitiveTopology.TriangleList, _lightShadowTexture!, CollectionsMarshal.AsSpan(_lightVertices));
            handle.UseShader(null);
        }, Color.Black);
    }

    private void AddLightVertex(Vector2 position, Vector2 offset, float range, float row, Vector3 color) {
        _lightVertices.Add(new(position, offset, new Color(color.X, color.Y, color.Z, _lightSoftness)) { UV2 = new(range, row) });
    }

    /// <summary>
    /// Adds the light bounced onto a tile of the lightmap, smoothed between it and the tiles around it
    /// </summary>
    private void AddBouncedLight(int x, int y) {
        var corner = new Vector2(x, y);
        var southWest = BouncedAtCorner(-1, -1);
        var southEast = BouncedAtCorner(1, -1);
        var northEast = BouncedAtCorner(1, 1);
        var northWest = BouncedAtCorner(-1, 1);
        var middle = (southWest + southEast + northEast + northWest) / 4;

        AddTriangle(new(0, 0), southWest, new(1, 0), southEast);
        AddTriangle(new(1, 0), southEast, new(1, 1), northEast);
        AddTriangle(new(1, 1), northEast, new(0, 1), northWest);
        AddTriangle(new(0, 1), northWest, new(0, 0), southWest);
        return;

        void AddTriangle(Vector2 a, Vector3 lightA, Vector2 b, Vector3 lightB) {
            AddLightVertex(corner + a, Vector2.Zero, 0, 0, lightA);
            AddLightVertex(corner + b, Vector2.Zero, 0, 0, lightB);
            AddLightVertex(corner + new Vector2(0.5f), Vector2.Zero, 0, 0, middle);
        }

        // From the tiles around the corner that light can get to from this one
        Vector3 BouncedAtCorner(int towardsX, int towardsY) {
            var light = Vector3.Zero;
            var count = 0;

            TryAdd(0, 0);
            var sideOpen = TryAdd(towardsX, 0);
            sideOpen |= TryAdd(0, towardsY);
            if (sideOpen)
                TryAdd(towardsX, towardsY);

            return light / count;

            bool TryAdd(int offsetX, int offsetY) {
                var tile = new Vector2i(x + LightMargin + offsetX, y + LightMargin + offsetY);
                if (_lightWalls.IsOpaque(tile))
                    return false;

                light += _bouncedLight[tile.Y * _lightWalls.Width + tile.X];
                count++;
                return true;
            }
        }
    }

    /// <summary>
    /// Works out which sides of each wall the player sees, for where it takes its light from
    /// </summary>
    /// <param name="tiles">The tiles around the view</param>
    /// <param name="eye">The eye's position on the lightmap, in tiles</param>
    /// <param name="seeTurfs">The eye sees every turf, whatever is in the way</param>
    private void FindWallLight(ViewAlgorithm.Tile?[,] tiles, Vector2 eye, bool seeTurfs) {
        _wallLightVertices.Clear();

        // The floor. The walls go over it.
        AddQuad(Vector2.Zero, _lightmapTiles, new Color(0, 0, 0, 0));

        for (var y = 0; y < _lightmapTiles.Y; y++) {
            for (var x = 0; x < _lightmapTiles.X; x++) {
                if (!IsWall(x, y))
                    continue;

                // A side the player is level with doesn't count for much, so nothing jumps as they walk past it
                var sides = new Color(
                    IsSeen(x, y - 1) ? Math.Clamp((y - eye.Y) * 2, 0.02f, 1) : 0,
                    IsSeen(x, y + 1) ? Math.Clamp((eye.Y - y - 1) * 2, 0.02f, 1) : 0,
                    IsSeen(x - 1, y) ? Math.Clamp((x - eye.X) * 2, 0.02f, 1) : 0,
                    IsSeen(x + 1, y) ? Math.Clamp((eye.X - x - 1) * 2, 0.02f, 1) : 0);

                if (sides is { R: 0, G: 0, B: 0, A: 0 }) {
                    // The corner of a room. The one nearest the player, if there are several.
                    var nearest = float.MaxValue;
                    for (var i = 0; i < 4; i++) {
                        var corner = new Vector2i(i & 1, i >> 1);
                        var distance = (new Vector2(x, y) + corner - eye).LengthSquared();
                        if (distance >= nearest || !IsSeen(x + corner.X * 2 - 1, y + corner.Y * 2 - 1))
                            continue;

                        nearest = distance;
                        sides = new Color(-1, corner.X, corner.Y, 0);
                    }
                }

                AddQuad(new(x, y), Vector2.One, sides);
            }
        }

        return;

        bool IsWall(int x, int y) => _lightWalls.IsOpaque(new(x + LightMargin, y + LightMargin));

        bool IsSeen(int x, int y) {
            if (x < 0 || y < 0 || x >= _lightmapTiles.X || y >= _lightmapTiles.Y || IsWall(x, y))
                return false;

            return seeTurfs || (tiles[x, y] is { } tile && IsTileDrawn(tile));
        }

        void AddQuad(Vector2 corner, Vector2 size, Color sides) {
            AddVertex(0, 0);
            AddVertex(1, 0);
            AddVertex(1, 1);
            AddVertex(0, 0);
            AddVertex(1, 1);
            AddVertex(0, 1);

            void AddVertex(int x, int y) {
                var inTile = new Vector2(x, y) * size;

                _wallLightVertices.Add(new(corner + inTile, (corner + inTile) / _lightmapTiles, sides) { UV2 = inTile });
            }
        }
    }

    private void DrawLightmap(DrawingHandleWorld handle) {
        _lightmapInstance.SetParameter("tileSize", Vector2.One / _lightmapTiles);

        handle.RenderInRenderTarget(_lightmapRenderTarget!, () => {
            handle.UseShader(_lightmapInstance);
            handle.SetTransform(Matrix3x2.CreateScale(IconSize) * CreateRenderTargetFlipMatrix(_lightmapRenderTarget!.Size, Vector2.Zero));
            handle.DrawPrimitives(DrawPrimitiveTopology.TriangleList, _lightSumRenderTarget!.Texture, CollectionsMarshal.AsSpan(_wallLightVertices));
            handle.UseShader(null);
        }, Color.Black);
    }

    private static bool SameVertices(List<DrawVertexUV2DColor> a, List<DrawVertexUV2DColor> b) {
        if (a.Count != b.Count)
            return false;

        for (var i = 0; i < a.Count; i++) {
            if (a[i].Position != b[i].Position || a[i].Color != b[i].Color)
                return false;
        }

        return true;
    }
}
