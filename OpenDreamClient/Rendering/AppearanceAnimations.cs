using System.Linq;
using System.Numerics;
using OpenDreamShared.Dream;
using OpenDreamShared.Rendering;

namespace OpenDreamClient.Rendering;

/// <summary>
/// The animate() calls playing on an icon
/// </summary>
/// <remarks>
/// The icon's own appearance is always the one DM has, which is what the animations end with. They're shown as a difference
/// from that end, which shrinks to nothing. A var that DM changes in the meantime shows right away and the animation goes
/// on, and what parallel animations do to the same var adds up. All of it follows what BYOND's client was measured to do.
/// </remarks>
public sealed partial class AppearanceAnimations {
    private readonly List<Sequence> _sequences = new();

    /// <summary>The last sequence to be started. It may have finished.</summary>
    private Sequence? _last;

    public bool IsEmpty => _sequences.Count == 0;

    /// <summary>
    /// Whether any of them changes a filter, instead of only the icon itself
    /// </summary>
    public bool AnimatesFilters => _sequences.Exists(sequence => sequence.AnimatesFilters);

    public void Clear() {
        _sequences.Clear();
        _last = null;
    }

    /// <summary>
    /// Plays an animate() call
    /// </summary>
    /// <param name="start">The call's start appearance</param>
    /// <param name="end">The call's end appearance</param>
    /// <param name="call">How to play it</param>
    /// <param name="now">When the call was made. Unlike the call's own time, this is in the same terms as that of <see cref="Apply(ImmutableAppearance, TimeSpan)"/>.</param>
    public void Start(ImmutableAppearance start, ImmutableAppearance end, in AnimateCall call, TimeSpan now) {
        var step = new Step(end, call.Duration, call.Easing, call.IsLinearTransform, call.Filter);

        if (call.EndsOthersNow) {
            Clear();
        } else if (call.Chained && _last != null) {
            if (!_sequences.Contains(_last)) // It only jumped to its end so far
                _sequences.Add(_last);

            _last.Add(step);
            return;
        }

        var sequence = new Sequence(start, step, call.Time, now + call.Delay, call.Loop);
        if (!call.IsParallel) {
            var isDelayed = call.Delay > TimeSpan.Zero;

            sequence.ReplacesAt = isDelayed ? now + call.Delay : now;
            if (!call.Restart && !isDelayed && _last?.CallTime == call.Time) {
                // Nothing from the same tick has been shown yet. This goes from where the last one would have, as if the
                // others weren't there.
                var time = call.Time;
                var olderCount = _sequences.Count(older => older.CallTime < time);

                sequence.Start = Apply(_last.Start, olderCount, now);
                sequence.HoldsOtherFilters = olderCount > 0;
            } else if (!call.Restart) {
                sequence.ContinuesFrom = _last;
            }
        }

        _sequences.Add(sequence);
        _last = sequence;
        Update(now);
    }

    /// <returns>What <paramref name="appearance"/> looks like with everything that's playing on it</returns>
    public ImmutableAppearance Apply(ImmutableAppearance appearance, TimeSpan now) {
        Update(now);
        return Apply(appearance, _sequences.Count, now);
    }

    /// <summary>
    /// Has the sequences that begin take the place of older ones, and ends those that are over
    /// </summary>
    private void Update(TimeSpan now) {
        for (int i = 0; i < _sequences.Count; i++) {
            var sequence = _sequences[i];
            if (sequence.ReplacesAt is not { } begin || begin > now)
                continue;

            // It goes on from what they look like at that moment
            if (sequence.ContinuesFrom?.IsFinished(begin) == false) {
                sequence.Start = Apply(sequence.Start, i, begin);
                sequence.HoldsOtherFilters = true;
            }

            sequence.ReplacesAt = null;
            sequence.ContinuesFrom = null;
            _sequences.RemoveRange(0, i);
            i = 0;
        }

        _sequences.RemoveAll(sequence => sequence.IsFinished(now));
    }

    /// <param name="count">How many of the sequences to show, from the oldest</param>
    private ImmutableAppearance Apply(ImmutableAppearance appearance, int count, TimeSpan now) {
        if (count == 0)
            return appearance;

        using var result = appearance.ToMutable();
        float alpha = appearance.Alpha;

        // From the newest, as what one began with is what the one before it ends with
        for (int i = count - 1; i >= 0; i--)
            _sequences[i].AddTo(result, ref alpha, now);

        result.Alpha = (byte)Math.Clamp(MathF.Round(alpha), 0, 255);
        result.Color = new Color(
            Math.Clamp(result.Color.R, 0, 1),
            Math.Clamp(result.Color.G, 0, 1),
            Math.Clamp(result.Color.B, 0, 1),
            Math.Clamp(result.Color.A, 0, 1)
        );

        return new(result, null);
    }

    /// <param name="progress">How much of the time has passed, 0 to 1</param>
    /// <returns>How far along the animation is, 0 to 1. Some curves go past those.</returns>
    public static float Ease(AnimationEasing easing, float progress) {
        if (progress >= 1)
            return 1;

        var curve = easing & ~(AnimationEasing.EaseIn | AnimationEasing.EaseOut);
        var easeIn = (easing & AnimationEasing.EaseIn) != 0;
        var easeOut = (easing & AnimationEasing.EaseOut) != 0;

        if (!easeIn && !easeOut) { // Each curve has its own default
            easeOut = true;
            easeIn = curve is not (AnimationEasing.Bounce or AnimationEasing.Elastic or AnimationEasing.Jump);
        }

        if (!easeIn)
            return EaseOut(curve, progress);
        if (!easeOut)
            return 1 - EaseOut(curve, 1 - progress);

        return (progress < 0.5f)
            ? (1 - EaseOut(curve, 1 - 2 * progress, easingIntoMiddle: true)) / 2
            : (1 + EaseOut(curve, 2 * progress - 1)) / 2;
    }

    /// <param name="easingIntoMiddle">This is the first half of easing both in and out</param>
    private static float EaseOut(AnimationEasing curve, float t, bool easingIntoMiddle = false) {
        switch (curve) {
            case AnimationEasing.Sine:
                return MathF.Sin(t * MathF.PI / 2);
            case AnimationEasing.Circular:
                return MathF.Sqrt(1 - (1 - t) * (1 - t));
            case AnimationEasing.Quad:
                return 1 - (1 - t) * (1 - t);
            case AnimationEasing.Cubic:
                return 1 - (1 - t) * (1 - t) * (1 - t);
            case AnimationEasing.Bounce:
                t *= 2.75f;

                return t switch {
                    < 1 => t * t,
                    < 2 => (t - 1.5f) * (t - 1.5f) + 0.75f,
                    < 2.5f => (t - 2.25f) * (t - 2.25f) + 0.9375f,
                    _ => (t - 2.625f) * (t - 2.625f) + 0.984375f
                };
            case AnimationEasing.Elastic:
                return 1 + MathF.Pow(2, -10 * t) * MathF.Sin((t - 0.075f) * 2 * MathF.PI / 0.3f);
            case AnimationEasing.Back:
                var overshoot = easingIntoMiddle ? 2.5949095f : 1.70158f;
                t -= 1;

                return 1 + t * t * ((overshoot + 1) * t + overshoot);
            case AnimationEasing.Jump:
                return 1;
            default:
                return t;
        }
    }

    /// <param name="Filter">Which filter this animates, counted from 1, or 0 if it's the vars of what has them</param>
    private readonly record struct Step(ImmutableAppearance End, TimeSpan Duration, AnimationEasing Easing, bool LinearTransform, int Filter);

    /// <summary>
    /// An animate() call and the ones chained to it
    /// </summary>
    /// <param name="callTime">The server's time when DM began it</param>
    /// <param name="begin">When it begins</param>
    /// <param name="loop">How many times it plays, or -1 to never stop</param>
    private sealed class Sequence(ImmutableAppearance start, Step firstStep, TimeSpan callTime, TimeSpan begin, int loop) {
        public ImmutableAppearance Start = start;

        public TimeSpan CallTime => callTime;

        /// <summary>When everything older ends because of this</summary>
        public TimeSpan? ReplacesAt;

        /// <summary>If this one is still playing at <see cref="ReplacesAt"/>, go on from what's shown then</summary>
        public Sequence? ContinuesFrom;

        /// <summary>
        /// This began in the middle of another sequence. BYOND then leaves every filter as it was, but the one the first step
        /// is for, and shows where the others end up once that step is over.
        /// </summary>
        public bool HoldsOtherFilters;

        /// <summary>How long all the steps take once</summary>
        public TimeSpan Duration = firstStep.Duration;

        /// <summary>
        /// Not whether a step is for a filter: one for the icon itself takes the filters along if it began in the same tick
        /// </summary>
        public bool AnimatesFilters => !Start.Filters.SequenceEqual(End.Filters)
            || _steps.Exists(step => !step.End.Filters.SequenceEqual(End.Filters));

        private readonly List<Step> _steps = new() { firstStep };

        private ImmutableAppearance End => _steps[^1].End;

        public void Add(Step step) {
            _steps.Add(step);
            Duration += step.Duration;
        }

        public bool IsFinished(TimeSpan now) {
            if (now < begin)
                return false;

            return now - begin >= AnimateCall.GetPlayTime(Duration, loop);
        }

        /// <summary>
        /// Adds how far this is from its end
        /// </summary>
        /// <param name="result">Has what comes after this</param>
        /// <param name="alpha">The alpha, instead of the one in <paramref name="result"/></param>
        /// <param name="now">The current time</param>
        public void AddTo(MutableAppearance result, ref float alpha, TimeSpan now) {
            GetStep(now, out var from, out var step, out var factor);

            var to = step.End;
            var end = End;

            // These can't be anything in between, so a step shows its own from its start
            if (now >= begin) {
                if (result.Direction == end.Direction)
                    result.Direction = to.Direction;
                if (result.IconState == end.IconState)
                    result.IconState = to.IconState;
                if (result.Invisibility == end.Invisibility)
                    result.Invisibility = to.Invisibility;
                if (result.Maptext == end.Maptext)
                    result.Maptext = to.Maptext;
            }

            alpha += Lerp(from.Alpha, to.Alpha) - end.Alpha;
            result.GlideSize += Lerp(from.GlideSize, to.GlideSize) - end.GlideSize;
            result.Layer += Lerp(from.Layer, to.Layer) - end.Layer;
            result.PixelOffset += LerpVector(from.PixelOffset, to.PixelOffset) - end.PixelOffset;
            result.PixelOffset2 += LerpVector(from.PixelOffset2, to.PixelOffset2) - end.PixelOffset2;
            result.MaptextSize += LerpVector(from.MaptextSize, to.MaptextSize) - end.MaptextSize;
            result.MaptextOffset += LerpVector(from.MaptextOffset, to.MaptextOffset) - end.MaptextOffset;
            // TODO: icon, infra_luminosity, luminosity

            AddColor(result, from, to, end, factor);
            AddFilters(result, from, to, end, new FilterProgress(factor, now >= begin, step.LinearTransform),
                HoldsOtherFilters && ReferenceEquals(from, Start) ? step.Filter - 1 : null);

            if (!from.Transform.SequenceEqual(end.Transform) || !to.Transform.SequenceEqual(end.Transform)) {
                var transform = InterpolateTransform(from.Transform, to.Transform, factor, step.LinearTransform);

                result.Transform = AddTransform(result.Transform, transform, end.Transform);
            }

            return;

            float Lerp(float a, float b) => a + (b - a) * factor;
            Vector2i LerpVector(Vector2i a, Vector2i b) => new((int)MathF.Round(Lerp(a.X, b.X)), (int)MathF.Round(Lerp(a.Y, b.Y)));
        }

        /// <summary>
        /// Finds the step that's playing, what it goes from and how far along it is
        /// </summary>
        private void GetStep(TimeSpan now, out ImmutableAppearance from, out Step step, out float factor) {
            from = Start;
            step = _steps[0];
            factor = 0;
            if (now < begin)
                return; // Still waiting

            var time = now - begin;
            if (Duration > TimeSpan.Zero && time >= Duration) {
                if (time < AnimateCall.GetPlayTime(Duration, loop)) {
                    time = new(time.Ticks % Duration.Ticks);
                    from = End; // It goes from its end to its first step from the second time on
                } else {
                    time = Duration;
                }
            }

            foreach (var current in _steps) {
                step = current;
                if (time < current.Duration) {
                    factor = Ease(current.Easing, (float)(time / current.Duration));
                    return;
                }

                time -= current.Duration;
                from = current.End;
            }

            factor = 1;
        }

        private static void AddColor(MutableAppearance result, ImmutableAppearance from, ImmutableAppearance to, ImmutableAppearance end, float factor) {
            var sameMatrix = from.ColorMatrix.Equals(end.ColorMatrix) && to.ColorMatrix.Equals(end.ColorMatrix);
            if (sameMatrix && from.Color == end.Color && to.Color == end.Color)
                return;

            if (sameMatrix && end.ColorMatrix.Equals(ColorMatrix.Identity) && result.ColorMatrix.Equals(ColorMatrix.Identity)) {
                result.Color = new Color(
                    result.Color.R + from.Color.R + (to.Color.R - from.Color.R) * factor - end.Color.R,
                    result.Color.G + from.Color.G + (to.Color.G - from.Color.G) * factor - end.Color.G,
                    result.Color.B + from.Color.B + (to.Color.B - from.Color.B) * factor - end.Color.B,
                    result.Color.A + from.Color.A + (to.Color.A - from.Color.A) * factor - end.Color.A
                );

                return;
            }

            // A color is a color matrix too, and only those have something in between a color and a matrix
            var fromMatrix = ColorMatrix.WithColor(from.ColorMatrix, from.Color);
            var toMatrix = ColorMatrix.WithColor(to.ColorMatrix, to.Color);
            var endMatrix = ColorMatrix.WithColor(end.ColorMatrix, end.Color);
            var resultMatrix = ColorMatrix.WithColor(result.ColorMatrix, result.Color);

            ColorMatrix.Interpolate(in fromMatrix, in toMatrix, factor, out var current);
            ColorMatrix.AddDifference(in resultMatrix, in current, in endMatrix, out result.ColorMatrix);
            result.Color = Color.White;
        }
    }

    /// <summary>
    /// Finds what's in between two transforms. Their angle, size and skew are interpolated, so that something keeps its size
    /// while it turns.
    /// </summary>
    /// <param name="from">In [a,d,b,e,c,f] order, as all transforms here</param>
    /// <param name="to">The transform at a <paramref name="factor"/> of 1</param>
    /// <param name="factor">How far to go</param>
    /// <param name="linear">Interpolate each number of the matrix (ANIMATION_LINEAR_TRANSFORM)</param>
    public static float[] InterpolateTransform(float[] from, float[] to, float factor, bool linear) {
        var result = new float[6];
        for (int i = 0; i < 6; i++)
            result[i] = from[i] + (to[i] - from[i]) * factor;

        if (linear)
            return result;

        var (fromAngle, fromX, fromSkew, fromY) = TakeApart(from);
        var (toAngle, toX, toSkew, toY) = TakeApart(to);

        // Something without a size has no angle, so it doesn't turn
        if (fromX == 0 && fromY == 0)
            fromAngle = toAngle;
        else if (toX == 0 && toY == 0)
            toAngle = fromAngle;

        var turn = toAngle - fromAngle;
        if (turn > MathF.PI)
            turn -= 2 * MathF.PI;
        else if (turn < -MathF.PI)
            turn += 2 * MathF.PI;

        // There are two ways to turn halfway around. BYOND takes neither.
        if (MathF.Abs(turn) > MathF.PI - 0.001f)
            return result;

        var (sin, cos) = MathF.SinCos(fromAngle + turn * factor);
        var x = fromX + (toX - fromX) * factor;
        var skew = fromSkew + (toSkew - fromSkew) * factor;
        var y = fromY + (toY - fromY) * factor;

        result[0] = cos * x;
        result[1] = -sin * x;
        result[2] = cos * skew + sin * y;
        result[3] = cos * y - sin * skew;
        return result;
    }

    /// <summary>
    /// Takes a transform apart into a scale along x and y and a skew, and the clockwise angle they're turned by after that
    /// </summary>
    private static (float Angle, float X, float Skew, float Y) TakeApart(float[] transform) {
        float a = transform[0], d = transform[1], b = transform[2], e = transform[3];

        var x = MathF.Sqrt(a * a + d * d);
        if (x < 0.00001f)
            return (b == 0 && e == 0) ? default : (MathF.Atan2(b, e), 0, 0, MathF.Sqrt(b * b + e * e));

        // A mirrored one is mirrored along x if it faces backwards, or else along y
        if (a * e - b * d < 0 && a < -0.00001f)
            x = -x;

        var (cos, sin) = (a / x, -d / x);

        return (MathF.Atan2(sin, cos), x, cos * b - sin * e, sin * b + cos * e);
    }

    /// <summary>
    /// Applies how far <paramref name="current"/> is from <paramref name="end"/> before <paramref name="transform"/>
    /// </summary>
    private static float[] AddTransform(float[] transform, float[] current, float[] end) {
        if (transform.SequenceEqual(end) || !Matrix3x2.Invert(ToMatrix(end), out var fromEnd))
            return current;

        var result = ToMatrix(current) * fromEnd * ToMatrix(transform);
        return [result.M11, result.M12, result.M21, result.M22, result.M31, result.M32];

        static Matrix3x2 ToMatrix(float[] t) => new(t[0], t[1], t[2], t[3], t[4], t[5]);
    }
}
