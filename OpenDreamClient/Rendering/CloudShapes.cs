using System.Diagnostics.Contracts;
using SixLabors.ImageSharp.PixelFormats;

namespace OpenDreamClient.Rendering;

/// <summary>
/// The clouds whose shadows opendream_weather() puts on the ground: a square of sky with ragged clouds on it that repeats in
/// every direction, the same on every client.
/// </summary>
/// <remarks>
/// It has how much each cloud must grow, around its middle, to get to each point. So clouds have much the same shape at any
/// size, and are drawn by comparing that with how much they've grown (clouds.swsl). They're made of circles, which noise then
/// bends out of shape and frays.
///
/// The cloudier it gets the more of them are large, from the same square but larger. Small ones shrink while large ones grow,
/// so no cloud ever jumps. A sky that's all cloud has no shapes in it.
/// </remarks>
internal sealed class CloudShapes {
    /// <summary>
    /// How wide the square is in pixels
    /// </summary>
    public const int Size = 512;

    /// <summary>
    /// How wide it is in tiles, as in clouds.swsl
    /// </summary>
    public const float Tiles = 48;

    /// <summary>
    /// How many times as large as the small clouds the large ones are, as in clouds.swsl. They're about as wide as the view.
    /// Any larger, and players would often be in the middle of one without seeing that it's a cloud.
    /// </summary>
    private const float LargeSize = 1.5f;

    /// <summary>
    /// How far clouds drift, in tiles, until the small ones and the large ones both look like they did at first
    /// </summary>
    public const float Repeat = Tiles * 3;

    /// <summary>
    /// Where the square with large clouds starts, in tiles, so that they aren't around the small ones. As in clouds.swsl.
    /// </summary>
    private static readonly Vector2 LargeStart = new(17, 29);

    /// <summary>
    /// The most a cloud grows, as in clouds.swsl
    /// </summary>
    private const float MostGrowth = 8;

    /// <summary>
    /// How gradually clouds end, as a part of their size, as in clouds.swsl. Much softer edges can't be seen on grass.
    /// </summary>
    private const float EdgeSoftness = 0.07f;

    /// <summary>
    /// Where clouds start to get thinner, as a part of the way from the middle to the edge, as in clouds.swsl
    /// </summary>
    private const float ThinFrom = 0.35f;

    /// <summary>
    /// How far noise bends clouds out of shape, in tiles
    /// </summary>
    private const float Bend = 4;

    /// <summary>
    /// How much noise frays them, compared with their size
    /// </summary>
    private const float Fray = 0.8f;

    private const int CloudCount = 26;

    /// <summary>
    /// A round part of a cloud
    /// </summary>
    private readonly record struct Puff(Vector2 Middle, float Radius);

    /// <param name="Middle">In tiles</param>
    /// <param name="Tilt">How much higher it gets for each tile to the right</param>
    /// <param name="Lateness">How much more it must grow than the first cloud to be as large</param>
    /// <param name="Reach">How far its puffs get from its middle</param>
    private readonly record struct Cloud(Vector2 Middle, float Tilt, float Lateness, float Reach, Puff[] Puffs);

    private readonly float[] _growths = new float[Size * Size];
    private readonly float[] _sortedGrowths;

    public CloudShapes() {
        var clouds = MakeClouds();
        var first = 0;
        var bendRight = WeatherNoise.MakeLayers(Size, 6, 24, 0x7A3D11C5);
        var bendUp = WeatherNoise.MakeLayers(Size, 6, 24, 0x1B56C4E9);
        var frays = WeatherNoise.MakeLayers(Size, 12, 192, 0x64F0A72B, 0.6f);

        for (var y = 0; y < Size; y++) {
            for (var x = 0; x < Size; x++) {
                var i = y * Size + x;
                var point = new Vector2(x + 0.5f, y + 0.5f) * Tiles / Size + new Vector2(bendRight[i], bendUp[i]) * Bend;

                _growths[i] = Math.Clamp(GrowthToReach(clouds, point, ref first) * (1 + Fray * frays[i]), 0, MostGrowth * 0.999f);
            }
        }

        _sortedGrowths = (float[])_growths.Clone();
        Array.Sort(_sortedGrowths);
    }

    /// <summary>
    /// The square as a texture, with green for what red isn't exact enough for
    /// </summary>
    [Pure]
    public Rgba32[] MakePixels() {
        var pixels = new Rgba32[Size * Size];

        for (var y = 0; y < Size; y++) {
            for (var x = 0; x < Size; x++) {
                var value = _growths[y * Size + x] / MostGrowth * 255;
                var whole = MathF.Floor(value);

                // Textures are measured from the top
                pixels[(Size - 1 - y) * Size + x] = new((byte)whole, (byte)((value - whole) * 255), 0, 255);
            }
        }

        return pixels;
    }

    /// <summary>
    /// How much the small clouds (X) and the large ones (Y) have to grow to cover a part of the sky together, from 0 to 1. It's
    /// 0 for those there are none of.
    /// </summary>
    [Pure]
    public Vector2 GrowthsFor(float clouds) {
        var large = clouds * SmoothStep(0.5f, 0.65f, clouds);
        var small = large < 1 ? 1 - (1 - clouds) / (1 - large) : 0; // They're over each other in places

        return new(GrowthFor(small), GrowthFor(large));
    }

    private float GrowthFor(float share) {
        if (share < 0.001f)
            return 0;

        return Math.Max(_sortedGrowths[(int)(Math.Min(share, 1) * (_sortedGrowths.Length - 1))], 0.01f);
    }

    /// <summary>
    /// How much of the sky's light the clouds take somewhere, as cloudShade() in clouds.swsl
    /// </summary>
    /// <param name="position">In tiles</param>
    /// <param name="drift">How far the clouds have moved</param>
    /// <param name="clouds">How cloudy it is, from 0 to 1</param>
    [Pure]
    public float Shade(Vector2 position, Vector2 drift, float clouds) {
        if (clouds <= 0)
            return 0;

        var growths = GrowthsFor(clouds);
        var at = (position - drift) * Size / Tiles;
        var part = float.MaxValue;
        if (growths.X > 0)
            part = GrowthAt(at) / growths.X;
        if (growths.Y > 0)
            part = Math.Min(part, GrowthAt(at / LargeSize + LargeStart * Size / Tiles) / growths.Y);

        var shade = (1 - SmoothStep(1 - EdgeSoftness, 1 + EdgeSoftness, part)) * (1 - Thinning(clouds) * SmoothStep(ThinFrom, 1, part));
        return MathHelper.Lerp(shade, 1 - Thinning(clouds) / 3, Evenness(clouds)) * MostShade(clouds);
    }

    /// <summary>
    /// How dark the middle of a cloud's shadow is. The cloudier it is the less they stand out, as games make overcast skies
    /// darker.
    /// </summary>
    [Pure]
    public static float MostShade(float clouds) => (0.57f - 0.15f * clouds) * Math.Min(1, clouds * 8);

    /// <summary>
    /// How much lighter shadows are at the edges of a cloud than in its middle. That's more when it's cloudier, as
    /// it's how clouds can be told apart when they cover most of the sky. Scattered ones need clear outlines.
    /// </summary>
    [Pure]
    public static float Thinning(float clouds) => 0.12f + 0.38f * clouds * clouds;

    /// <summary>
    /// How much the whole sky is as dark as clouds are on average, instead of having shapes. The last gaps fill up like this.
    /// </summary>
    [Pure]
    public static float Evenness(float clouds) => SmoothStep(0.8f, 1, clouds);

    /// <param name="at">In pixels of the square</param>
    private float GrowthAt(Vector2 at) {
        at -= new Vector2(0.5f);
        var corner = new Vector2(MathF.Floor(at.X), MathF.Floor(at.Y));
        var part = at - corner;
        var (x, y) = ((int)corner.X & (Size - 1), (int)corner.Y & (Size - 1));
        var (right, up) = ((x + 1) & (Size - 1), (y + 1) & (Size - 1));

        return MathHelper.Lerp(
            MathHelper.Lerp(_growths[y * Size + x], _growths[y * Size + right], part.X),
            MathHelper.Lerp(_growths[up * Size + x], _growths[up * Size + right], part.X), part.Y);
    }

    private static Cloud[] MakeClouds() {
        var state = 0x2C1B3C6Du;
        var clouds = new Cloud[CloudCount];
        var spacing = 6.4f;

        for (var i = 0; i < clouds.Length; i++) {
            Vector2 middle;
            bool free;
            do {
                middle = new Vector2(Next(ref state), Next(ref state)) * Tiles;
                free = true;
                for (var j = 0; j < i; j++) // Clouds are wider than they're high, so they may be nearer above each other
                    free &= (Offset(middle, clouds[j].Middle) * new Vector2(0.8f, 1.25f)).Length() > spacing;

                spacing *= 0.9995f; // So that there's always room at some point
            } while (!free);

            var width = 2.2f + 1.9f * Next(ref state); // To each side, like the height
            var height = width * (0.5f + 0.15f * Next(ref state));
            var tilt = (Next(ref state) - 0.5f) * 0.35f;
            var around = 8 + (int)(3 * Next(ref state));
            var turn = Next(ref state) * MathF.Tau;

            var puffs = new Puff[around + 3];
            puffs[0] = new(Vector2.Zero, height * 0.8f);
            puffs[1] = new(new(width * 0.35f, 0), height * 0.62f);
            puffs[2] = new(new(width * -0.35f, 0), height * 0.62f);
            for (var j = 0; j < around; j++) {
                var (sin, cos) = MathF.SinCos(turn + (j + 0.5f * Next(ref state)) / around * MathF.Tau);
                var radius = height * (0.3f + 0.25f * Next(ref state));
                var highest = sin < 0 ? height * 0.62f - radius * 0.8f : height - radius * 0.6f; // They're flatter below

                puffs[j + 3] = new(new((width - radius) * cos, highest * sin), radius);
            }

            var reach = 0f;
            foreach (var puff in puffs)
                reach = Math.Max(reach, puff.Middle.Length() + puff.Radius);
            clouds[i] = new(middle, tilt, 1 + 1.2f * i / clouds.Length, reach, puffs);
        }

        return clouds;
    }

    /// <summary>
    /// How much the first cloud to get to a point must grow for that
    /// </summary>
    /// <param name="clouds">All the clouds</param>
    /// <param name="point">In tiles</param>
    /// <param name="first">Which cloud that was for the last point. It's likely the same, which rules out most others.</param>
    private static float GrowthToReach(Cloud[] clouds, Vector2 point, ref int first) {
        var least = MostGrowth * 0.999f;
        var start = first;

        for (var i = 0; i < clouds.Length; i++) {
            var index = (start + i) % clouds.Length;
            var cloud = clouds[index];
            var offset = Offset(point, cloud.Middle);
            offset.Y -= cloud.Tilt * offset.X;

            var distance = offset.Length();
            if (distance / cloud.Reach * cloud.Lateness >= least)
                continue; // Its furthest puff is too late

            // A puff that has grown s times has its middle s times as far from the cloud's, and is s times as wide.
            // This finds the smallest s that has the point on its edge.
            foreach (var puff in cloud.Puffs) {
                var along = Vector2.Dot(offset, puff.Middle);
                var root = along * along - (puff.Middle.LengthSquared() - puff.Radius * puff.Radius) * distance * distance;
                if (root < 0)
                    continue;

                var divisor = along + MathF.Sqrt(root);
                var growth = distance * distance / divisor * cloud.Lateness;
                if (divisor > 0 && growth < least)
                    (least, first) = (growth, index);
            }
        }

        return least;
    }

    /// <summary>
    /// The shortest way from one point to another, as the square repeats
    /// </summary>
    private static Vector2 Offset(Vector2 to, Vector2 from) {
        var offset = to - from;
        return offset - new Vector2(MathF.Round(offset.X / Tiles), MathF.Round(offset.Y / Tiles)) * Tiles;
    }

    private static float SmoothStep(float from, float to, float value) {
        var part = Math.Clamp((value - from) / (to - from), 0, 1);
        return part * part * (3 - 2 * part);
    }

    /// <summary>
    /// A number from 0 to 1. They're always the same, whatever the machine.
    /// </summary>
    private static float Next(ref uint state) {
        state ^= state << 13;
        state ^= state >> 17;
        state ^= state << 5;
        return (state >> 8) / (float)(1 << 24);
    }
}
