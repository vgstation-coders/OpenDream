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
/// Not BYOND behaviour: the client draws the lights DM code makes with opendream_light() and the skies it makes with
/// opendream_sky(), instead of the game working out the light on each tile and drawing it with a sprite there.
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
/// <item>The light on each tile, and the light bouncing off floors and walls, are worked out with <see cref="LightGrid"/>, as
/// the server works them out for DM code (opendream_lumcount()). The sky lights the tiles outdoors under it evenly, and
/// gets in through doors and windows a little.</item>
/// <item>Every light is drawn, as bright as vgstation13's lighting in BYOND has it, with soft shadows from its row. That's one
/// draw call.</item>
/// <item>The light in the shadows is drawn apart from that, and shows wherever it's brighter. It's what bounces there, but
/// never leaves black what would be lit in BYOND.</item>
/// <item>The lightmap is made from both, with walls taking the light from the floor on the sides of them that the player sees,
/// see <see cref="WallLight"/>. Nothing on it is brighter than in BYOND. That's what <see cref="_shownCorners"/> is for, and
/// all there is to it without shadows (opendream.light_shadows).</item>
/// </list>
/// The lightmap is kept too, until something changes.
/// </remarks>
internal sealed partial class DreamViewOverlay {
    /// <summary>
    /// How far outside the lightmap walls are kept track of, in tiles: as far as a light reaches. Clients are only sent
    /// lights within net.pvs_priority_range of the eye, which is less far than this past the edge of the view.
    /// </summary>
    private const int LightMargin = LightGrid.MaxRange;

    /// <summary>
    /// How much less than none the light on a corner can be in <see cref="_shownCornersTexture"/>, as in lightmap.swsl. With
    /// this what <see cref="LightGrid.ShownOnCorner"/> rounds it to is exactly a pixel's value.
    /// </summary>
    private const float LightLeast = 255 / 64f;

    private const int MaxLightRows = 256;

    /// <summary>
    /// What depths in the shadow texture are fractions of, as in light.swsl
    /// </summary>
    private const float LightMaxDepth = 32f;

    /// <summary>
    /// What the range of a light is a fraction of where it's added to its row, as in light.swsl
    /// </summary>
    private const float LightRangeScale = 32f;

    private bool _lightShadows;

    /// <summary>
    /// The game's lighting sprites were drawn last frame, so they'll want the lightmap this frame too
    /// </summary>
    private bool _lightmapSpritesSeen;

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

    /// <summary>
    /// The light shining on 4 points of each tile of <see cref="_lightWalls"/>, see <see cref="LightGrid.Shine"/>
    /// </summary>
    private Vector3[] _directLight = [];

    /// <summary>
    /// The light on the corners of the tiles of <see cref="_lightWalls"/> in vgstation13's lighting in BYOND, see
    /// <see cref="LightGrid.Shine"/>
    /// </summary>
    private Vector3[] _cornerLight = [];

    /// <summary>
    /// The most light that can show on the corners of the tiles of the lightmap, by rows of a corner more than there are tiles.
    /// See <see cref="LightGrid.ShownOnCorner"/>.
    /// </summary>
    private Vector3[] _shownCorners = [];

    /// <summary>
    /// All the light on those corners, also where that's more than can show. Clouds take theirs from this.
    /// </summary>
    private Vector3[] _allCorners = [];
    private Rgba32[] _shownCornerPixels = [];
    private OwnedTexture? _shownCornersTexture;
    private Vector3[] _bounceTints = [];
    private Vector3[] _bouncedLight = [];

    /// <summary>
    /// Whether there's enough light on each tile of the lightmap to see it by, now and when the light was last worked out
    /// </summary>
    private bool[] _tilesSeen = [], _lastTilesSeen = [];

    /// <summary>
    /// The light changed this frame, so it has to be drawn again
    /// </summary>
    private bool _lightsChanged;

    /// <summary>
    /// The light of the sky on each tile of <see cref="_lightWalls"/>, if it's outdoors (opendream_sky())
    /// </summary>
    private Vector3[] _skyLight = [];

    /// <summary>
    /// The light that bounces off each tile of <see cref="_lightWalls"/>: what shines on it, and the sky's. That's all the light
    /// on it but for what's in shadows.
    /// </summary>
    private Vector3[] _bounceSource = [];

    /// <summary>
    /// The light in the shadows on the corners of each tile of <see cref="_lightWalls"/>, see
    /// <see cref="LightGrid.FindShadowLight"/>
    /// </summary>
    private Vector3[] _shadowLight = [];

    /// <summary>
    /// Whether each tile of <see cref="_lightWalls"/> is outdoors, now and when the walls were last found
    /// </summary>
    private bool[] _outdoors = [], _lastOutdoors = [];

    /// <summary>
    /// Whether rain and snow fall on each tile of <see cref="_lightWalls"/>, if there are any
    /// </summary>
    private bool[] _exposed = [];

    /// <summary>
    /// The skies over the lightmap's z-level and their light, this frame and last
    /// </summary>
    private List<(DreamSky Sky, Vector3 Light)> _skies = new(), _lastSkies = new();

    /// <summary>
    /// Any tile of <see cref="_lightWalls"/> has light from the sky
    /// </summary>
    private bool _anySkyLight;
    private readonly Dictionary<(DMIResource, string?, AtomDirection), Vector3> _iconTints = new();

    private IRenderTexture? _lightSumRenderTarget;
    private IRenderTexture? _shadowLightRenderTarget;
    private IRenderTexture? _lightmapRenderTarget;
    private AtlasTexture[] _lightmapTextures = [];
    private readonly List<DrawVertexUV2DColor> _lightVertices = new();
    private readonly List<DrawVertexUV2DColor> _shadowLightVertices = new();
    private List<DrawVertexUV2DColor> _wallLightVertices = new();
    private List<DrawVertexUV2DColor> _lastWallLightVertices = new();
    private ShaderInstance _lightInstance = default!;
    private ShaderInstance _lightmapInstance = default!;

    /// <summary>
    /// A light this frame
    /// </summary>
    /// <param name="Position">Where it shines from, in tiles from the bottom-left corner of <see cref="_lightWalls"/></param>
    /// <param name="Middle">Its middle, see <see cref="LightGrid.Shine"/></param>
    /// <param name="Range">In tiles</param>
    /// <param name="Color">Its color times its power</param>
    /// <param name="Row">Its row in the shadow texture</param>
    private record struct ShownLight(Vector2 Position, Vector2 Middle, float Range, Vector3 Color, int Row);

    /// <param name="X">In 256ths of a tile, in map coordinates</param>
    /// <param name="Y">In 256ths of a tile, in map coordinates</param>
    /// <param name="Offset">Where that is from the light's middle</param>
    /// <param name="Range">In tiles</param>
    private record struct LightRowKey(int X, int Y, Vector2 Offset, float Range);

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
        /// How brightly it lights the tiles within <see cref="TileReach"/> of its middle's, by rows with 4 for each tile
        /// </summary>
        public float[] Tiles = [];

        /// <summary>
        /// How brightly it lights the corners of those tiles in vgstation13's lighting in BYOND, see <see cref="LightGrid.Shine"/>
        /// </summary>
        public float[] Corners = [];

        /// <summary>
        /// How many tiles <see cref="Tiles"/> reaches past that of the light's middle on each side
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

        InitGlow();

        _cvars.OnValueChanged(OpenDreamCVars.LightShadows, value => {
            _lightShadows = value;
            _lightSettingsDirty = true;
        }, true);
        _cvars.OnValueChanged(OpenDreamCVars.LightSoftness, value => {
            _lightSoftness = Math.Clamp(value, 0.02f, 1f);
            _lightSettingsDirty = true;
        }, true);
        _cvars.OnValueChanged(OpenDreamCVars.LightBounce, value => {
            _lightBounce = Math.Clamp(value, 0f, 1f);
            _lightSettingsDirty = true;
        }, true);
    }

    /// <summary>
    /// Works out the light on the tiles around the view this frame, unless it's still the same. Which tiles the player sees
    /// depends on it, so this goes before that, and <see cref="UpdateLightmap"/> after.
    /// </summary>
    /// <param name="gridUid">The z-level the eye is on</param>
    /// <param name="grid">The z-level the eye is on</param>
    /// <param name="eyeTile">The tile the eye is on</param>
    private void UpdateTileLight(EntityUid gridUid, MapGridComponent grid, Vector2i eyeTile) {
        var wasActive = _lightmapActive;
        _lightmapActive = false;
        _lightsChanged = false;
        // Not only once the game's lighting has been seen: that may all be on tiles that are only seen by this light
        var wanted = _lightmapSpritesSeen || _entityManager.Count<DreamLightsComponent>() > 0 ||
                     _entityManager.HasComponent<DreamSkiesComponent>(gridUid) || WantsGlow;
        _lightmapSpritesSeen = false;
        _lightmapPlane = int.MaxValue;
        if (!wanted) {
            _weatherSky = -1;
            _weather = default;
            _tileInfoDirty |= wasActive; // Tiles may have been seen by the light there was
            return;
        }

        using var _ = _prof.Group("tile light");

        var size = new Vector2i(_tileViewRange.Width + 2, _tileViewRange.Height + 2);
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

        redraw |= FindSkies(gridUid);
        redraw |= FindWeather(eyeTile);
        redraw |= FindLights(gridUid);
        if (redraw) {
            FindTileLight();
            FindTilesSeen();
            _lightsChanged = true;
        }

        _tileInfoDirty |= !wasActive;
    }

    /// <summary>
    /// Makes this frame's lightmap from the light <see cref="UpdateTileLight"/> worked out, unless the last one is still right
    /// </summary>
    /// <param name="handle">Draws the lightmap</param>
    /// <param name="eyePosition">World position of the eye's centre, mid-glide included</param>
    /// <param name="tiles">The tiles around the view</param>
    /// <param name="seeTurfs">The eye sees every turf, whatever is in the way</param>
    /// <param name="seeVis">The most invisible things the player sees</param>
    private void UpdateLightmap(DrawingHandleWorld handle, Vector2 eyePosition, ViewAlgorithm.Tile?[,] tiles, bool seeTurfs, sbyte seeVis) {
        if (!_lightmapActive)
            return;

        using var _ = _prof.Group("lightmap");

        if (_lightsChanged) {
            DrawLights(handle);
            DrawUnderWeather(handle);
        }
        var glowChanged = UpdateGlow(handle, seeVis);

        // Tiles are drawn around whole coordinates, so a tile's corner is half a tile from them
        FindWallLight(tiles, eyePosition - _lightmapOrigin + new Vector2(0.5f), seeTurfs);
        if (FindLightmapWeather() || _lightsChanged || glowChanged || !SameVertices(_wallLightVertices, _lastWallLightVertices))
            DrawLightmap(handle);

        (_wallLightVertices, _lastWallLightVertices) = (_lastWallLightVertices, _wallLightVertices);
    }

    /// <summary>
    /// Has the sprites added to the sprite container since <paramref name="firstSprite"/> show their tile's light, if they're
    /// the game's lighting
    /// </summary>
    private void ShowLightmap(int firstSprite, Vector2i tile) => ShowLightmap(Sprites, firstSprite, tile);

    /// <inheritdoc cref="ShowLightmap(int, Vector2i)"/>
    private void ShowLightmap(List<RendererMetaData> sprites, int firstSprite, Vector2i tile) {
        if (!_lightmapActive) {
            for (var i = firstSprite; i < sprites.Count; i++)
                _lightmapSpritesSeen |= (sprites[i].AppearanceFlags & AppearanceFlags.Lightmap) != 0;

            return;
        }

        _lightmapSpritesSeen = true;
        var position = tile - _lightmapOrigin;
        if (position.X < 0 || position.Y < 0 || position.X >= _lightmapTiles.X || position.Y >= _lightmapTiles.Y)
            return;

        for (var i = firstSprite; i < sprites.Count; i++) {
            var sprite = sprites[i];
            if ((sprite.AppearanceFlags & AppearanceFlags.Lightmap) == 0)
                continue;

            _lightmapPlane = Math.Min(_lightmapPlane, sprite.Plane);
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
        var tile = LightGrid.TileOf(point);
        var index = tile - new Vector2i(LightMargin, LightMargin);
        if (index.X < 0 || index.Y < 0 || index.X >= _lightmapTiles.X || index.Y >= _lightmapTiles.Y)
            return Color.Black;

        var inTile = point - tile;
        var light = LightGrid.SmoothedCorners(_shownCorners, _lightmapTiles.X, index, inTile);
        var skyLight = _skyLight[tile.Y * _lightWalls.Width + tile.X];
        var (clouds, drift, lightning) = _lightmapWeather;
        var underWeather = _underWeather[tile.Y * _lightWalls.Width + tile.X];
        var shade = clouds > 0 && underWeather != Vector3.Zero
            ? skyLight * _cloudShapes!.Shade(position + new Vector2(0.5f), drift, clouds)
            : Vector3.Zero;
        if (_lightShadows) {
            var shining = Vector3.Zero;
            foreach (var shown in _shownLights) {
                if (LightGrid.Reaches(_lightRows[shown.Row]!.Depths, point - shown.Position))
                    shining += shown.Color * LightGrid.SmoothFalloff(shown.Middle, shown.Range, point);
            }

            var corners = _shadowLight.AsSpan(_lightWalls.SampleAt(tile), 4);
            var shadow = (corners[0] + corners[1] + corners[2] + corners[3]) / 4;

            light = Vector3.Min(light, Vector3.Max(shining, shadow) + skyLight - shade);
        } else {
            light = Vector3.Min(light, LightGrid.SmoothedCorners(_allCorners, _lightmapTiles.X, index, inTile) - shade);
        }

        light = Vector3.Max(light, Vector3.Zero); // Lights can have negative power
        light = Vector3.Min(light + underWeather * LightningColor * lightning, Vector3.One);
        if (AnyGlows) {
            light += GlowAt(point);
            light /= Math.Max(1, Math.Max(light.X, Math.Max(light.Y, light.Z))); // Keeps the color, as lightmap.swsl does
        }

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

        var corners = _lightmapTiles + Vector2i.One;
        _shownCorners = new Vector3[corners.X * corners.Y];
        _allCorners = new Vector3[corners.X * corners.Y];
        _shownCornerPixels = new Rgba32[corners.X * 2 * corners.Y];
        _shownCornersTexture?.Dispose();
        _shownCornersTexture = _clyde.CreateBlankTexture<Rgba32>(corners * new Vector2i(2, 1), "Light Corners",
            TextureLoadParameters.Default with { Srgb = false });

        _lightSumRenderTarget?.Dispose();
        _shadowLightRenderTarget?.Dispose();
        _underWeatherRenderTarget?.Dispose();
        _lightmapRenderTarget?.Dispose();
        // Smoothed, for walls taking light from between pixels and for the 3D view. In 2D each pixel is one of an icon's.
        var smooth = new TextureSampleParameters { Filter = true };
        _lightSumRenderTarget = _clyde.CreateRenderTarget(pixels, new(RenderTargetColorFormat.Rgba16F), smooth, "Light Sum");
        _shadowLightRenderTarget = _clyde.CreateRenderTarget(pixels, new(RenderTargetColorFormat.Rgba16F), smooth, "Shadow Light");
        _underWeatherRenderTarget = _clyde.CreateRenderTarget(pixels, new(RenderTargetColorFormat.Rgba16F), smooth, "Under Weather");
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
    /// Finds the tiles that stop light, the color of the floors, the tiles outdoors, and those that rain and snow fall on
    /// </summary>
    /// <returns>Whether the light can be different for it</returns>
    private bool FindLightWalls(EntityUid gridUid, MapGridComponent grid) {
        _lightWallsDirty = false;

        var size = _lightmapTiles + new Vector2i(LightMargin * 2, LightMargin * 2);
        var origin = _lightmapOrigin - new Vector2i(LightMargin, LightMargin);
        if (_bounceTints.Length != size.X * size.Y) {
            _directLight = new Vector3[size.X * size.Y * 4];
            _cornerLight = new Vector3[(size.X + 1) * (size.Y + 1)];
            _bounceTints = new Vector3[size.X * size.Y];
            _bouncedLight = new Vector3[size.X * size.Y];
            _skyLight = new Vector3[size.X * size.Y];
            _bounceSource = new Vector3[size.X * size.Y];
            _shadowLight = new Vector3[size.X * size.Y * 4];
            _outdoors = new bool[size.X * size.Y];
            _underWeather = new Vector3[size.X * size.Y];
            _lastOutdoors = new bool[size.X * size.Y];
            _exposed = new bool[size.X * size.Y];
        }

        _lightWalls.Begin(size.X, size.Y, missing: true);
        (_outdoors, _lastOutdoors) = (_lastOutdoors, _outdoors);
        Array.Clear(_outdoors);
        Array.Clear(_exposed);

        var tintsChanged = false;
        var tileRefs = _mapSystem.GetTilesIntersecting(gridUid, grid, Box2.FromDimensions(origin, size));
        while (tileRefs.MoveNext(out var tileRef)) {
            var position = tileRef.GridIndices - origin;
            if (!_lightWalls.Contains(position))
                continue;

            var icon = _appearanceSystem.GetTurfIcon((uint)tileRef.Tile.TypeId);
            _lightWalls.SetOpaque(position, icon.Appearance?.Opacity is true);

            var tint = TintOf(icon);
            ref var oldTint = ref _bounceTints[position.Y * size.X + position.X];
            tintsChanged |= tint != oldTint;
            oldTint = tint;

            _outdoors[position.Y * size.X + position.X] = (tileRef.Tile.Flags & DreamTileFlags.Outdoors) != 0;
            _exposed[position.Y * size.X + position.X] = (tileRef.Tile.Flags & DreamTileFlags.Exposed) != 0;
        }

        foreach (var uid in _spriteSystem.OpaqueEntities) {
            if (!_spriteQuery.TryGetComponent(uid, out var sprite) || !_xformQuery.TryGetComponent(uid, out var transform))
                continue;

            // Only what's right on the map, and not in something else
            if (transform.ParentUid != gridUid || sprite.Icon.Appearance is not { Opacity: true, Invisibility: <= LightGrid.SeeInvisibility })
                continue;

            _lightWalls.SetOpaque(_mapSystem.WorldToTile(gridUid, grid, _transformSystem.GetWorldPosition(transform)) - origin);
        }

        if (_lightWalls.End())
            _lightWallsVersion++;
        else if (!tintsChanged && _outdoors.AsSpan().SequenceEqual(_lastOutdoors))
            return false;

        return true;
    }

    /// <summary>
    /// Finds the skies over the lightmap's z-level, and their light now
    /// </summary>
    /// <returns>Whether that's different from last frame</returns>
    private bool FindSkies(EntityUid gridUid) {
        (_skies, _lastSkies) = (_lastSkies, _skies);
        _skies.Clear();

        if (_entityManager.TryGetComponent<DreamSkiesComponent>(gridUid, out var component)) {
            var now = _gameTiming.CurTime;
            foreach (var sky in component.Skies)
                _skies.Add((sky, sky.LightAt(now)));
        }

        if (_skies.Count != _lastSkies.Count)
            return true;

        for (var i = 0; i < _skies.Count; i++) {
            var (sky, light) = _skies[i];
            var (lastSky, lastLight) = _lastSkies[i];
            if (sky.Low != lastSky.Low || sky.High != lastSky.High || light != lastLight)
                return true;
        }

        return false;
    }

    /// <summary>
    /// Finds the light of the sky on each tile outdoors
    /// </summary>
    private void FindSkyLight() {
        Array.Clear(_skyLight);
        Array.Clear(_underWeather);
        _anySkyLight = false;
        if (_skies.Count == 0)
            return;

        var origin = _lightmapOrigin - new Vector2i(LightMargin, LightMargin);
        for (var y = 0; y < _lightWalls.Height; y++) {
            for (var x = 0; x < _lightWalls.Width; x++) {
                var index = y * _lightWalls.Width + x;
                if (!_outdoors[index] || _lightWalls.IsOpaque(new(x, y)))
                    continue;

                // The newest sky the tile is under
                var tile = origin + new Vector2i(x, y);
                for (var i = _skies.Count - 1; i >= 0; i--) {
                    if (!_skies[i].Sky.Contains(tile))
                        continue;

                    var light = Vector3.Max(_skies[i].Light, Vector3.Zero);
                    _skyLight[index] = light;
                    _anySkyLight |= light != Vector3.Zero;
                    if (i == _weatherSky)
                        _underWeather[index] = Vector3.One;
                    break;
                }
            }
        }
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

        tint = LightGrid.FloorTint(dmi.IconSize, pixel => dmi.GetPixel(icon.IconState, icon.Direction, pixel));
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
        // Lights that only light tiles around the lightmap still bounce light onto it, as they do on the server
        var lit = Box2.FromDimensions(new Vector2(LightMargin - LightGrid.BounceMargin),
            _lightmapTiles + new Vector2i(LightGrid.BounceMargin * 2, LightGrid.BounceMargin * 2));
        var query = _entityManager.EntityQueryEnumerator<DreamLightsComponent, TransformComponent>();
        while (query.MoveNext(out var lights, out var transform)) {
            if (transform.MapID != mapId)
                continue;

            var mapPosition = _transformSystem.GetWorldPosition(transform);
            foreach (var light in lights.Lights) {
                var range = Math.Min(light.Range, LightGrid.MaxRange);
                var reach = LightGrid.Reach(range);
                var middle = mapPosition - _lightmapOrigin + new Vector2(LightMargin + 0.5f);
                var nearest = Vector2.Clamp(middle, lit.BottomLeft, lit.TopRight);
                if (reach <= 0 || (nearest - middle).LengthSquared() >= reach * reach)
                    continue;

                if (GetLightRow(mapPosition, middle, light.Offset, range, ref changed) is { } row)
                    _shownLights.Add(new(middle + light.Offset, middle, range, light.Color, row.Index));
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
    /// Where a light shines, which is the same for every light with its range in the same place
    /// </summary>
    /// <param name="mapPosition">The middle of the light, in map coordinates</param>
    /// <param name="middle">The middle of the light on <see cref="_lightWalls"/></param>
    /// <param name="offset">Where it shines from, from its middle</param>
    /// <param name="range">Its range</param>
    /// <param name="changed">Set if this had to be worked out</param>
    /// <returns>Null if there are too many lights</returns>
    private LightRow? GetLightRow(Vector2 mapPosition, Vector2 middle, Vector2 offset, float range, ref bool changed) {
        var key = new LightRowKey((int)MathF.Round(mapPosition.X * 256), (int)MathF.Round(mapPosition.Y * 256), offset, range);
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

        var position = middle + offset;
        var wallsHash = _lightWalls.HashAround(position, LightGrid.ShadowReach(position, middle, range));
        row.WallsVersion = _lightWallsVersion;
        if (!isNew && row.WallsHash == wallsHash)
            return row;

        changed = true;
        row.WallsHash = wallsHash;
        row.TileReach = LightGrid.TileReach(range);
        var width = row.TileReach * 2 + 1;
        if (row.Tiles.Length != width * width * 4) {
            row.Tiles = new float[width * width * 4];
            row.Corners = new float[(width + 1) * (width + 1)];
        }

        _lightWalls.Shine(position, middle, range, row.Depths, row.Tiles, row.Corners);
        for (var i = 0; i < row.Depths.Length; i++) {
            var depth = (int)(Math.Clamp(row.Depths[i] / LightMaxDepth, 0, 1) * ushort.MaxValue);

            _lightRowPixels[i] = new((byte)(depth >> 8), (byte)depth, 0, 255);
        }

        _lightShadowTexture!.SetSubImage(new(0, row.Index), new(LightGrid.Directions, 1), _lightRowPixels);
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
    /// Works out the light on each tile, as the server does for DM code: the light shining on it, and the light bounced onto
    /// it or the sky's
    /// </summary>
    private void FindTileLight() {
        Array.Clear(_bouncedLight);
        Array.Clear(_directLight);
        Array.Clear(_cornerLight);

        var area = UIBox2i.FromDimensions(new Vector2i(LightMargin - LightGrid.BounceMargin, LightMargin - LightGrid.BounceMargin),
            _lightmapTiles + new Vector2i(LightGrid.BounceMargin * 2, LightGrid.BounceMargin * 2));

        foreach (var light in _shownLights) {
            var row = _lightRows[light.Row]!;
            var corner = LightGrid.TileOf(light.Middle) - new Vector2i(row.TileReach, row.TileReach);
            var width = row.TileReach * 2 + 1;
            for (var y = Math.Max(corner.Y, area.Top); y < Math.Min(corner.Y + width, area.Bottom); y++) {
                for (var x = Math.Max(corner.X, area.Left); x < Math.Min(corner.X + width, area.Right); x++) {
                    var tile = ((y - corner.Y) * width + x - corner.X) * 4;
                    var sample = _lightWalls.SampleAt(new(x, y));

                    for (var i = 0; i < 4; i++)
                        _directLight[sample + i] += light.Color * row.Tiles[tile + i];
                }
            }

            for (var y = Math.Max(corner.Y, area.Top); y <= Math.Min(corner.Y + width, area.Bottom); y++) {
                for (var x = Math.Max(corner.X, area.Left); x <= Math.Min(corner.X + width, area.Right); x++) {
                    _cornerLight[y * (_lightWalls.Width + 1) + x] +=
                        light.Color * row.Corners[(y - corner.Y) * (width + 1) + x - corner.X];
                }
            }
        }

        // The sky's light bounces along with the lights'
        FindSkyLight();
        LightGrid.FindBounceSource(_directLight, _skyLight, _bounceSource);
        if (_lightBounce > 0)
            _lightWalls.Bounce(_bounceSource, _bounceTints, _lightBounce, area, _bouncedLight);

        // A tile more on each side of the lightmap, for walls that show the light on the floor beside them
        _lightWalls.FindShadowLight(_bouncedLight, _cornerLight,
            UIBox2i.FromDimensions(new(LightMargin - 1, LightMargin - 1), _lightmapTiles + new Vector2i(2, 2)), _shadowLight);

        FindShownCorners();
    }

    /// <summary>
    /// Finds the most light that can show on the corners of the lightmap's tiles
    /// </summary>
    private void FindShownCorners() {
        var size = _lightmapTiles + Vector2i.One;
        for (var y = 0; y < size.Y; y++) {
            for (var x = 0; x < size.X; x++) {
                var tile = new Vector2i(x + LightMargin, y + LightMargin); // The one to the north-east of the corner
                var sky = Vector3.Zero;

                // With a wall between them, the tiles around a corner can have different light of the sky there
                for (var i = 0; _anySkyLight && i < 4; i++)
                    sky = Vector3.Max(sky, SkyAtCorner(tile - new Vector2i(i & 1, i >> 1), i));

                var lights = _cornerLight[tile.Y * (_lightWalls.Width + 1) + tile.X];
                var shown = LightGrid.ShownOnCorner(lights, sky);
                var all = lights + sky;
                var brightest = Math.Max(all.X, Math.Max(all.Y, all.Z));

                _shownCorners[y * size.X + x] = shown;
                _allCorners[y * size.X + x] = all;

                // Textures are measured from the top. What's less than none is to the right, see lightmap.swsl.
                var pixel = (size.Y - 1 - y) * size.X * 2 + x;
                _shownCornerPixels[pixel] = new(new Vector4(shown, 1 / Math.Max(1, brightest)));
                _shownCornerPixels[pixel + size.X] = new(-shown / LightLeast);
            }
        }

        _shownCornersTexture!.SetSubImage(Vector2i.Zero, size * new Vector2i(2, 1), _shownCornerPixels);
    }

    /// <summary>
    /// Finds which tiles of the lightmap there's enough light on to see them by, as the server does for view()
    /// </summary>
    private void FindTilesSeen() {
        (_tilesSeen, _lastTilesSeen) = (_lastTilesSeen, _tilesSeen);
        if (_tilesSeen.Length != _lightmapTiles.X * _lightmapTiles.Y)
            _tilesSeen = new bool[_lightmapTiles.X * _lightmapTiles.Y];

        for (var y = 0; y < _lightmapTiles.Y; y++) {
            for (var x = 0; x < _lightmapTiles.X; x++) {
                var tile = new Vector2i(x + LightMargin, y + LightMargin);

                // A wall shows the light on the floor beside it
                _tilesSeen[y * _lightmapTiles.X + x] = _lightWalls.IsOpaque(tile)
                    ? IsFloorSeen(tile + new Vector2i(-1, 0)) || IsFloorSeen(tile + new Vector2i(1, 0)) ||
                      IsFloorSeen(tile + new Vector2i(0, -1)) || IsFloorSeen(tile + new Vector2i(0, 1))
                    : IsFloorSeen(tile);
            }
        }

        _tileInfoDirty |= !_tilesSeen.AsSpan().SequenceEqual(_lastTilesSeen);
        return;

        bool IsFloorSeen(Vector2i tile) {
            return !_lightWalls.IsOpaque(tile) &&
                   LightGrid.IsSeenBy(_lightWalls.LightOn(_directLight, _shadowLight, _cornerLight, _skyLight, tile));
        }
    }

    /// <summary>
    /// Whether there's enough light on a tile to see it by
    /// </summary>
    /// <param name="index">The tile on the lightmap, which has the same tiles as <see cref="_tileInfo"/></param>
    private bool IsSeenByLight(Vector2i index) {
        return _lightmapActive && _tilesSeen[index.Y * _lightmapTiles.X + index.X];
    }

    /// <summary>
    /// Adds up all the light there is
    /// </summary>
    private void DrawLights(DrawingHandleWorld handle) {
        if (!_lightShadows) // The corners of the tiles have all there is to it
            return;

        _lightVertices.Clear();
        _shadowLightVertices.Clear();

        Func<Vector2i, int, Vector3> litCorner = SkyAtCorner;
        Func<Vector2i, int, Vector3> shadowCorner = (tile, corner) =>
            _shadowLight[_lightWalls.SampleAt(tile) + corner] + SkyAtCorner(tile, corner);
        for (var y = 0; y < _lightmapTiles.Y; y++) {
            for (var x = 0; x < _lightmapTiles.X; x++) {
                if (_lightWalls.IsOpaque(new(x + LightMargin, y + LightMargin)))
                    continue;

                if (_anySkyLight)
                    AddSmoothedLight(_lightVertices, x, y, litCorner);
                AddSmoothedLight(_shadowLightVertices, x, y, shadowCorner);
            }
        }

        foreach (var light in _shownLights) {
            var middle = light.Middle - new Vector2(LightMargin);
            var reach = LightGrid.Reach(light.Range) + 1; // It's smoothed up to a tile further

            AddCorner(-1, -1);
            AddCorner(1, -1);
            AddCorner(1, 1);
            AddCorner(-1, -1);
            AddCorner(1, 1);
            AddCorner(-1, 1);

            void AddCorner(int x, int y) {
                var fromMiddle = new Vector2(x, y) * reach;
                var color = new Color(light.Color.X, light.Color.Y, light.Color.Z, light.Row + light.Range / LightRangeScale);

                _lightVertices.Add(new(middle + fromMiddle, fromMiddle + light.Middle - light.Position, color) { UV2 = middle });
            }
        }

        DrawLightVertices(handle, _lightSumRenderTarget!, _lightVertices);
        DrawLightVertices(handle, _shadowLightRenderTarget!, _shadowLightVertices);
    }

    private void DrawLightVertices(DrawingHandleWorld handle, IRenderTexture target, List<DrawVertexUV2DColor> vertices) {
        _lightInstance.SetParameter("softness", _lightSoftness);
        handle.RenderInRenderTarget(target, () => {
            if (vertices.Count == 0)
                return;

            handle.UseShader(_lightInstance);
            handle.SetTransform(Matrix3x2.CreateScale(IconSize) * CreateRenderTargetFlipMatrix(target.Size, Vector2.Zero));
            handle.DrawPrimitives(DrawPrimitiveTopology.TriangleList, _lightShadowTexture!, CollectionsMarshal.AsSpan(vertices));
            handle.UseShader(null);
        }, Color.Black);
    }

    /// <summary>
    /// The light of the sky on a corner of a tile, smoothed between the tiles around it
    /// </summary>
    /// <param name="tile">The tile of <see cref="_lightWalls"/></param>
    /// <param name="corner">0 for the south-west one, then south-east, north-west and north-east</param>
    private Vector3 SkyAtCorner(Vector2i tile, int corner) {
        return _lightWalls.SmoothedAtCorner(_skyLight, tile, (corner & 1) * 2 - 1, (corner >> 1) * 2 - 1, isSky: true);
    }

    /// <summary>
    /// Adds light on a tile of the lightmap that's smoothed between its corners
    /// </summary>
    /// <param name="vertices">Where to add it</param>
    /// <param name="x">The tile</param>
    /// <param name="y">The tile</param>
    /// <param name="lightAt">
    /// The light on a corner of a tile of <see cref="_lightWalls"/>: the south-west one, south-east, north-west and north-east
    /// </param>
    private void AddSmoothedLight(List<DrawVertexUV2DColor> vertices, int x, int y, Func<Vector2i, int, Vector3> lightAt) {
        var corner = new Vector2(x, y);
        var tile = new Vector2i(x + LightMargin, y + LightMargin);
        var (southWest, southEast, northWest, northEast) = (lightAt(tile, 0), lightAt(tile, 1), lightAt(tile, 2), lightAt(tile, 3));
        var middle = (southWest + southEast + northEast + northWest) / 4;

        AddTriangle(new(0, 0), southWest, new(1, 0), southEast);
        AddTriangle(new(1, 0), southEast, new(1, 1), northEast);
        AddTriangle(new(1, 1), northEast, new(0, 1), northWest);
        AddTriangle(new(0, 1), northWest, new(0, 0), southWest);
        return;

        void AddTriangle(Vector2 a, Vector3 lightA, Vector2 b, Vector3 lightB) {
            AddVertex(a, lightA);
            AddVertex(b, lightB);
            AddVertex(new(0.5f), middle);
        }

        void AddVertex(Vector2 inTile, Vector3 color) {
            vertices.Add(new(corner + inTile, Vector2.Zero, new Color(color.X, color.Y, color.Z, 0)));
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

        Func<Vector2i, bool> isSeen = IsSeen;
        for (var y = 0; y < _lightmapTiles.Y; y++) {
            for (var x = 0; x < _lightmapTiles.X; x++) {
                if (!IsWall(x, y))
                    continue;

                AddQuad(new(x, y), Vector2.One, WallLight.SidesOf(new(x, y), eye, seeTurfs, isSeen));
            }
        }

        return;

        bool IsWall(int x, int y) => _lightWalls.IsOpaque(new(x + LightMargin, y + LightMargin));

        bool IsSeen(Vector2i position) {
            var (x, y) = position;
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
        _lightmapInstance.SetParameter("shadowLight", _shadowLightRenderTarget!.Texture);
        _lightmapInstance.SetParameter("shownCorners", _shownCornersTexture!);
        _lightmapInstance.SetParameter("hasShadows", _lightShadows);
        SetLightmapWeather();
        _lightmapInstance.SetParameter("hasGlow", AnyGlows);
        _lightmapInstance.SetParameter("glow", AnyGlows ? _glowRenderTarget!.Texture : Texture.Black);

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
