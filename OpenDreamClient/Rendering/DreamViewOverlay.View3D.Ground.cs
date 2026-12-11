using OpenDreamShared.Dream;
using Robust.Client.Graphics;
using Robust.Shared.Graphics;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Color = Robust.Shared.Maths.Color;
using ColorMatrix = OpenDreamShared.Dream.ColorMatrix;

namespace OpenDreamClient.Rendering;

/// <summary>
/// What the 3D view adds to the map: fog over what the player can't see (opendream.view3d_fog), and shadows under what
/// stands up (opendream.view3d_shadows).
/// </summary>
/// <remarks>
/// Tiles the player can't see draw nothing, so on their own they're black holes in the ground. Instead fog lies over
/// them, as high as walls: it runs on from the top of the wall in front of a room, and slopes down to the ground where
/// there's no wall, so it hardly hides the floor behind it. It goes on the 3D world plane among what stands up, far to
/// near, and it's lit on the lighting plane, which has no light there otherwise.
/// Floor in the player's line of sight that's too dark to see is dark rather than unknown, so it's only filled in on the
/// ground. So is what's hidden by something that isn't a box, such as smoke or a mech, as fog would stand up behind it.
/// Space stays black, unless it's a gap among tiles the player can't see.
/// </remarks>
internal sealed partial class DreamViewOverlay {
    /// <summary>
    /// What's on a tile, as far as the fog is concerned
    /// </summary>
    private enum View3DCover : byte {
        /// <summary>The player sees it</summary>
        Seen,

        /// <summary>The player sees a box on it, as high as the fog</summary>
        Box,

        /// <summary>Left black: space, or off the map</summary>
        Open,

        /// <summary>Space that hasn't been found to be open yet, see <see cref="CoverSpaceGaps"/></summary>
        Gap,

        /// <summary>Filled in on the ground</summary>
        Dark,

        /// <summary>Fog lying on the ground</summary>
        LowFog,

        Fog
    }

    /// <summary>
    /// Some fog to draw: one tile, or more across the view if they're all level and as dark as it gets
    /// </summary>
    /// <param name="Right">Its first tile's place in <see cref="_cover"/>, to the right</param>
    /// <param name="Ahead">Its place in <see cref="_cover"/>, ahead</param>
    /// <param name="Length">How many tiles to the right it goes</param>
    /// <param name="Depth">As <see cref="RendererMetaData.Depth3D"/></param>
    /// <param name="Lateral">As <see cref="RendererMetaData.Lateral3D"/></param>
    private readonly record struct FogPatch(int Right, int Ahead, int Length, float Depth, float Lateral);

    private enum GroundPass : byte {
        None,
        World,
        Light,
        MouseMap
    }

    /// <summary>
    /// The light of the fog, and of floor that's too dark to see. What the part of a card in front of them gets too, so
    /// it's about what a card next to them would have.
    /// </summary>
    private const float FogLight = 0.3f, DarkLight = 0.08f;

    private static readonly float LinearDarkLight = Color.FromSrgb(Gray(DarkLight)).R;

    /// <summary>
    /// How many tiles into the fog it goes on getting darker
    /// </summary>
    private const int FogFade = 3;

    /// <summary>
    /// How bright fog is at each distance into it, from next to what the player sees. As it shows on the screen.
    /// </summary>
    private static readonly float[] FogBrightness = [0.109f, 0.087f, 0.07f, 0.059f];

    private static readonly Color FogTint = new(0.94f, 0.96f, 1.12f);

    /// <summary>
    /// The color of what's out of sight on the ground: as the fog looks where it meets what's seen
    /// </summary>
    private static readonly Color LitFog = new(FogTint.R * FogBrightness[0], FogTint.G * FogBrightness[0], FogTint.B * FogBrightness[0]);

    private static readonly Color DarkFloor = new(0.011f, 0.011f, 0.0115f);

    /// <summary>
    /// How many tiles the fog's pattern repeats over, and how fast it drifts, in repeats a second
    /// </summary>
    private const float MistSize = 7f, MistDrift = 0.006f;

    /// <summary>
    /// How dark the edge of the floor the player sees gets next to fog, and how dark the middle of a shadow is
    /// </summary>
    private const float FogEdgeAlpha = 0.4f, ShadowAlpha = 0.65f;

    /// <summary>
    /// A card drawn higher than this above its bottom, in tiles, isn't standing on the ground
    /// </summary>
    private const float ShadowMaxRise = 0.35f;

    /// <summary>
    /// A card drawn further than this to a side, in tiles, is on the edge of its tile: a light on a wall, an open firelock
    /// </summary>
    private const float ShadowMaxShift = 0.2f;

    private bool _view3DFog, _view3DShadows;
    private readonly List<string> _view3DOpenTurfs = new();
    private (EntityUid, MapGridComponent)? _view3DGrid;

    /// <summary>
    /// Whether turfs match opendream.view3d_open_turfs, by their appearance
    /// </summary>
    private readonly Dictionary<int, bool> _openTurfs = new();

    // The tiles and their corners, as the camera sees them: index right + ahead * width, the eye's tile in the middle
    private int _coverReach;
    private View3DCover[] _cover = [];
    private bool[] _fogHigh = [], _fogEnds = [];
    private byte[] _fogDepth = [];
    private Color[] _lowFogLight = []; // The light where what hides each tile is
    private Vector2 _coverOrigin; // The near left corner, in map coordinates
    private Vector2i _gridForward, _gridRight;

    /// <summary>
    /// This frame's fog, in the order it's drawn, and floor that's too dark to see
    /// </summary>
    private readonly List<FogPatch> _fog = new(), _lowFog = new(), _darkFloor = new();

    /// <summary>
    /// Indices in <see cref="_cover"/> of floor next to fog
    /// </summary>
    private readonly List<int> _fogEdges = new();

    private readonly Stack<int> _openTiles = new();

    private GroundPass _groundPass;

    /// <summary>
    /// How much the lighting is brightened all over the view, as night vision does, in linear color, see
    /// <see cref="FindVisionLight3D"/>
    /// </summary>
    private Color _visionLight3D;

    private int _nextFog;
    private Texture? _shadowTexture, _mistTexture;

    private void ParseView3DOpenTurfs(string names) {
        _view3DOpenTurfs.Clear();
        _view3DOpenTurfs.AddRange(names.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        _openTurfs.Clear();
    }

    /// <summary>
    /// Lays this frame's fog, once every box the player sees is known and before <see cref="Resolve3D"/>
    /// </summary>
    /// <param name="tiles">The tiles' visibility</param>
    /// <param name="gridUid">The map's grid</param>
    /// <param name="grid">The map's grid</param>
    /// <param name="eyeTile">The tile in the middle of <paramref name="tiles"/></param>
    /// <param name="seesAll">The player sees every turf, or none, so there's nothing to cover</param>
    private void CollectView3DFog(ViewAlgorithm.Tile?[,] tiles, EntityUid gridUid, MapGridComponent grid, TileRef eyeTile,
        bool seesAll) {
        _fog.Clear();
        _lowFog.Clear();
        _darkFloor.Clear();
        _fogEdges.Clear();
        _view3DGrid = (gridUid, grid);
        if (!View3DActive || !_view3DFog || seesAll)
            return;

        _gridForward = _view3DQuarter switch {
            0 => new Vector2i(0, 1),
            1 => new Vector2i(1, 0),
            2 => new Vector2i(0, -1),
            _ => new Vector2i(-1, 0)
        };
        _gridRight = new Vector2i(_gridForward.Y, -_gridForward.X);

        var reach = _tileViewRange.CenterX + 1;
        var width = reach * 2 + 1;
        if (_coverReach != reach) {
            _coverReach = reach;
            _cover = new View3DCover[width * width];
            _lowFogLight = new Color[width * width];
            _fogHigh = new bool[(width + 1) * (width + 1)];
            _fogEnds = new bool[(width + 1) * (width + 1)];
            _fogDepth = new byte[(width + 1) * (width + 1)];
        }

        // Turfs are drawn with their bottom-left corner here, see CollectVisibleSprites()
        var eyeCorner = _mapSystem.GridTileToWorld(gridUid, grid, eyeTile.GridIndices).Position - Vector2.One;
        _coverOrigin = eyeCorner + new Vector2(0.5f) - (Vector2)(_gridForward + _gridRight) * (reach + 0.5f);

        for (var ahead = 0; ahead < width; ahead++) {
            for (var right = 0; right < width; right++)
                _cover[ahead * width + right] = CoverOf(tiles, eyeTile.GridIndices, TileOffset(right, ahead));
        }

        CoverSpaceGaps(width);
        LowerFog(tiles, eyeTile.GridIndices);
        FindFogCorners(width);

        // Far to near, and from the sides to the middle, as World3DOrder
        for (var ahead = width - 1; ahead >= 0; ahead--) {
            for (var right = 0; right < width; right++) {
                var cover = _cover[ahead * width + right];
                if (cover is not (View3DCover.Fog or View3DCover.LowFog or View3DCover.Dark))
                    continue;

                var length = 0;
                while (right + length < width && _cover[ahead * width + right + length] == cover &&
                       (cover != View3DCover.Fog || IsFogLevel(right + length, ahead, width, darkest: true)) &&
                       (cover != View3DCover.LowFog || length == 0) &&
                       IsOnScreen(right + length, ahead)) {
                    if (cover == View3DCover.Fog)
                        _view3DFogTiles.Add(eyeTile.GridIndices + TileOffset(right + length, ahead));
                    length++;
                }

                if (length == 0)
                    continue;

                (cover == View3DCover.Dark ? _darkFloor : cover == View3DCover.LowFog ? _lowFog : _fog).Add(
                    new FogPatch(right, ahead, length, DepthOf(right, ahead), float.MaxValue));
                right += length - 1;
            }

            for (var aside = reach; aside >= 0; aside--) {
                AddTile(reach - aside, ahead);
                if (aside != 0)
                    AddTile(reach + aside, ahead);
            }
        }

        return;

        void AddTile(int right, int ahead) {
            var index = ahead * width + right;

            switch (_cover[index]) {
                case View3DCover.Seen:
                    if ((EdgeOf(right, ahead, width) || EdgeOf(right + 1, ahead, width) || EdgeOf(right, ahead + 1, width) ||
                         EdgeOf(right + 1, ahead + 1, width)) && IsOnScreen(right, ahead))
                        _fogEdges.Add(index);
                    break;
                case View3DCover.Fog when !IsFogLevel(right, ahead, width, darkest: true) && IsOnScreen(right, ahead):
                    // Level fog hides the sides of what's next to it, like a box
                    if (IsFogLevel(right, ahead, width, darkest: false))
                        _view3DFogTiles.Add(eyeTile.GridIndices + TileOffset(right, ahead));

                    _fog.Add(new FogPatch(right, ahead, 1, DepthOf(right, ahead), LateralOf(right, ahead)));
                    break;
            }
        }

        float LateralOf(int right, int ahead) {
            var center = CornerAt(right, ahead) + (Vector2)(_gridForward + _gridRight) * 0.5f;

            return MathF.Abs(Vector2.Dot(center - _camTarget, _camRight));
        }

        float DepthOf(int right, int ahead) {
            return Vector2.Dot(CornerAt(right, ahead) + (Vector2)(_gridForward + _gridRight) * 0.5f, _camForward);
        }
    }

    /// <summary>
    /// Whether any fog on a tile may show: many more tiles are worked out than the camera sees
    /// </summary>
    private bool IsOnScreen(int right, int ahead) {
        var center = CornerAt(right, ahead) + (Vector2)(_gridForward + _gridRight) * 0.5f;
        if (!Project3D(new Vector3(center, _view3DWallHeight / 2), out var shown, out var scale))
            return false;

        var margin = scale * (1f + _view3DWallHeight / 2);
        return MathF.Abs(shown.X - _camScreen.X) <= _camWorldAABB.Width / 2 + margin &&
               MathF.Abs(shown.Y - _camScreen.Y) <= _camWorldAABB.Height / 2 + margin;
    }

    private Vector2i TileOffset(int right, int ahead) {
        return _gridForward * (ahead - _coverReach) + _gridRight * (right - _coverReach);
    }

    /// <summary>
    /// Where a corner of the tiles in <see cref="_cover"/> is, in map coordinates
    /// </summary>
    private Vector2 CornerAt(int right, int ahead) {
        return _coverOrigin + _gridRight * right + _gridForward * ahead;
    }

    private View3DCover CoverOf(ViewAlgorithm.Tile?[,] tiles, Vector2i eyeTile, Vector2i offset) {
        var index = offset + _tileViewRange.Center + Vector2i.One;
        if (index.X < 0 || index.Y < 0 || index.X >= tiles.GetLength(0) || index.Y >= tiles.GetLength(1) ||
            tiles[index.X, index.Y] is not { } tile)
            return View3DCover.Open;

        if (IsTileDrawn(tile))
            return _view3DBoxTiles.Contains(eyeTile + offset) ? View3DCover.Box : View3DCover.Seen;
        if (tile.Opaque)
            return View3DCover.Fog;
        if (IsOpenTurf(eyeTile + offset))
            return View3DCover.Open;

        var inSight = _sight3DActive
            ? _sightLines[offset] != SightLines.Sight.Hidden
            : (tile.Visibility & ViewAlgorithm.VisibilityFlags.LineOfSight) != 0;
        return inSight ? View3DCover.Dark : View3DCover.Fog;
    }

    /// <summary>
    /// Whether opendream.view3d_open_turfs names the turf on a tile
    /// </summary>
    private bool IsOpenTurf(Vector2i tile) {
        if (_view3DOpenTurfs.Count == 0 || _view3DGrid is not var (gridUid, grid))
            return false;

        var turfId = _mapSystem.GetTileRef(gridUid, grid, tile).Tile.TypeId;
        if (_openTurfs.TryGetValue(turfId, out var open))
            return open;
        if (_appearanceSystem.GetTurfIcon((uint)turfId).Appearance is not { } appearance) // Not loaded yet
            return false;

        foreach (var name in _view3DOpenTurfs)
            open |= appearance.Name.Contains(name, StringComparison.OrdinalIgnoreCase);

        _openTurfs.Add(turfId, open);
        return open;
    }

    /// <summary>
    /// Puts fog over space that doesn't reach anything the player sees, or the edge of the tiles
    /// </summary>
    private void CoverSpaceGaps(int width) {
        _openTiles.Clear();
        for (var index = 0; index < _cover.Length; index++) {
            if (_cover[index] != View3DCover.Open)
                continue;

            int right = index % width, ahead = index / width;
            var reached = right == 0 || ahead == 0 || right == width - 1 || ahead == width - 1 ||
                          _cover[index - 1] is View3DCover.Seen or View3DCover.Box ||
                          _cover[index + 1] is View3DCover.Seen or View3DCover.Box ||
                          _cover[index - width] is View3DCover.Seen or View3DCover.Box ||
                          _cover[index + width] is View3DCover.Seen or View3DCover.Box;
            if (reached)
                _openTiles.Push(index);
            else
                _cover[index] = View3DCover.Gap;
        }

        while (_openTiles.TryPop(out var index)) {
            int right = index % width, ahead = index / width;

            if (right > 0)
                Open(index - 1);
            if (right < width - 1)
                Open(index + 1);
            if (ahead > 0)
                Open(index - width);
            if (ahead < width - 1)
                Open(index + width);
        }

        for (var index = 0; index < _cover.Length; index++) {
            if (_cover[index] == View3DCover.Gap)
                _cover[index] = View3DCover.Fog;
        }

        return;

        void Open(int index) {
            if (_cover[index] != View3DCover.Gap)
                return;

            _cover[index] = View3DCover.Open;
            _openTiles.Push(index);
        }
    }

    /// <summary>
    /// What covers the tile this far from the eye's, if there's any fog
    /// </summary>
    private View3DCover CoverAt(Vector2i offset) {
        if (_fog.Count == 0 && _darkFloor.Count == 0)
            return View3DCover.Seen;

        var right = offset.X * _gridRight.X + offset.Y * _gridRight.Y + _coverReach;
        var ahead = offset.X * _gridForward.X + offset.Y * _gridForward.Y + _coverReach;
        var width = _coverReach * 2 + 1;

        return right >= 0 && ahead >= 0 && right < width && ahead < width ? _cover[ahead * width + right] : View3DCover.Seen;
    }

    /// <summary>
    /// Lays the fog on the ground where what's first in the way from the eye isn't a box, but a mech or smoke
    /// </summary>
    private void LowerFog(ViewAlgorithm.Tile?[,] tiles, Vector2i eyeTile) {
        var any = false;
        foreach (var tile in _view3DOpaqueCardTiles)
            any |= HidesFromBehind(tile);
        if (!any)
            return;

        for (var index = 0; index < _cover.Length; index++) {
            if (_cover[index] != View3DCover.Fog)
                continue;

            var width = _coverReach * 2 + 1;
            var offset = TileOffset(index % width, index / width);
            var steps = Math.Max(Math.Abs(offset.X), Math.Abs(offset.Y));
            for (var step = 1; step < steps; step++) {
                var between = new Vector2i((int)MathF.Round(offset.X * step / (float)steps), (int)MathF.Round(offset.Y * step / (float)steps));
                var tile = between + _tileViewRange.Center + Vector2i.One;
                if (tile.X < 0 || tile.Y < 0 || tile.X >= tiles.GetLength(0) || tile.Y >= tiles.GetLength(1) ||
                    tiles[tile.X, tile.Y] is not { Opaque: true })
                    continue;

                if (HidesFromBehind(eyeTile + between)) {
                    _cover[index] = View3DCover.LowFog;
                    _lowFogLight[index] = LightAt(eyeTile + between) ?? Gray(FogLight);
                }

                break;
            }
        }

        return;

        bool HidesFromBehind(Vector2i tile) {
            return _view3DOpaqueCardTiles.Contains(tile) && !_view3DCurtainTiles.Contains(tile) && !_view3DBoxTiles.Contains(tile);
        }
    }

    /// <summary>
    /// About what light is on a tile, from its lighting sprite if it has one. Games light tiles smoothly with a color
    /// matrix whose rows are the light at their corners.
    /// </summary>
    private Color? LightAt(Vector2i tile) {
        if (!_view3DLitTiles.TryGetValue(tile, out var sprite))
            return null;

        Color light;
        if (sprite.ShowsLightmap) {
            light = LightmapAt(tile);
        } else {
            var matrix = sprite.ColorMatrixToApply;
            light = matrix.Equals(ColorMatrix.Identity)
                ? sprite.ColorToApply
                : new Color(
                    (matrix.c11 + matrix.c21 + matrix.c31 + matrix.c41) / 4,
                    (matrix.c12 + matrix.c22 + matrix.c32 + matrix.c42) / 4,
                    (matrix.c13 + matrix.c23 + matrix.c33 + matrix.c43) / 4);
        }

        return new Color(Math.Clamp(light.R, DarkLight, 1), Math.Clamp(light.G, DarkLight, 1), Math.Clamp(light.B, DarkLight, 1));
    }

    private static Color Gray(float brightness) {
        return new Color(brightness, brightness, brightness);
    }

    /// <summary>
    /// Works out how high the fog is at each corner of the tiles, how far into the fog it is, and whether the fog ends in
    /// space there, where it fades to black
    /// </summary>
    private void FindFogCorners(int width) {
        var corners = width + 1;

        for (var ahead = 0; ahead < corners; ahead++) {
            for (var right = 0; right < corners; right++) {
                bool high = true, inside = true, ends = false;
                for (var i = 0; i < 4; i++) {
                    var cover = CoverAt(right - (i & 1), ahead - (i >> 1), width);

                    high &= cover is View3DCover.Fog or View3DCover.Box;
                    inside &= cover is View3DCover.Fog or View3DCover.LowFog;
                    ends |= cover == View3DCover.Open;
                }

                _fogEnds[ahead * corners + right] = ends;
                _fogHigh[ahead * corners + right] = high;
                _fogDepth[ahead * corners + right] = inside ? (byte)FogFade : (byte)0;
            }
        }

        // Each corner is one further in than the nearest of those around it: first from those before it, then those after
        for (var i = 0; i < _fogDepth.Length; i++)
            Deepen(i, -1);
        for (var i = _fogDepth.Length - 1; i >= 0; i--)
            Deepen(i, 1);

        return;

        void Deepen(int index, int step) {
            var right = index % corners;
            var ahead = index / corners;
            var depth = _fogDepth[index];

            for (var i = -1; i <= 1 && depth > 1; i++)
                depth = Math.Min(depth, DepthAt(right + i, ahead + step));

            _fogDepth[index] = Math.Min(depth, DepthAt(right + step, ahead));
        }

        byte DepthAt(int right, int ahead) {
            return right < 0 || ahead < 0 || right >= corners || ahead >= corners
                ? (byte)FogFade
                : (byte)(_fogDepth[ahead * corners + right] + 1);
        }
    }

    /// <summary>
    /// Past the edge of what's worked out, there's more fog
    /// </summary>
    private View3DCover CoverAt(int right, int ahead, int width) {
        return right < 0 || ahead < 0 || right >= width || ahead >= width ? View3DCover.Fog : _cover[ahead * width + right];
    }

    private bool IsFogLevel(int right, int ahead, int width, bool darkest) {
        if (_cover[ahead * width + right] != View3DCover.Fog)
            return false;

        for (var i = 0; i < 4; i++) {
            var corner = (ahead + (i >> 1)) * (width + 1) + right + (i & 1);

            if (!_fogHigh[corner] || (darkest && _fogDepth[corner] < FogFade))
                return false;
        }

        return true;
    }

    /// <summary>
    /// Whether fog on the next tile is as high as a wall all along the edge between the two, so it covers the whole side of
    /// a box there, even if it comes down further out
    /// </summary>
    private bool IsFogAgainst3D(Vector2i tile, Vector2i next) {
        if (_fog.Count == 0)
            return false;

        var width = _coverReach * 2 + 1;
        var offset = next - _view3DEyeTile;
        var right = offset.X * _gridRight.X + offset.Y * _gridRight.Y + _coverReach;
        var ahead = offset.X * _gridForward.X + offset.Y * _gridForward.Y + _coverReach;
        if (right < 0 || ahead < 0 || right >= width || ahead >= width || _cover[ahead * width + right] != View3DCover.Fog)
            return false;

        var step = tile - next;
        var stepRight = step.X * _gridRight.X + step.Y * _gridRight.Y;
        var stepAhead = step.X * _gridForward.X + step.Y * _gridForward.Y;
        var first = (ahead + Math.Max(stepAhead, 0)) * (width + 1) + right + Math.Max(stepRight, 0);

        return _fogHigh[first] && _fogHigh[first + (stepRight == 0 ? 1 : width + 1)];
    }

    /// <summary>
    /// Whether fog comes down to a corner of what the player sees, rather than meeting it behind a wall
    /// </summary>
    private bool EdgeOf(int right, int ahead, int width) {
        bool fog = false, seen = false;
        var boxes = 0;

        for (var i = 0; i < 4; i++) {
            var cover = CoverAt(right - (i & 1), ahead - (i >> 1), width);

            fog |= cover is View3DCover.Fog or View3DCover.LowFog;
            seen |= cover == View3DCover.Seen;
            if (cover == View3DCover.Box)
                boxes++;
        }

        return fog && seen && boxes < 2;
    }

    /// <summary>
    /// Works out the shadow of a card, from the direction of its icon state that faces the camera
    /// </summary>
    /// <param name="atom">The map atom's own sprite</param>
    /// <param name="hasOverlays">It's drawn with other sprites, so it may be empty itself, like a mob made of overlays</param>
    private void SetupShadow3D(RendererMetaData atom, bool hasOverlays) {
        if (!_view3DShadows || atom.AlphaToApply * atom.ColorToApply.A < 0.5f)
            return;

        if (atom.MainIcon is not { DMI: { } dmi } icon ||
            dmi.GetFootPixels(icon.IconState, View3DTurn.TurnDirection(icon.Direction, -_view3DQuarter)) is not { } foot) {
            atom.ShadowWidth3D = hasOverlays ? 0.8f : 0f;
            return;
        }

        // Something as wide as its tile joins up with the next one, such as a counter, and separate shadows would show
        // the joins
        var rise = (dmi.IconSize.Y - foot.Bottom) / (float)IconSize;
        var shift = (foot.Left + foot.Right - dmi.IconSize.X) / 2f / IconSize;
        if (rise > ShadowMaxRise || MathF.Abs(shift) > ShadowMaxShift || foot.Width >= dmi.IconSize.X - 1)
            return;

        // Wider than its feet, or it'd hide most of its shadow
        atom.ShadowWidth3D = Math.Clamp((foot.Width * 1.2f + IconSize * 0.3f) / IconSize, 0.4f, 2f);
        atom.ShadowFoot3D = new Vector2(shift, rise);
    }

    /// <summary>
    /// Draws what the 3D view puts under a plane's sprites. The fog among them comes from <see cref="DrawFogBehind"/>.
    /// </summary>
    /// <param name="handle">Draws onto the plane's render target</param>
    /// <param name="renderTargetSize">The render target's size, in icon pixels</param>
    /// <param name="plane">The plane</param>
    public void BeginGround3D(DrawingHandleWorld handle, Vector2i renderTargetSize, DreamPlane plane) {
        _groundPass = GroundPass.None;
        _nextFog = 0;
        _drawingMouseMap3D = false;
        if (!View3DActive)
            return;

        if (plane == _world3DPlane)
            _groundPass = GroundPass.World;
        else if (_view3DLightingPlane != int.MaxValue && Planes.GetValueOrDefault(_view3DLightingPlane) == plane)
            _groundPass = GroundPass.Light;
        else
            return;

        if (_groundPass == GroundPass.World)
            _visionLight3D = FindVisionLight3D();
        else
            CollectStandingLight3D();

        var width = _coverReach * 2 + 1;
        foreach (var patch in _darkFloor) {
            SetGroundQuad(patch.Right, patch.Ahead, patch.Length);
            QueuePlain(handle, _groundPass == GroundPass.Light ? Gray(DarkLight) : Unlit(DarkFloor, Gray(DarkLight)), renderTargetSize);
        }

        // Where fog slopes down away from the camera, the ground under it shows beyond it
        foreach (var patch in _fog) {
            if (patch.Length == 1 && !IsFogLevel(patch.Right, patch.Ahead, width, darkest: false))
                QueueFog(handle, patch, 0, renderTargetSize);
        }

        // Lit like the floor around it, or there'd be a dark patch on the smoke in front of it
        _mistTexture ??= CreateMistTexture();
        foreach (var patch in _lowFog) {
            SetGroundQuad(patch.Right, patch.Ahead, patch.Length);
            var light = _lowFogLight[patch.Ahead * width + patch.Right];
            if (_groundPass == GroundPass.Light) {
                QueuePlain(handle, light, renderTargetSize);
                continue;
            }

            var nearLeft = patch.Ahead * (width + 1) + patch.Right;
            _quadColors[0] = FogColor(nearLeft, light);
            _quadColors[1] = FogColor(nearLeft + 1, light);
            _quadColors[2] = FogColor(nearLeft + width + 2, light);
            _quadColors[3] = FogColor(nearLeft + width + 1, light);
            QueueQuad3D(handle, _mistTexture, null, _quadColors, _quadWorld, _quadFaceUV, renderTargetSize);
        }

        if (_groundPass != GroundPass.World)
            return;

        foreach (var index in _fogEdges) {
            int right = index % width, ahead = index / width;
            SetGroundQuad(right, ahead, 1);
            _quadColors[0] = Color.Black.WithAlpha(EdgeOf(right, ahead, width) ? FogEdgeAlpha : 0);
            _quadColors[1] = Color.Black.WithAlpha(EdgeOf(right + 1, ahead, width) ? FogEdgeAlpha : 0);
            _quadColors[2] = Color.Black.WithAlpha(EdgeOf(right + 1, ahead + 1, width) ? FogEdgeAlpha : 0);
            _quadColors[3] = Color.Black.WithAlpha(EdgeOf(right, ahead + 1, width) ? FogEdgeAlpha : 0);
            QueueCreased(handle, Texture.White, _quadColors[0].A, _quadColors[1].A, _quadColors[2].A, _quadColors[3].A, renderTargetSize);
        }

        QueueShade3D(handle, renderTargetSize);
        if (!_view3DShadows)
            return;

        foreach (var sprite in plane.Sprites) {
            // What hangs on a box, or is on a box's tile or on a table, doesn't stand on the ground
            if (sprite is { ShadowWidth3D: > 0, Kind3D: View3DKind.Upright, Lift3D: 0 } &&
                !_view3DBoxTiles.Contains(sprite.AtomTile))
                QueueShadow(handle, sprite, renderTargetSize);
        }
    }

    /// <summary>
    /// Starts a plane's mouse map, where the fog and ground that's out of sight stop clicks on what they hide
    /// </summary>
    public void BeginMouseMap3D(DrawingHandleWorld handle, Vector2i renderTargetSize, DreamPlane plane) {
        _groundPass = GroundPass.None;
        _nextFog = 0;
        _drawingMouseMap3D = true;
        if (!View3DActive || plane != _world3DPlane)
            return;

        _groundPass = GroundPass.MouseMap;
        BlockShadeClicks3D(handle, renderTargetSize);
    }

    /// <summary>
    /// The light added by screen objects covering the whole view on the lighting plane, in linear color. The fog isn't any
    /// easier to see through with night vision, so it has to look the same.
    /// </summary>
    private Color FindVisionLight3D() {
        float r = 0, g = 0, b = 0;
        if (_view3DLightingPlane != int.MaxValue && Planes.TryGetValue(_view3DLightingPlane, out var lighting)) {
            foreach (var sprite in lighting.Sprites) {
                if (!sprite.IsScreen || sprite.BlendMode != BlendMode.Add || sprite.MainIcon?.DMI is not { } dmi ||
                    !CoversView(sprite, dmi))
                    continue;

                var strength = sprite.AlphaToApply * sprite.ColorToApply.A;
                var color = Color.FromSrgb(sprite.ColorToApply);
                r += color.R * strength;
                g += color.G * strength;
                b += color.B * strength;
            }
        }

        return new Color(r, g, b);
    }

    /// <summary>
    /// Draws the fog that goes behind a sprite, before it's drawn
    /// </summary>
    public void DrawFogBehind(DrawingHandleWorld handle, Vector2i renderTargetSize, RendererMetaData sprite) {
        // On the lighting plane, the lighting that lies flat comes first
        if (_groundPass == GroundPass.None || sprite is { Sort3D: false, IsScreen: false, Seen3D: View3DSeen.Normally })
            return;

        while (_groundPass == GroundPass.Light && _nextStanding < _standing.Count) {
            var (standing, light) = _standing[_nextStanding];
            if (!sprite.IsScreen && World3DOrder(standing, sprite) > 0)
                break;

            DrawFogUpTo(handle, renderTargetSize, standing);
            DrawStandingLight3D(handle, standing, light, renderTargetSize);
            _nextStanding++;
        }

        DrawFogUpTo(handle, renderTargetSize, sprite);
    }

    private void DrawFogUpTo(DrawingHandleWorld handle, Vector2i renderTargetSize, RendererMetaData sprite) {
        if (_nextFog >= _fog.Count)
            return;

        FlushRelief3D(handle);
        FlushHeld3D(handle, sprite);
        while (_nextFog < _fog.Count) {
            var patch = _fog[_nextFog];
            if (!sprite.IsScreen && (patch.Depth < sprite.Depth3D - 0.01f ||
                                     (patch.Depth < sprite.Depth3D + 0.01f && patch.Lateral < sprite.Lateral3D)))
                return;

            QueueFog(handle, patch, _view3DWallHeight, renderTargetSize);
            _nextFog++;
        }
    }

    /// <summary>
    /// Draws the rest of the fog on a plane or its mouse map, after its sprites
    /// </summary>
    public void EndGround3D(DrawingHandleWorld handle, Vector2i renderTargetSize) {
        while (_groundPass == GroundPass.Light && _nextStanding < _standing.Count) {
            var (standing, light) = _standing[_nextStanding++];

            DrawFogUpTo(handle, renderTargetSize, standing);
            DrawStandingLight3D(handle, standing, light, renderTargetSize);
        }

        FlushRelief3D(handle);
        FlushHeld3D(handle);
        if (_groundPass == GroundPass.None)
            return;

        while (_nextFog < _fog.Count)
            QueueFog(handle, _fog[_nextFog++], _view3DWallHeight, renderTargetSize);
        _groundPass = GroundPass.None;
    }

    /// <param name="handle">Draws onto the plane's render target</param>
    /// <param name="patch">The fog</param>
    /// <param name="height">How high it is where it doesn't come down to something seen</param>
    /// <param name="renderTargetSize">The render target's size, in icon pixels</param>
    private void QueueFog(DrawingHandleWorld handle, FogPatch patch, float height, Vector2i renderTargetSize) {
        var corners = _coverReach * 2 + 2;

        SetGroundQuad(patch.Right, patch.Ahead, patch.Length);
        var nearLeft = patch.Ahead * corners + patch.Right;
        var farLeft = nearLeft + corners;
        SetFogCorner(0, nearLeft, height);
        SetFogCorner(1, nearLeft + patch.Length, height);
        SetFogCorner(2, farLeft + patch.Length, height);
        SetFogCorner(3, farLeft, height);

        // All of them split the same way, or a part of it would only be in one of them
        Texture texture;
        ShaderInstance? shader = null;
        if (_groundPass == GroundPass.Light) {
            texture = Texture.White;
            Array.Fill(_quadColors, Gray(FogLight));
        } else if (_groundPass == GroundPass.MouseMap) {
            texture = Texture.White;
            shader = BlockColorInstance;
            Array.Fill(_quadColors, Color.Black);
        } else {
            texture = _mistTexture ??= CreateMistTexture();
        }

        QueueCreased(handle, texture, _quadWorld[0].Z, _quadWorld[1].Z, _quadWorld[2].Z, _quadWorld[3].Z, renderTargetSize, shader);
    }

    private void SetFogCorner(int corner, int index, float height) {
        if (_fogHigh[index])
            _quadWorld[corner].Z = height;
        _quadColors[corner] = FogColor(index, Gray(FogLight));
    }

    /// <summary>
    /// The color to draw fog in at a corner of the tiles, in some light
    /// </summary>
    private Color FogColor(int index, Color light) {
        var brightness = _fogEnds[index] ? 0 : FogBrightness[Math.Min(_fogDepth[index], FogBrightness.Length - 1)];

        return Unlit(new Color(FogTint.R * brightness, FogTint.G * brightness, FogTint.B * brightness), light);
    }

    /// <summary>
    /// The color to draw something in for it to look like this once it's lit
    /// </summary>
    private Color Unlit(Color shown, Color light) {
        // Planes are lit and blended in linear color
        var linear = Color.FromSrgb(shown);
        var linearLight = Color.FromSrgb(light);

        return Color.ToSrgb(new Color(
            Divide(linear.R, linearLight.R + _visionLight3D.R),
            Divide(linear.G, linearLight.G + _visionLight3D.G),
            Divide(linear.B, linearLight.B + _visionLight3D.B)));

        static float Divide(float value, float by) => Math.Min(1, value / Math.Clamp(by, LinearDarkLight, 1));
    }

    /// <summary>
    /// Sets the quad's corners to those of a tile on the ground, or several across the view: near left, near right, far
    /// right and far left. Its texture coordinates are the fog's pattern.
    /// </summary>
    private void SetGroundQuad(int right, int ahead, int length) {
        SetCorner(0, right, ahead);
        SetCorner(1, right + length, ahead);
        SetCorner(2, right + length, ahead + 1);
        SetCorner(3, right, ahead + 1);
        return;

        void SetCorner(int corner, int cornerRight, int cornerAhead) {
            var position = CornerAt(cornerRight, cornerAhead);

            _quadWorld[corner] = new Vector3(position, 0);
            _quadFaceUV[corner] = MistUV(position);
        }
    }

    /// <summary>
    /// The point of the fog's pattern over a point of the map
    /// </summary>
    private Vector2 MistUV(Vector2 position) {
        var drift = (float)(_gameTiming.RealTime.TotalSeconds * MistDrift % 1);

        return position / MistSize + new Vector2(drift, drift * 0.6f);
    }

    private void QueuePlain(DrawingHandleWorld handle, Color color, Vector2i renderTargetSize, ShaderInstance? shader = null) {
        var white = GetSourceTexture(Texture.White, out var uv);

        Array.Fill(_quadFaceUV, uv.Center);
        QueueQuad3D(handle, white, shader, color, _quadWorld, _quadFaceUV, renderTargetSize);
    }

    /// <summary>
    /// Queues a quad whose corners differ in some value, such as height, split so the corner that differs from the
    /// others has a triangle to itself
    /// </summary>
    private void QueueCreased(DrawingHandleWorld handle, Texture texture, float value0, float value1, float value2,
        float value3, Vector2i renderTargetSize, ShaderInstance? shader = null) {
        var source = texture;
        if (texture != _mistTexture) {
            source = GetSourceTexture(texture, out var uv);
            Array.Fill(_quadFaceUV, uv.Center);
        }

        // QueueQuad3D() splits from corner 0 to 2
        if (MathF.Abs(value0 - value2) > MathF.Abs(value1 - value3)) {
            (_quadWorld[0], _quadWorld[1], _quadWorld[2], _quadWorld[3]) = (_quadWorld[1], _quadWorld[2], _quadWorld[3], _quadWorld[0]);
            (_quadFaceUV[0], _quadFaceUV[1], _quadFaceUV[2], _quadFaceUV[3]) = (_quadFaceUV[1], _quadFaceUV[2], _quadFaceUV[3], _quadFaceUV[0]);
            (_quadColors[0], _quadColors[1], _quadColors[2], _quadColors[3]) = (_quadColors[1], _quadColors[2], _quadColors[3], _quadColors[0]);
        }

        QueueQuad3D(handle, source, shader, _quadColors, _quadWorld, _quadFaceUV, renderTargetSize);
    }

    private void QueueShadow(DrawingHandleWorld handle, RendererMetaData sprite, Vector2i renderTargetSize) {
        _shadowTexture ??= CreateShadowTexture();

        // Under its feet as drawn, which show further away on the ground than the bottom of the card does
        var ground = sprite.Ground3D + _camRight * sprite.ShadowFoot3D.X;
        var rise = sprite.ShadowFoot3D.Y;
        ground += (ground - new Vector2(_camPos.X, _camPos.Y)) * (rise / Math.Max(0.1f, _camPos.Z - rise));

        var right = _camRight * (sprite.ShadowWidth3D / 2);
        var ahead = _camForward * (sprite.ShadowWidth3D * 0.35f);
        _quadWorld[0] = new Vector3(ground - right - ahead, 0);
        _quadWorld[1] = new Vector3(ground + right - ahead, 0);
        _quadWorld[2] = new Vector3(ground + right + ahead, 0);
        _quadWorld[3] = new Vector3(ground - right + ahead, 0);
        _quadFaceUV[0] = Vector2.Zero;
        _quadFaceUV[1] = Vector2.UnitX;
        _quadFaceUV[2] = Vector2.One;
        _quadFaceUV[3] = Vector2.UnitY;
        QueueQuad3D(handle, _shadowTexture, null, Color.White.WithAlpha(ShadowAlpha), _quadWorld, _quadFaceUV, renderTargetSize);
    }

    /// <summary>
    /// A black disc, fading out towards its edge
    /// </summary>
    private Texture CreateShadowTexture() {
        const int size = 64;
        using var image = new Image<Rgba32>(size, size);

        for (var y = 0; y < size; y++) {
            for (var x = 0; x < size; x++) {
                var offset = new Vector2(x + 0.5f, y + 0.5f) / (size / 2f) - Vector2.One;
                var alpha = Math.Clamp((1f - offset.Length()) * 1.6f, 0f, 1f);

                image[x, y] = new Rgba32(0, 0, 0, (byte)(alpha * alpha * (3 - 2 * alpha) * 255));
            }
        }

        return _clyde.LoadTextureFromImage(image, "3D View Shadow", SmoothTexture(TextureWrapMode.None));
    }

    /// <summary>
    /// Soft grey clouds that tile, for the fog
    /// </summary>
    private Texture CreateMistTexture() {
        const int size = 128;
        using var image = new Image<Rgba32>(size, size);
        var random = new Random(3);
        var octaves = new[] { MakeGrid(4), MakeGrid(8), MakeGrid(16) };

        for (var y = 0; y < size; y++) {
            for (var x = 0; x < size; x++) {
                var value = 0f;
                var weight = 0.5f;
                foreach (var grid in octaves) {
                    value += Sample(grid, (float)x / size, (float)y / size) * weight;
                    weight /= 2;
                }

                var grey = (byte)((0.6f + 0.4f * Math.Clamp(value / 0.875f, 0f, 1f)) * 255);
                image[x, y] = new Rgba32(grey, grey, grey, 255);
            }
        }

        return _clyde.LoadTextureFromImage(image, "3D View Fog", SmoothTexture(TextureWrapMode.Repeat));

        float[,] MakeGrid(int cells) {
            var grid = new float[cells, cells];
            for (var i = 0; i < cells; i++) {
                for (var j = 0; j < cells; j++)
                    grid[i, j] = random.NextSingle();
            }

            return grid;
        }

        static float Sample(float[,] grid, float u, float v) {
            var cells = grid.GetLength(0);
            int x = (int)(u * cells), y = (int)(v * cells);
            float fx = u * cells - x, fy = v * cells - y;
            fx = fx * fx * (3 - 2 * fx);
            fy = fy * fy * (3 - 2 * fy);

            var near = MathHelper.Lerp(grid[x, y], grid[(x + 1) % cells, y], fx);
            var far = MathHelper.Lerp(grid[x, (y + 1) % cells], grid[(x + 1) % cells, (y + 1) % cells], fx);
            return MathHelper.Lerp(near, far, fy);
        }
    }

    private static TextureLoadParameters SmoothTexture(TextureWrapMode wrap) {
        var parameters = TextureLoadParameters.Default;

        parameters.SampleParameters = new TextureSampleParameters { Filter = true, WrapMode = wrap };
        return parameters;
    }
}
