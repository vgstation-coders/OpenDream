using Robust.Client.Graphics;
using Robust.Shared.Graphics;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace OpenDreamClient.Rendering.View3D;

/// <summary>
/// Makes the textures of the fog, of shadows and of water
/// </summary>
internal static class GeneratedTextures {
    /// <summary>
    /// A black disc, fading out towards its edge
    /// </summary>
    public static Texture CreateShadow(IClyde clyde) {
        const int size = 64;
        using var image = new Image<Rgba32>(size, size);

        for (var y = 0; y < size; y++) {
            for (var x = 0; x < size; x++) {
                var offset = new Vector2(x + 0.5f, y + 0.5f) / (size / 2f) - Vector2.One;
                var alpha = Math.Clamp((1f - offset.Length()) * 1.6f, 0f, 1f);

                image[x, y] = new Rgba32(0, 0, 0, (byte)(alpha * alpha * (3 - 2 * alpha) * 255));
            }
        }

        return clyde.LoadTextureFromImage(image, "3D View Shadow", Smooth(TextureWrapMode.None));
    }

    /// <summary>
    /// Soft grey clouds that tile, for the fog
    /// </summary>
    public static Texture CreateMist(IClyde clyde) {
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

        return clyde.LoadTextureFromImage(image, "3D View Fog", Smooth(TextureWrapMode.Repeat));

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

    /// <summary>
    /// Waves that tile, for the water. Red and green are how much they slope to the right and up, blue is how high they are, and
    /// the alpha is the web of light that sun through the water makes on what's under it.
    /// </summary>
    public static Texture CreateWaves(IClyde clyde) {
        const int size = 128;
        const int cells = 7; // Of the web, each way
        using var image = new Image<Rgba32>(size, size);
        var random = new Random(5);

        // Whole numbers of waves each way, so that they tile
        var waves = new (int X, int Y, float Phase, float Height)[28];
        for (var i = 0; i < waves.Length; i++) {
            var length = 2 + 9f * i / waves.Length;
            var angle = random.NextSingle() * MathF.Tau;
            waves[i] = ((int)MathF.Round(MathF.Cos(angle) * length), (int)MathF.Round(MathF.Sin(angle) * length),
                random.NextSingle() * MathF.Tau, 1 / length);
        }

        var middles = new Vector2[cells, cells];
        for (var x = 0; x < cells; x++) {
            for (var y = 0; y < cells; y++)
                middles[x, y] = new Vector2(x + 0.1f + 0.8f * random.NextSingle(), y + 0.1f + 0.8f * random.NextSingle());
        }

        for (var y = 0; y < size; y++) {
            for (var x = 0; x < size; x++) {
                var at = new Vector2(x + 0.5f, y + 0.5f) / size;
                var slope = Vector2.Zero;
                var height = 0f;
                foreach (var wave in waves) {
                    var (sin, cos) = MathF.SinCos((at.X * wave.X + at.Y * wave.Y) * MathF.Tau + wave.Phase);

                    height += sin * wave.Height;
                    slope += new Vector2(wave.X, wave.Y) * (cos * wave.Height);
                }

                image[x, size - 1 - y] = new Rgba32(0.5f + slope.X * 0.09f, 0.5f + slope.Y * 0.09f, 0.5f + height * 0.25f, WebAt(at * cells));
            }
        }

        var parameters = Smooth(TextureWrapMode.Repeat);
        parameters.Srgb = false;
        return clyde.LoadTextureFromImage(image, "3D View Waves", parameters);

        // Bright halfway between the two nearest middles
        float WebAt(Vector2 at) {
            float nearest = float.MaxValue, second = float.MaxValue;
            for (var x = (int)at.X - 1; x <= (int)at.X + 1; x++) {
                for (var y = (int)at.Y - 1; y <= (int)at.Y + 1; y++) {
                    var middle = middles[(x + cells) % cells, (y + cells) % cells] + new Vector2(x < 0 ? -cells : x >= cells ? cells : 0,
                        y < 0 ? -cells : y >= cells ? cells : 0);
                    var distance = (middle - at).Length();
                    if (distance < nearest)
                        (nearest, second) = (distance, nearest);
                    else
                        second = Math.Min(second, distance);
                }
            }

            return MathF.Pow(Math.Clamp(1 - (second - nearest) * 1.5f, 0, 1), 3);
        }
    }

    private static TextureLoadParameters Smooth(TextureWrapMode wrap) {
        var parameters = TextureLoadParameters.Default;

        parameters.SampleParameters = new TextureSampleParameters { Filter = true, WrapMode = wrap };
        return parameters;
    }
}
