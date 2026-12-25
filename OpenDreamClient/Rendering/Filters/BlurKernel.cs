namespace OpenDreamClient.Rendering.Filters;

/// <summary>
/// How much a Gaussian blur mixes in of the pixels around each one. It's done along the rows, and then along the columns.
/// </summary>
/// <remarks>The numbers are those of OpenDreamProject/OpenDream#2726, by ZeWaka</remarks>
/// <param name="Weights">The pixel itself, and then how much of the ones at every distance on both sides of it</param>
/// <param name="Spread">How far apart the weights are, in pixels</param>
public readonly record struct BlurKernel(float[] Weights, float Spread) {
    /// <summary>What blur.swsl has room for</summary>
    public const int MaxWeights = 20;

    private const int MaxRadius = 19;
    private const float MaxSize = 6f, MaxTotalSize = 100f;

    /// <summary>How many pixels away the blur still shows</summary>
    public int Reach => (int)MathF.Ceiling((Weights.Length - 1) * Spread);

    /// <summary>
    /// The blurs to do one after another for a filter's size. A single one is only good for a size of up to 6, so a bigger one
    /// takes more of them, or the biggest one stretched.
    /// </summary>
    public static IEnumerable<BlurKernel> Split(float size) {
        size = MathF.Min(MathF.Abs(size), MaxTotalSize);
        if (!(size > 0f)) // Also if it isn't a number
            yield break;

        while (size > MaxSize) {
            if (size * size > MaxSize * MaxSize * 2f) {
                yield return new(CreateWeights(MaxSize), size / 7f);
                size /= 2f;
            } else {
                yield return new(CreateWeights(MathF.Sqrt(size * size - MaxSize * MaxSize)), 1f);
                size = MaxSize;
            }
        }

        yield return new(CreateWeights(size), 1f);
    }

    private static float[] CreateWeights(float size) {
        var weights = new List<double> { 1 };
        double total = 1, scale = 1 / Math.Sqrt(size * size * 2 * Math.PI);

        // It ends at the first odd distance with next to nothing left
        for (var distance = 1; distance < MaxRadius; distance++) {
            var weight = Math.Exp(-distance * distance * 0.5 / (size * size));
            if (distance % 2 == 1 && weight * scale < 0.001)
                break;

            weights.Add(weight);
            total += weight * 2;
        }

        return weights.ConvertAll(weight => (float)(weight / total)).ToArray();
    }
}
