using System.Linq;
using System.Numerics;
using OpenDreamShared.Dream;

namespace OpenDreamClient.Rendering;

public sealed partial class AppearanceAnimations {
    /// <summary>
    /// Adds how far the filters are from their end. A filter that DM adds, removes or replaces in the meantime is told apart
    /// by its type, name and place in the list.
    /// </summary>
    /// <param name="result">Has what comes after this</param>
    /// <param name="from">What the step goes from</param>
    /// <param name="to">What the step goes to</param>
    /// <param name="end">What the last step goes to</param>
    /// <param name="progress">How far along the step is</param>
    /// <param name="heldExcept">If not null, only this filter of <paramref name="to"/> moves. The others wait for the step to end.</param>
    private static void AddFilters(MutableAppearance result, ImmutableAppearance from, ImmutableAppearance to, ImmutableAppearance end, FilterProgress progress, int? heldExcept) {
        if (end.Filters.Length == 0 || result.Filters.Count == 0)
            return;
        if (from.Filters.SequenceEqual(end.Filters) && to.Filters.SequenceEqual(end.Filters))
            return;

        var fromIndices = MatchFilters(end.Filters, from.Filters);
        var toIndices = MatchFilters(end.Filters, to.Filters);
        var resultIndices = MatchFilters(end.Filters, result.Filters);

        for (int i = 0; i < end.Filters.Length; i++) {
            if (fromIndices[i] == -1 || toIndices[i] == -1 || resultIndices[i] == -1)
                continue;

            var fromFilter = from.Filters[fromIndices[i]];
            var toFilter = to.Filters[toIndices[i]];
            if (fromFilter == end.Filters[i] && toFilter == end.Filters[i])
                continue;

            var isHeld = heldExcept != null && heldExcept != toIndices[i] && progress.Factor < 1;

            result.Filters[resultIndices[i]] = AddFilter(
                result.Filters[resultIndices[i]], fromFilter, toFilter, end.Filters[i],
                isHeld ? progress with { Factor = 0 } : progress);
        }
    }

    /// <summary>
    /// Finds which of the other filters each filter is. One that's still the same comes first, then one in the same place.
    /// </summary>
    /// <returns>The index in <paramref name="others"/> for each of <paramref name="filters"/>, or -1</returns>
    private static int[] MatchFilters(DreamFilter[] filters, IReadOnlyList<DreamFilter> others) {
        var matches = new int[filters.Length];
        Array.Fill(matches, -1);

        for (int i = 0; i < filters.Length; i++) {
            if (i < others.Count && others[i] == filters[i])
                matches[i] = i;
        }

        Match((a, b) => a == b);
        for (int i = 0; i < filters.Length; i++) {
            if (matches[i] == -1 && i < others.Count && !matches.Contains(i) && IsSameKind(filters[i], others[i]))
                matches[i] = i;
        }

        Match(IsSameKind);
        return matches;

        void Match(Func<DreamFilter, DreamFilter, bool> isMatch) {
            for (int i = 0; i < filters.Length; i++) {
                for (int j = 0; matches[i] == -1 && j < others.Count; j++) {
                    if (!matches.Contains(j) && isMatch(filters[i], others[j]))
                        matches[i] = j;
                }
            }
        }

        static bool IsSameKind(DreamFilter a, DreamFilter b) => a.FilterType == b.FilterType && a.FilterName == b.FilterName;
    }

    /// <returns><paramref name="result"/> with how far a filter is from <paramref name="end"/></returns>
    private static DreamFilter AddFilter(DreamFilter result, DreamFilter from, DreamFilter to, DreamFilter end, FilterProgress p) {
        return (result, from, to, end) switch {
            (DreamFilterAlpha r, DreamFilterAlpha f, DreamFilterAlpha t, DreamFilterAlpha e) => r with {
                X = p.Add(r.X, f.X, t.X, e.X),
                Y = p.Add(r.Y, f.Y, t.Y, e.Y),
                Icon = p.Pick(r.Icon, t.Icon, e.Icon),
                RenderSource = p.Pick(r.RenderSource, t.RenderSource, e.RenderSource)
            },
            (DreamFilterAngularBlur r, DreamFilterAngularBlur f, DreamFilterAngularBlur t, DreamFilterAngularBlur e) => r with {
                X = p.Add(r.X, f.X, t.X, e.X),
                Y = p.Add(r.Y, f.Y, t.Y, e.Y),
                Size = p.Add(r.Size, f.Size, t.Size, e.Size),
                Offset = p.Add(r.Offset, f.Offset, t.Offset, e.Offset)
            },
            (DreamFilterBloom r, DreamFilterBloom f, DreamFilterBloom t, DreamFilterBloom e) => r with {
                Threshold = p.Add(r.Threshold, f.Threshold, t.Threshold, e.Threshold),
                Size = p.Add(r.Size, f.Size, t.Size, e.Size),
                Offset = p.Add(r.Offset, f.Offset, t.Offset, e.Offset),
                Alpha = p.Add(r.Alpha, f.Alpha, t.Alpha, e.Alpha)
            },
            (DreamFilterBlur r, DreamFilterBlur f, DreamFilterBlur t, DreamFilterBlur e) => r with {
                Size = p.Add(r.Size, f.Size, t.Size, e.Size)
            },
            (DreamFilterColor r, DreamFilterColor f, DreamFilterColor t, DreamFilterColor e) => r with {
                Color = p.Add(r.Color, f.Color, t.Color, e.Color),
                Space = p.Pick(r.Space, t.Space, e.Space)
            },
            (DreamFilterDisplace r, DreamFilterDisplace f, DreamFilterDisplace t, DreamFilterDisplace e) => r with {
                X = p.Add(r.X, f.X, t.X, e.X),
                Y = p.Add(r.Y, f.Y, t.Y, e.Y),
                Size = p.Add(r.Size, f.Size, t.Size, e.Size),
                Icon = p.Pick(r.Icon, t.Icon, e.Icon),
                RenderSource = p.Pick(r.RenderSource, t.RenderSource, e.RenderSource)
            },
            (DreamFilterDropShadow r, DreamFilterDropShadow f, DreamFilterDropShadow t, DreamFilterDropShadow e) => r with {
                X = p.Add(r.X, f.X, t.X, e.X),
                Y = p.Add(r.Y, f.Y, t.Y, e.Y),
                Size = p.Add(r.Size, f.Size, t.Size, e.Size),
                Offset = p.Add(r.Offset, f.Offset, t.Offset, e.Offset),
                Color = p.Add(r.Color, f.Color, t.Color, e.Color),
                Alpha = p.Add(r.Alpha, f.Alpha, t.Alpha, e.Alpha)
            },
            (DreamFilterLayer r, DreamFilterLayer f, DreamFilterLayer t, DreamFilterLayer e) => r with {
                X = p.Add(r.X, f.X, t.X, e.X),
                Y = p.Add(r.Y, f.Y, t.Y, e.Y),
                Icon = p.Pick(r.Icon, t.Icon, e.Icon),
                RenderSource = p.Pick(r.RenderSource, t.RenderSource, e.RenderSource),
                Color = p.Add(r.Color, f.Color, t.Color, e.Color),
                Transform = p.Add(r.Transform, f.Transform, t.Transform, e.Transform),
                BlendMode = p.Pick(r.BlendMode, t.BlendMode, e.BlendMode),
                Alpha = p.Add(r.Alpha, f.Alpha, t.Alpha, e.Alpha)
            },
            (DreamFilterMotionBlur r, DreamFilterMotionBlur f, DreamFilterMotionBlur t, DreamFilterMotionBlur e) => r with {
                X = p.Add(r.X, f.X, t.X, e.X),
                Y = p.Add(r.Y, f.Y, t.Y, e.Y)
            },
            (DreamFilterOutline r, DreamFilterOutline f, DreamFilterOutline t, DreamFilterOutline e) => r with {
                Size = p.Add(r.Size, f.Size, t.Size, e.Size),
                Color = p.Add(r.Color, f.Color, t.Color, e.Color),
                Alpha = p.Add(r.Alpha, f.Alpha, t.Alpha, e.Alpha)
            },
            (DreamFilterRadialBlur r, DreamFilterRadialBlur f, DreamFilterRadialBlur t, DreamFilterRadialBlur e) => r with {
                X = p.Add(r.X, f.X, t.X, e.X),
                Y = p.Add(r.Y, f.Y, t.Y, e.Y),
                Size = p.Add(r.Size, f.Size, t.Size, e.Size),
                Offset = p.Add(r.Offset, f.Offset, t.Offset, e.Offset)
            },
            (DreamFilterRays r, DreamFilterRays f, DreamFilterRays t, DreamFilterRays e) => r with {
                X = p.Add(r.X, f.X, t.X, e.X),
                Y = p.Add(r.Y, f.Y, t.Y, e.Y),
                Size = p.Add(r.Size, f.Size, t.Size, e.Size),
                Color = p.Add(r.Color, f.Color, t.Color, e.Color),
                Offset = p.Add(r.Offset, f.Offset, t.Offset, e.Offset),
                Density = p.Add(r.Density, f.Density, t.Density, e.Density),
                Threshold = p.Add(r.Threshold, f.Threshold, t.Threshold, e.Threshold),
                Factor = p.Add(r.Factor, f.Factor, t.Factor, e.Factor),
                Alpha = p.Add(r.Alpha, f.Alpha, t.Alpha, e.Alpha)
            },
            (DreamFilterRipple r, DreamFilterRipple f, DreamFilterRipple t, DreamFilterRipple e) => r with {
                X = p.Add(r.X, f.X, t.X, e.X),
                Y = p.Add(r.Y, f.Y, t.Y, e.Y),
                Size = p.Add(r.Size, f.Size, t.Size, e.Size),
                Repeat = p.Add(r.Repeat, f.Repeat, t.Repeat, e.Repeat),
                Radius = p.Add(r.Radius, f.Radius, t.Radius, e.Radius),
                Falloff = p.Add(r.Falloff, f.Falloff, t.Falloff, e.Falloff)
            },
            (DreamFilterWave r, DreamFilterWave f, DreamFilterWave t, DreamFilterWave e) => r with {
                X = p.Add(r.X, f.X, t.X, e.X),
                Y = p.Add(r.Y, f.Y, t.Y, e.Y),
                Size = p.Add(r.Size, f.Size, t.Size, e.Size),
                Offset = p.Add(r.Offset, f.Offset, t.Offset, e.Offset)
            },
            _ => result
        };
    }

    /// <param name="Factor">How far along a step is, 0 to 1</param>
    /// <param name="HasBegun">Whether it isn't still waiting for its delay</param>
    /// <param name="LinearTransform">Interpolate each number of a transform</param>
    private readonly record struct FilterProgress(float Factor, bool HasBegun, bool LinearTransform) {
        public float Add(float result, float from, float to, float end) => result + from + (to - from) * Factor - end;

        public Color Add(Color result, Color from, Color to, Color end) => new(
            Math.Clamp(Add(result.R, from.R, to.R, end.R), 0, 1),
            Math.Clamp(Add(result.G, from.G, to.G, end.G), 0, 1),
            Math.Clamp(Add(result.B, from.B, to.B, end.B), 0, 1),
            Math.Clamp(Add(result.A, from.A, to.A, end.A), 0, 1)
        );

        public ColorMatrix Add(ColorMatrix result, ColorMatrix from, ColorMatrix to, ColorMatrix end) {
            ColorMatrix.Interpolate(in from, in to, Factor, out var current);
            ColorMatrix.AddDifference(in result, in current, in end, out var sum);
            return sum;
        }

        public Matrix3x2 Add(Matrix3x2 result, Matrix3x2 from, Matrix3x2 to, Matrix3x2 end) {
            var current = InterpolateTransform(ToArray(from), ToArray(to), Factor, LinearTransform);
            var sum = AddTransform(ToArray(result), current, ToArray(end));

            return new(sum[0], sum[1], sum[2], sum[3], sum[4], sum[5]);

            static float[] ToArray(Matrix3x2 m) => [m.M11, m.M12, m.M21, m.M22, m.M31, m.M32];
        }

        /// <summary>
        /// For what can't be anything in between. A step shows its own from its start.
        /// </summary>
        public T Pick<T>(T result, T to, T end) => HasBegun && Equals(result, end) ? to : result;
    }
}
