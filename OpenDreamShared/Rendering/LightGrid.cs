using System;
using System.Numerics;
using JetBrains.Annotations;
using OpenDreamShared.Dream;
using Robust.Shared.Maths;

namespace OpenDreamShared.Rendering;

/// <summary>
/// Which tiles stop light, and what that does to it (the lights made with opendream_light()): how far a light reaches each
/// way, and how light spreads by bouncing off floors and walls. Tile (x, y) of the grid covers x to x+1 and y to y+1.
/// </summary>
/// <remarks>
/// Clients draw the light with this, and the server works out how bright a tile is for DM code with it, so both agree.
/// </remarks>
public sealed class LightGrid {
    /// <summary>
    /// How many directions the shadows of each light are worked out in
    /// </summary>
    public const int Directions = 2048;

    /// <summary>
    /// The furthest a light reaches, in tiles. Lights with a bigger range are cut down to this.
    /// </summary>
    public const int MaxRange = 16;

    /// <summary>
    /// How far from a tile the light that bounces onto it is worked out from, in tiles. Little of it gets any further.
    /// </summary>
    public const int BounceMargin = 12;

    /// <summary>
    /// The invisibility of the lighting in vgstation13. A movable harder to see than this doesn't stop light.
    /// </summary>
    public const int SeeInvisibility = 20;

    /// <summary>
    /// How much of the color of a floor gets into the light it reflects
    /// </summary>
    private const float FloorTintAmount = 0.7f;

    /// <summary>
    /// How much bounced light is left after each tile it spreads over. More gets it further past doorways.
    /// </summary>
    private const float BounceKept = 0.95f;

    /// <summary>
    /// How many times all tiles are gone over to find the light on them. Enough to be within about 0.005 of where it ends up.
    /// </summary>
    private const int BounceSteps = 14;

    /// <summary>
    /// How far past what its neighbors ask for a tile is moved each time, which gets there in far fewer steps
    /// </summary>
    private const float BounceOvershoot = 1.4f;

    /// <summary>
    /// How much of the light on a tile comes from the one at each of its sides
    /// </summary>
    private const float FromSide = 0.15f;

    /// <summary>
    /// How much of the light on a tile comes from the one at each of its corners
    /// </summary>
    private const float FromCorner = 0.05f;

    /// <summary>
    /// More direct light than this doesn't make for any more bounced light
    /// </summary>
    private const float BounceMaxLight = 1.5f;

    /// <summary>
    /// A tile with at least this much light on it can be seen in the dark. Less is as good as black, so the edge of what's
    /// seen doesn't show.
    /// </summary>
    private const float SeenLight = 0.01f;

    /// <summary>
    /// What vgstation13 rounds the light on the corners of tiles to in BYOND (LIGHTING_ROUND_VALUE)
    /// </summary>
    private const float ShownStep = 1 / 64f;

    /// <summary>
    /// vgstation13 takes a corner with less light than this in every color to have none in BYOND (LIGHTING_SOFT_THRESHOLD)
    /// </summary>
    private const float LeastShown = 0.005f;

    private static readonly Vector2[] Rays = CreateRays();

    /// <summary>
    /// The tiles around one that light gets to it from
    /// </summary>
    [Flags]
    private enum Neighbors : byte {
        None = 0,
        West = 1,
        East = 2,
        South = 4,
        North = 8,
        SouthWest = 16,
        SouthEast = 32,
        NorthWest = 64,
        NorthEast = 128,

        Sides = West | East | South | North,
        Corners = SouthWest | SouthEast | NorthWest | NorthEast
    }

    /// <summary>
    /// Whether this is all of the map, so there are no tiles outside it, and no light gets around a wall there. Otherwise
    /// they're clear.
    /// </summary>
    public bool IsWholeMap { get; init; }

    public int Width { get; private set; }
    public int Height { get; private set; }

    private bool[] _opaque = [];
    private bool[] _lastOpaque = [];
    private bool[] _missing = [];
    private Vector3[] _leaving = [];
    private Vector3[] _source = [];
    private Neighbors[] _neighbors = [];

    /// <summary>
    /// The tiles around a light for <see cref="FindInView"/>, kept to be used again
    /// </summary>
    private ViewAlgorithm.Tile[,] _view = new ViewAlgorithm.Tile[0, 0];

    /// <summary>
    /// Makes every tile clear, to find the walls again
    /// </summary>
    /// <param name="missing">
    /// Every tile is outside the map until <see cref="SetOpaque"/> is called for it. There's nothing there for light to get
    /// around a wall by.
    /// </param>
    public void Begin(int width, int height, bool missing = false) {
        Width = width;
        Height = height;
        if (_opaque.Length != width * height) {
            _opaque = new bool[width * height];
            _lastOpaque = new bool[width * height];
            _missing = new bool[width * height];
        }

        (_opaque, _lastOpaque) = (_lastOpaque, _opaque);
        Array.Fill(_opaque, missing);
        Array.Fill(_missing, missing);
    }

    /// <returns>Whether any walls have changed since they were last found</returns>
    public bool End() {
        return !_opaque.AsSpan().SequenceEqual(_lastOpaque);
    }

    public void SetOpaque(Vector2i tile, bool opaque = true) {
        if (!Contains(tile))
            return;

        _opaque[tile.Y * Width + tile.X] = opaque;
        _missing[tile.Y * Width + tile.X] = false;
    }

    /// <summary>
    /// For tiles outside the grid, see <see cref="IsWholeMap"/>
    /// </summary>
    public bool IsOpaque(Vector2i tile) {
        return Contains(tile) ? _opaque[tile.Y * Width + tile.X] : IsWholeMap;
    }

    public bool Contains(Vector2i tile) {
        return tile is { X: >= 0, Y: >= 0 } && tile.X < Width && tile.Y < Height;
    }

    /// <summary>
    /// The same number for the same walls around a light, to tell whether its shadows have changed
    /// </summary>
    public int HashAround(Vector2 light, float range) {
        var hash = new HashCode();
        var middle = TileOf(light);
        var reach = (int)MathF.Ceiling(range) + 1;
        var bits = 0;
        var count = 0;

        for (var y = middle.Y - reach; y <= middle.Y + reach; y++) {
            for (var x = middle.X - reach; x <= middle.X + reach; x++) {
                bits = (bits << 1) | (IsOpaque(new(x, y)) ? 1 : 0);
                if (++count % 32 == 0)
                    hash.Add(bits);
            }
        }

        hash.Add(bits);
        return hash.ToHashCode();
    }

    /// <summary>
    /// Works out how far light gets in each of <see cref="Directions"/> directions, counterclockwise from west. The tile the
    /// light is on never stops it, as with the center of BYOND's view().
    /// </summary>
    /// <param name="light">Where the light is</param>
    /// <param name="range">How far to look for walls, see <see cref="ShadowReach"/></param>
    /// <param name="depths">Set to how far the light gets in each direction, at most <paramref name="range"/></param>
    public void CastShadows(Vector2 light, float range, Span<float> depths) {
        var start = TileOf(light);

        for (var i = 0; i < Directions; i++) {
            var ray = Rays[i];
            var tile = start;
            var stepX = ray.X > 0 ? 1 : -1;
            var stepY = ray.Y > 0 ? 1 : -1;
            // How far along the ray the sides of tiles are apart, and the next ones are
            var apartX = MathF.Abs(1 / ray.X);
            var apartY = MathF.Abs(1 / ray.Y);
            var nextX = (ray.X > 0 ? start.X + 1 - light.X : light.X - start.X) * apartX;
            var nextY = (ray.Y > 0 ? start.Y + 1 - light.Y : light.Y - start.Y) * apartY;

            depths[i] = range;
            while (true) {
                float depth;
                if (nextX < nextY) {
                    depth = nextX;
                    nextX += apartX;
                    tile.X += stepX;
                } else {
                    depth = nextY;
                    nextY += apartY;
                    tile.Y += stepY;
                }

                if (depth >= range)
                    break;

                if (IsOpaque(tile)) {
                    depths[i] = depth;
                    break;
                }
            }
        }
    }

    /// <summary>
    /// Whether a light whose shadows are known reaches a point
    /// </summary>
    /// <param name="depths">From <see cref="CastShadows"/></param>
    /// <param name="offset">From the light to the point</param>
    public static bool Reaches(ReadOnlySpan<float> depths, Vector2 offset) {
        var direction = (int)((MathF.Atan2(offset.Y, offset.X) / MathF.Tau + 0.5f) * Directions) & (Directions - 1);

        return offset.Length() <= depths[direction] + 0.05f;
    }

    /// <summary>
    /// How strong a light is on a corner of a tile, from 0 to 1. The same as vgstation13's LUM_FALLOFF.
    /// </summary>
    public static float Falloff(float distanceSquared, float range) {
        return 1 - Math.Clamp(MathF.Sqrt(distanceSquared + 1) / Math.Max(1, range), 0, 1);
    }

    /// <summary>
    /// How strong a light is somewhere, from 0 to 1, as vgstation13's lighting in BYOND has it: worked out for the corners of
    /// tiles, and smoothed between them.
    /// </summary>
    /// <param name="middle">The middle of the light</param>
    /// <param name="range">Its range</param>
    /// <param name="point">Where to find it for</param>
    public static float SmoothFalloff(Vector2 middle, float range, Vector2 point) {
        var corner = new Vector2(MathF.Floor(point.X), MathF.Floor(point.Y));
        var part = point - corner;
        var toCorner = corner - middle;
        var south = MathHelper.Lerp(At(0, 0), At(1, 0), part.X);
        var north = MathHelper.Lerp(At(0, 1), At(1, 1), part.X);

        return MathHelper.Lerp(south, north, part.Y);

        float At(int x, int y) => Falloff((toCorner + new Vector2(x, y)).LengthSquared(), range);
    }

    /// <summary>
    /// How far from a light the corners of tiles get no light, see <see cref="Falloff"/>
    /// </summary>
    public static float Reach(float range) {
        return MathF.Sqrt(Math.Max(0, range * range - 1));
    }

    /// <summary>
    /// How far from where a light shines there can be any light, as it's smoothed up to a tile further than its last lit corner
    /// </summary>
    /// <param name="light">Where it shines from</param>
    /// <param name="middle">The middle of the light, see <see cref="Shine"/></param>
    /// <param name="range">Its range</param>
    public static float ShadowReach(Vector2 light, Vector2 middle, float range) {
        return Reach(range) + 1.5f + (light - middle).Length();
    }

    /// <summary>
    /// How many tiles past its own a light lights on each side, see <see cref="Shine"/>
    /// </summary>
    public static int TileReach(float range) {
        return (int)MathF.Ceiling(Reach(range));
    }

    /// <summary>
    /// Works out where a light shines: its shadows, and how brightly it lights each tile around its own. That's for several
    /// points on the tile, so their average changes smoothly as the light moves.
    /// </summary>
    /// <param name="light">Where it shines from, which is what its shadows are cast from</param>
    /// <param name="middle">
    /// The middle of the light, where it's brightest: that of the tile it's on. A lamp on a wall shines from the wall, but it
    /// lights what's around it as in BYOND.
    /// </param>
    /// <param name="range">Its range, at most <see cref="MaxRange"/></param>
    /// <param name="depths">Set to how far the light gets in each of <see cref="Directions"/> directions</param>
    /// <param name="tiles">
    /// Set to how brightly it lights each tile within <see cref="TileReach"/> of the one its middle is on, from 0 to 1, by
    /// rows from the bottom-left one. It's 4 for each, for points halfway from the tile's middle to its corners: south-west,
    /// south-east, north-west and north-east.
    /// </param>
    /// <param name="corners">
    /// Set to how brightly vgstation13's lighting in BYOND has it light the corners of those tiles, by rows of a corner more
    /// than there are tiles. It lights each corner of a clear tile in view() of the light.
    /// </param>
    public void Shine(Vector2 light, Vector2 middle, float range, Span<float> depths, Span<float> tiles, Span<float> corners) {
        CastShadows(light, ShadowReach(light, middle, range), depths);

        var tile = TileOf(middle);
        var reach = TileReach(range);
        var width = reach * 2 + 1;
        FindInView(tile, reach);
        for (var y = 0; y < width; y++) {
            for (var x = 0; x < width; x++) {
                var corner = new Vector2(tile.X + x - reach, tile.Y + y - reach);

                for (var i = 0; i < 4; i++) {
                    var point = corner + new Vector2(0.25f + (i & 1) * 0.5f, 0.25f + (i >> 1) * 0.5f);

                    tiles[(y * width + x) * 4 + i] = Reaches(depths, point - light) ? SmoothFalloff(middle, range, point) : 0;
                }
            }
        }

        for (var y = 0; y <= width; y++) {
            for (var x = 0; x <= width; x++) {
                var corner = new Vector2(tile.X + x - reach, tile.Y + y - reach) - middle;
                var inView = IsInView(x - 1, y - 1) || IsInView(x, y - 1) || IsInView(x - 1, y) || IsInView(x, y);

                corners[y * (width + 1) + x] = inView ? Falloff(corner.LengthSquared(), range) : 0;
            }
        }

        bool IsInView(int x, int y) {
            return x >= 0 && y >= 0 && x < width && y < width && _view[x, y] is { IsVisible: true, Opaque: false };
        }
    }

    /// <summary>
    /// Finds which tiles around one are in view() of it, whatever light is on them, into <see cref="_view"/>
    /// </summary>
    private void FindInView(Vector2i middle, int reach) {
        var width = reach * 2 + 1;
        if (_view.GetLength(0) != width) {
            _view = new ViewAlgorithm.Tile[width, width];
            for (var x = 0; x < width; x++) {
                for (var y = 0; y < width; y++)
                    _view[x, y] = new() { DeltaX = x - reach, DeltaY = y - reach };
            }
        }

        for (var x = 0; x < width; x++) {
            for (var y = 0; y < width; y++) {
                var tile = _view[x, y];

                tile.Opaque = IsOpaque(new(middle.X + x - reach, middle.Y + y - reach));
                tile.Vis = 0;
                tile.Vis2 = 0;
                tile.Visibility = 0;
            }
        }

        ViewAlgorithm.CalculateVisibility(_view, ignoreLight: true);
    }

    /// <summary>
    /// The color of the light a floor reflects: that of its icon, as bright as if it were white
    /// </summary>
    /// <param name="iconSize">How big the floor's icon is</param>
    /// <param name="pixelAt">A pixel of the icon from its top-left, or null if it has none there</param>
    public static Vector3 FloorTint(Vector2i iconSize, [InstantHandle] Func<Vector2i, Color?> pixelAt) {
        var sum = Vector3.Zero;
        for (var y = 2; y < iconSize.Y; y += 4) {
            for (var x = 2; x < iconSize.X; x += 4) {
                if (pixelAt(new(x, y)) is { } pixel)
                    sum += new Vector3(pixel.R, pixel.G, pixel.B) * pixel.A;
            }
        }

        var brightest = Math.Max(sum.X, Math.Max(sum.Y, sum.Z));
        return brightest < 0.01f ? Vector3.One : Vector3.Lerp(Vector3.One, sum / brightest, FloorTintAmount);
    }

    /// <summary>
    /// The most light that can show at a corner of a tile, as vgstation13's lighting in BYOND has it: no more than full
    /// brightness, keeping the color, and rounded. A color can have less than none, by lights with negative power. That makes it
    /// darker up to the next corner, but only where there's any light of another color.
    /// </summary>
    /// <param name="lights">The light of all lights on the corner, as <see cref="Shine"/> gives it</param>
    /// <param name="sky">The sky's light there. It changes slowly, so with any the light isn't rounded, or that'd show.</param>
    public static Vector3 ShownOnCorner(Vector3 lights, Vector3 sky) {
        var light = lights + sky;
        var brightest = Math.Max(light.X, Math.Max(light.Y, light.Z));
        if (brightest < LeastShown)
            return Vector3.Zero;
        if (brightest > 1)
            light /= brightest;

        return sky != Vector3.Zero ? light : new Vector3(Rounded(light.X), Rounded(light.Y), Rounded(light.Z));

        static float Rounded(float light) => MathF.Floor(light / ShownStep + 0.5f) * ShownStep;
    }

    /// <summary>
    /// Whether some light on a tile is enough to see the tile by, for the view algorithm. Bounced light is drawn smoothed into
    /// the tiles around it, so the luminosity the game gives the tiles a light reaches doesn't cover them all.
    /// </summary>
    /// <param name="light">The light on the tile, from <see cref="LightOn"/></param>
    public static bool IsSeenBy(Vector3 light) {
        return Math.Max(light.X, Math.Max(light.Y, light.Z)) >= SeenLight;
    }

    /// <summary>
    /// Works out the light in the shadows, on the corners of each tile. It's drawn smoothed between them, wherever it's brighter
    /// than the light shining there: that's the light bounced onto the tiles around the corner.
    /// </summary>
    /// <remarks>
    /// Our shadows are stricter than those of vgstation13's lighting in BYOND, and this makes up for it, but no more than that:
    /// players here don't see what's dark there. Nor is anything black here that's lit there, as a shadow always leaves some of
    /// the light.
    /// </remarks>
    /// <param name="bounced">From <see cref="Bounce"/></param>
    /// <param name="corners">
    /// The light of all lights on the corners of the tiles, as <see cref="Shine"/> gives it, by rows of a corner more than
    /// there are tiles
    /// </param>
    /// <param name="area">The tiles to do this for</param>
    /// <param name="shadows">Set to the light on the corners of each tile, 4 for each, as <see cref="SampleAt"/> has them</param>
    public void FindShadowLight(ReadOnlySpan<Vector3> bounced, ReadOnlySpan<Vector3> corners, UIBox2i area, Span<Vector3> shadows) {
        for (var y = area.Top; y < area.Bottom; y++) {
            for (var x = area.Left; x < area.Right; x++) {
                var tile = new Vector2i(x, y);
                var isOpaque = IsOpaque(tile);

                for (var i = 0; i < 4; i++) {
                    var (cornerX, cornerY) = (i & 1, i >> 1);

                    // Lights can have negative power, which takes light away
                    var most = Vector3.Max(corners[(y + cornerY) * (Width + 1) + x + cornerX], Vector3.Zero);
                    if (isOpaque || most == Vector3.Zero) {
                        shadows[SampleAt(tile) + i] = Vector3.Zero;
                        continue;
                    }

                    // Nearly all of it where it's dim, so it isn't black. Less where it's bright, so shadows stay dark.
                    var least = most / (1 + Math.Max(most.X, Math.Max(most.Y, most.Z)));

                    shadows[SampleAt(tile) + i] =
                        Vector3.Clamp(SmoothedAtCorner(bounced, tile, cornerX * 2 - 1, cornerY * 2 - 1), least, most);
                }
            }
        }
    }

    /// <summary>
    /// Where a tile's first value is in a list with 4 for each tile: for its south-west, south-east, north-west and north-east
    /// </summary>
    public int SampleAt(Vector2i tile) {
        return (tile.Y * Width + tile.X) * 4;
    }

    /// <summary>
    /// The light on a tile, on average over the tile. Where nothing casts a shadow it's the same as that of its corners in
    /// vgstation13's lighting in BYOND, as it always is for an opaque tile. Like there, lights add up to more than can be shown,
    /// or to less than none with negative power.
    /// </summary>
    /// <param name="direct">The light shining on 4 points of each tile, as <see cref="Shine"/> gives it</param>
    /// <param name="shadows">From <see cref="FindShadowLight"/></param>
    /// <param name="corners">The light of all lights on the corners of the tiles, as <see cref="Shine"/> gives it</param>
    /// <param name="sky">
    /// The sky's light on each tile, if it's under the sky (opendream_sky()). It's light from all around already, so the ground
    /// under the sky shows the sky's color evenly. Smoothing gets it one tile in through doors and windows.
    /// </param>
    /// <param name="tile">The tile</param>
    public Vector3 LightOn(ReadOnlySpan<Vector3> direct, ReadOnlySpan<Vector3> shadows, ReadOnlySpan<Vector3> corners,
        ReadOnlySpan<Vector3> sky, Vector2i tile) {
        var isOpaque = IsOpaque(tile);
        var shining = direct.Slice(SampleAt(tile), 4);
        var shadow = shadows.Slice(SampleAt(tile), 4);

        // Drawn as four triangles meeting in the middle, which has the average of the corners. The points are halfway there.
        var middle = (shadow[0] + shadow[1] + shadow[2] + shadow[3]) / 4;
        var sum = Vector3.Zero;
        for (var i = 0; i < 4; i++) {
            var most = Vector3.Max(SmoothedCorners(corners, Width, tile, new(0.25f + (i & 1) * 0.5f, 0.25f + (i >> 1) * 0.5f)),
                Vector3.Zero);

            sum += isOpaque ? most : Vector3.Min(Vector3.Max(shining[i], (shadow[i] + middle) / 2), most);
        }

        // Where some of the tile has less than no light, that counts against the rest of it
        sum = Vector3.Min(sum, SmoothedCorners(corners, Width, tile, new(0.5f)) * 4);

        return (sum + SmoothedAtCorner(sky, tile, -1, -1, true) + SmoothedAtCorner(sky, tile, 1, -1, true) +
                SmoothedAtCorner(sky, tile, 1, 1, true) + SmoothedAtCorner(sky, tile, -1, 1, true)) / 4;
    }

    /// <summary>
    /// The light that bounces off each tile, for <see cref="Bounce"/>: what shines on it, and the sky's
    /// </summary>
    /// <param name="direct">The light shining on 4 points of each tile, as <see cref="Shine"/> gives it</param>
    /// <param name="sky">The sky's light on each tile, if it's under the sky (opendream_sky())</param>
    /// <param name="sum">Set to the light on each tile</param>
    public static void FindBounceSource(ReadOnlySpan<Vector3> direct, ReadOnlySpan<Vector3> sky, Span<Vector3> sum) {
        for (var i = 0; i < sum.Length; i++)
            sum[i] = (direct[i * 4] + direct[i * 4 + 1] + direct[i * 4 + 2] + direct[i * 4 + 3]) / 4 + sky[i];
    }

    /// <summary>
    /// Spreads the light on each tile over the tiles around it. Light doesn't go through walls, or between two that touch at
    /// a corner.
    /// </summary>
    /// <param name="direct">The light shining on each tile of the grid</param>
    /// <param name="tint">The color of the light each tile reflects</param>
    /// <param name="strength">How much of the light is reflected</param>
    /// <param name="area">The tiles to do this for. Nothing comes from outside it.</param>
    /// <param name="bounced">Set to the light bounced onto each tile</param>
    public void Bounce(ReadOnlySpan<Vector3> direct, ReadOnlySpan<Vector3> tint, float strength, UIBox2i area, Span<Vector3> bounced) {
        if (_leaving.Length != _opaque.Length) {
            _leaving = new Vector3[_opaque.Length];
            _source = new Vector3[_opaque.Length];
            _neighbors = new Neighbors[_opaque.Length];
        }

        for (var y = area.Top; y < area.Bottom; y++) {
            for (var x = area.Left; x < area.Right; x++) {
                var index = y * Width + x;
                if (_opaque[index])
                    continue;

                var light = Vector3.Max(direct[index], Vector3.Zero); // Lights can have negative power, which takes light away
                var brightest = Math.Max(light.X, Math.Max(light.Y, light.Z));
                if (brightest > BounceMaxLight)
                    light *= BounceMaxLight / brightest;

                // Starts as if light like this were all around the tile. Then this is what it'd end up as.
                // Squared, as that's about how much light there is for what's shown. Dim light would fade too soon otherwise.
                light *= tint[index] * strength;
                _leaving[index] = light * light;
                _source[index] = _leaving[index] * (1 - BounceKept);
                _neighbors[index] = FindNeighbors(x, y);
            }
        }

        // There and back, so light gets across the whole area whichever way it's going
        for (var step = 0; step < BounceSteps; step++) {
            if (step % 2 == 0) {
                for (var y = area.Top; y < area.Bottom; y++) {
                    for (var x = area.Left; x < area.Right; x++)
                        Spread(y * Width + x);
                }
            } else {
                for (var y = area.Bottom - 1; y >= area.Top; y--) {
                    for (var x = area.Right - 1; x >= area.Left; x--)
                        Spread(y * Width + x);
                }
            }
        }

        bounced.Clear();
        for (var y = area.Top; y < area.Bottom; y++) {
            for (var x = area.Left; x < area.Right; x++) {
                var index = y * Width + x;
                if (!_opaque[index])
                    bounced[index] = Vector3.SquareRoot(Vector3.Max(_leaving[index] - _source[index], Vector3.Zero) / BounceKept);
            }
        }

        return;

        void Spread(int index) {
            if (_opaque[index])
                return;

            var from = _neighbors[index];
            var sideCount = BitOperations.PopCount((uint)(from & Neighbors.Sides));
            var cornerCount = BitOperations.PopCount((uint)(from & Neighbors.Corners));
            var sides = Vector3.Zero;
            var corners = Vector3.Zero;

            if ((from & Neighbors.West) != 0) sides += _leaving[index - 1];
            if ((from & Neighbors.East) != 0) sides += _leaving[index + 1];
            if ((from & Neighbors.South) != 0) sides += _leaving[index - Width];
            if ((from & Neighbors.North) != 0) sides += _leaving[index + Width];
            if ((from & Neighbors.SouthWest) != 0) corners += _leaving[index - Width - 1];
            if ((from & Neighbors.SouthEast) != 0) corners += _leaving[index - Width + 1];
            if ((from & Neighbors.NorthWest) != 0) corners += _leaving[index + Width - 1];
            if ((from & Neighbors.NorthEast) != 0) corners += _leaving[index + Width + 1];

            // The rest is the tile's own. A wall sends back what comes from this side of it.
            var own = 1 - sideCount * FromSide - cornerCount * FromCorner;
            var settled = (_source[index] + (sides * FromSide + corners * FromCorner) * BounceKept) / (1 - own * BounceKept);

            _leaving[index] += (settled - _leaving[index]) * BounceOvershoot;
        }

        Neighbors FindNeighbors(int x, int y) {
            var found = Neighbors.None;

            if (IsOpen(x - 1, y)) found |= Neighbors.West;
            if (IsOpen(x + 1, y)) found |= Neighbors.East;
            if (IsOpen(x, y - 1)) found |= Neighbors.South;
            if (IsOpen(x, y + 1)) found |= Neighbors.North;
            if ((found & (Neighbors.South | Neighbors.West)) != 0 && IsOpen(x - 1, y - 1)) found |= Neighbors.SouthWest;
            if ((found & (Neighbors.South | Neighbors.East)) != 0 && IsOpen(x + 1, y - 1)) found |= Neighbors.SouthEast;
            if ((found & (Neighbors.North | Neighbors.West)) != 0 && IsOpen(x - 1, y + 1)) found |= Neighbors.NorthWest;
            if ((found & (Neighbors.North | Neighbors.East)) != 0 && IsOpen(x + 1, y + 1)) found |= Neighbors.NorthEast;

            return found;
        }

        bool IsOpen(int x, int y) =>
            x >= area.Left && y >= area.Top && x < area.Right && y < area.Bottom && !_opaque[y * Width + x];
    }

    /// <summary>
    /// The light on a corner of a tile that isn't opaque, as it's drawn: the average of the tiles around the corner that light
    /// gets to from this one
    /// </summary>
    /// <param name="light">The light on each tile of the grid, such as from <see cref="Bounce"/></param>
    /// <param name="tile">The tile</param>
    /// <param name="towardsX">-1 for a corner on the west side, 1 for the east</param>
    /// <param name="towardsY">-1 for a corner on the south side, 1 for the north</param>
    /// <param name="isSky">
    /// Whether it's the light of the sky. That comes from every tile under it, so there's less at the edge of the map.
    /// </param>
    public Vector3 SmoothedAtCorner(ReadOnlySpan<Vector3> light, Vector2i tile, int towardsX, int towardsY, bool isSky = false) {
        var sum = Vector3.Zero;
        var count = 0;

        AddOpen(light, tile, isSky, ref sum, ref count);
        var sideOpen = AddOpen(light, tile + new Vector2i(towardsX, 0), isSky, ref sum, ref count);
        sideOpen |= AddOpen(light, tile + new Vector2i(0, towardsY), isSky, ref sum, ref count);
        if (sideOpen)
            AddOpen(light, tile + new Vector2i(towardsX, towardsY), isSky, ref sum, ref count);

        return count == 0 ? Vector3.Zero : sum / count;
    }

    /// <summary>
    /// The light somewhere on a tile, from that on its corners
    /// </summary>
    /// <param name="corners">The light on the corners of some tiles, by rows of a corner more than there are tiles</param>
    /// <param name="width">How many tiles there are in a row</param>
    /// <param name="tile">The tile</param>
    /// <param name="inTile">Where on the tile, from (0, 0) at its south-west corner to (1, 1)</param>
    public static Vector3 SmoothedCorners(ReadOnlySpan<Vector3> corners, int width, Vector2i tile, Vector2 inTile) {
        var south = tile.Y * (width + 1) + tile.X;
        var north = south + width + 1;

        return Vector3.Lerp(
            Vector3.Lerp(corners[south], corners[south + 1], inTile.X),
            Vector3.Lerp(corners[north], corners[north + 1], inTile.X), inTile.Y);
    }

    private bool AddOpen(ReadOnlySpan<Vector3> light, Vector2i tile, bool isSky, ref Vector3 sum, ref int count) {
        if (!Contains(tile))
            return false;

        var index = tile.Y * Width + tile.X;
        if (_opaque[index] && !(isSky && _missing[index]))
            return false;

        sum += light[index];
        count++;
        return true;
    }

    public static Vector2i TileOf(Vector2 point) {
        return new((int)MathF.Floor(point.X), (int)MathF.Floor(point.Y));
    }

    private static Vector2[] CreateRays() {
        var rays = new Vector2[Directions];
        for (var i = 0; i < Directions; i++) {
            var angle = ((i + 0.5f) / Directions - 0.5f) * MathF.Tau;

            rays[i] = new(MathF.Cos(angle), MathF.Sin(angle));
        }

        return rays;
    }
}
