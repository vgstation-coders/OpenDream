using System;
using System.Numerics;
using JetBrains.Annotations;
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

    public int Width { get; private set; }
    public int Height { get; private set; }

    private bool[] _opaque = [];
    private bool[] _lastOpaque = [];
    private Vector3[] _leaving = [];
    private Vector3[] _source = [];
    private Neighbors[] _neighbors = [];

    /// <summary>
    /// Makes every tile clear, to find the walls again
    /// </summary>
    public void Begin(int width, int height) {
        Width = width;
        Height = height;
        if (_opaque.Length != width * height) {
            _opaque = new bool[width * height];
            _lastOpaque = new bool[width * height];
            return;
        }

        (_opaque, _lastOpaque) = (_lastOpaque, _opaque);
        Array.Clear(_opaque);
    }

    /// <returns>Whether any walls have changed since they were last found</returns>
    public bool End() {
        return !_opaque.AsSpan().SequenceEqual(_lastOpaque);
    }

    public void SetOpaque(Vector2i tile, bool opaque = true) {
        if (Contains(tile))
            _opaque[tile.Y * Width + tile.X] = opaque;
    }

    /// <summary>
    /// Tiles outside the grid are clear
    /// </summary>
    public bool IsOpaque(Vector2i tile) {
        return Contains(tile) && _opaque[tile.Y * Width + tile.X];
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
    /// How strong a light is, from 0 to 1. The same as vgstation13's LUM_FALLOFF, so things look as bright as the game takes
    /// them to be.
    /// </summary>
    public static float Falloff(float distanceSquared, float range) {
        return 1 - Math.Clamp(MathF.Sqrt(distanceSquared + 1) / Math.Max(1, range), 0, 1);
    }

    /// <summary>
    /// How far from a light its brightness is 0, see <see cref="Falloff"/>
    /// </summary>
    public static float Reach(float range) {
        return MathF.Sqrt(Math.Max(0, range * range - 1));
    }

    /// <summary>
    /// How many tiles past its own a light lights on each side, see <see cref="Shine"/>
    /// </summary>
    public static int TileReach(float range) {
        return (int)MathF.Ceiling(Reach(range));
    }

    /// <summary>
    /// Works out where a light shines: its shadows, and how brightly it lights each tile around its own. That's the average
    /// of several points on the tile, so it changes smoothly as the light moves.
    /// </summary>
    /// <param name="light">Where the light is</param>
    /// <param name="range">Its range, at most <see cref="MaxRange"/></param>
    /// <param name="depths">Set to how far the light gets in each of <see cref="Directions"/> directions</param>
    /// <param name="tiles">
    /// Set to how brightly it lights each tile within <see cref="TileReach"/> of its own, from 0 to 1, by rows from the
    /// bottom-left one
    /// </param>
    public void Shine(Vector2 light, float range, Span<float> depths, Span<float> tiles) {
        CastShadows(light, Reach(range) + 1, depths);

        var tile = TileOf(light);
        var reach = TileReach(range);
        var width = reach * 2 + 1;
        for (var y = 0; y < width; y++) {
            for (var x = 0; x < width; x++) {
                var corner = new Vector2(tile.X + x - reach, tile.Y + y - reach) - light;

                tiles[y * width + x] = (
                    StrengthAt(depths, range, corner + new Vector2(0.25f, 0.25f)) +
                    StrengthAt(depths, range, corner + new Vector2(0.75f, 0.25f)) +
                    StrengthAt(depths, range, corner + new Vector2(0.25f, 0.75f)) +
                    StrengthAt(depths, range, corner + new Vector2(0.75f, 0.75f))) / 4;
            }
        }
    }

    /// <summary>
    /// How bright a light whose shadows are known is somewhere, from 0 to 1
    /// </summary>
    /// <param name="depths">From <see cref="CastShadows"/></param>
    /// <param name="range">The light's range</param>
    /// <param name="offset">From the light to there</param>
    public static float StrengthAt(ReadOnlySpan<float> depths, float range, Vector2 offset) {
        var strength = Falloff(offset.LengthSquared(), range);

        return strength > 0 && Reaches(depths, offset) ? strength : 0;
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
    /// The light that shows for some amount of light. Lights add up to more than can be shown. Rather than cutting that off,
    /// which would leave nothing but white wherever lights overlap, it gets closer and closer to full brightness. Keeps the
    /// color. The same as lightmap.swsl.
    /// </summary>
    public static Vector3 Shown(Vector3 light) {
        light = Vector3.Max(light, Vector3.Zero);
        var brightest = Math.Max(light.X, Math.Max(light.Y, light.Z));
        if (brightest > 0.6f)
            light *= (1 - 0.4f * MathF.Exp((0.6f - brightest) / 0.4f)) / brightest;

        return light;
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
    /// The light on a tile that isn't opaque, on average over the tile, as it's drawn: smoothed between it and the tiles
    /// around it. Bounced light is drawn like this.
    /// </summary>
    /// <param name="light">The light on each tile of the grid, such as from <see cref="Bounce"/></param>
    /// <param name="tile">The tile, with tiles on each side of it in the grid</param>
    public Vector3 SmoothedOnTile(ReadOnlySpan<Vector3> light, Vector2i tile) {
        // Drawn as four triangles meeting in the middle, which has the average of the corners. That's what it averages to.
        return (SmoothedAtCorner(light, tile, -1, -1) + SmoothedAtCorner(light, tile, 1, -1) +
                SmoothedAtCorner(light, tile, 1, 1) + SmoothedAtCorner(light, tile, -1, 1)) / 4;
    }

    /// <summary>
    /// The light on a corner of a tile that isn't opaque, as it's drawn: the average of the tiles around the corner that light
    /// gets to from this one
    /// </summary>
    /// <param name="light">The light on each tile of the grid, such as from <see cref="Bounce"/></param>
    /// <param name="tile">The tile, with tiles on each side of it in the grid</param>
    /// <param name="towardsX">-1 for a corner on the west side, 1 for the east</param>
    /// <param name="towardsY">-1 for a corner on the south side, 1 for the north</param>
    public Vector3 SmoothedAtCorner(ReadOnlySpan<Vector3> light, Vector2i tile, int towardsX, int towardsY) {
        var sum = Vector3.Zero;
        var count = 0;

        AddOpen(light, tile, ref sum, ref count);
        var sideOpen = AddOpen(light, tile + new Vector2i(towardsX, 0), ref sum, ref count);
        sideOpen |= AddOpen(light, tile + new Vector2i(0, towardsY), ref sum, ref count);
        if (sideOpen)
            AddOpen(light, tile + new Vector2i(towardsX, towardsY), ref sum, ref count);

        return count == 0 ? Vector3.Zero : sum / count;
    }

    private bool AddOpen(ReadOnlySpan<Vector3> light, Vector2i tile, ref Vector3 sum, ref int count) {
        if (!Contains(tile) || IsOpaque(tile))
            return false;

        sum += light[tile.Y * Width + tile.X];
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
