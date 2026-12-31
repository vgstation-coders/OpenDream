using Robust.Client.Graphics;
using Robust.Shared.Graphics;
using SixLabors.ImageSharp.PixelFormats;

namespace OpenDreamClient.Rendering;

/// <summary>
/// The randomness of the weather (opendream_weather()): a texture that repeats in every direction, the same on every client.
/// Its red is smooth, for gusts and haze, and has as many pixels of any value as of any other. Its other colors are different for
/// every pixel.
/// </summary>
internal sealed class WeatherNoise {
    /// <summary>
    /// As in weather_noise.swsl
    /// </summary>
    public const int Size = 256;

    /// <summary>
    /// The ways the noise can slope at a point
    /// </summary>
    private static readonly Vector2[] Slopes = [
        new(1, 0), new(0.7071f, 0.7071f), new(0, 1), new(-0.7071f, 0.7071f),
        new(-1, 0), new(-0.7071f, -0.7071f), new(0, -1), new(0.7071f, -0.7071f)
    ];

    public Texture Texture { get; }

    public WeatherNoise(IClyde clyde) {
        var smooth = MakeSmooth();

        var state = 0x9E3779B9u;
        var pixels = new Rgba32[Size * Size];
        for (var y = 0; y < Size; y++) {
            for (var x = 0; x < Size; x++) {
                // Textures are measured from the top
                pixels[(Size - 1 - y) * Size + x] = new((byte)MathF.Round(smooth[y * Size + x] * 255), NextByte(ref state), NextByte(ref state), NextByte(ref state));
            }
        }

        var texture = clyde.CreateBlankTexture<Rgba32>(new(Size, Size), "Weather Noise", new TextureLoadParameters {
            Srgb = false,
            SampleParameters = new TextureSampleParameters { Filter = true, WrapMode = TextureWrapMode.Repeat }
        });
        texture.SetSubImage(Vector2i.Zero, new(Size, Size), pixels);
        Texture = texture;
    }

    private static float[] MakeSmooth() {
        var sum = MakeLayers(Size, 4, 64, 0x51F15EED);

        // Its rank among the others, so that every value is as common
        var order = new int[sum.Length];
        for (var i = 0; i < order.Length; i++)
            order[i] = i;
        Array.Sort((float[])sum.Clone(), order);

        for (var i = 0; i < order.Length; i++)
            sum[order[i]] = i / (float)(order.Length - 1);

        return sum;
    }

    /// <summary>
    /// Smooth noise that repeats, around 0: layers of it on top of each other, each twice as fine as the one before it
    /// </summary>
    /// <param name="size">How many pixels wide and high it is</param>
    /// <param name="fewest">How many cells wide the coarsest layer is</param>
    /// <param name="most">How many cells wide the finest layer is</param>
    /// <param name="seed">Which noise it is, anything but 0</param>
    /// <param name="fade">How strong each layer is compared with the one before it</param>
    public static float[] MakeLayers(int size, int fewest, int most, uint seed, float fade = 0.5f) {
        var state = seed;
        var sum = new float[size * size];

        var strength = 1f;
        for (var cells = fewest; cells <= most; cells *= 2) {
            var lattice = new Vector2[cells * cells];
            for (var i = 0; i < lattice.Length; i++)
                lattice[i] = Slopes[NextByte(ref state) % Slopes.Length];

            for (var y = 0; y < size; y++) {
                for (var x = 0; x < size; x++) {
                    var (fromX, fromY) = (x * cells / size, y * cells / size);
                    var (toX, toY) = ((fromX + 1) % cells, (fromY + 1) % cells);
                    var part = new Vector2((float)x * cells / size - fromX, (float)y * cells / size - fromY);
                    var (partX, partY) = (Smoothed(part.X), Smoothed(part.Y));

                    sum[y * size + x] += strength * MathHelper.Lerp(
                        MathHelper.Lerp(Vector2.Dot(lattice[fromY * cells + fromX], part),
                            Vector2.Dot(lattice[fromY * cells + toX], part - new Vector2(1, 0)), partX),
                        MathHelper.Lerp(Vector2.Dot(lattice[toY * cells + fromX], part - new Vector2(0, 1)),
                            Vector2.Dot(lattice[toY * cells + toX], part - Vector2.One), partX), partY);
                }
            }

            strength *= fade;
        }

        return sum;

        static float Smoothed(float part) => part * part * part * (part * (part * 6 - 15) + 10);
    }

    /// <summary>
    /// Always the same numbers, whatever the machine
    /// </summary>
    private static byte NextByte(ref uint state) {
        state ^= state << 13;
        state ^= state >> 17;
        state ^= state << 5;
        return (byte)(state >> 11);
    }
}
