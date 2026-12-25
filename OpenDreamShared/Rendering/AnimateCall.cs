using System;
using OpenDreamShared.Dream;
using Robust.Shared.Serialization;

namespace OpenDreamShared.Rendering;

/// <summary>
/// A call of animate(), as clients play it
/// </summary>
/// <param name="Number">Later calls have a higher one</param>
/// <param name="Time">The server's time when DM made it</param>
/// <param name="StartAppearanceId">The appearance before it</param>
/// <param name="EndAppearanceId">The appearance because of it. What it animates has this one already.</param>
/// <param name="Duration">How long the animation takes</param>
/// <param name="Easing">A curve, and whether to ease in or out</param>
/// <param name="Loop">How many times to play this and what's chained to it, or -1 to never stop</param>
/// <param name="Flags">The flags argument</param>
/// <param name="Delay">How long to wait first. If it's negative, the animation begins partway through.</param>
/// <param name="Chained">Plays after the one before it. DM may ask for that when there's nothing to play after, but clients are told what it is.</param>
/// <param name="Restart">Goes from the start appearance, even if something's still playing</param>
/// <param name="Filter">Which filter of the end appearance this animates, counted from 1. It's 0 for the vars of what has them.</param>
[Serializable, NetSerializable]
public readonly record struct AnimateCall(
    uint Number,
    TimeSpan Time,
    uint StartAppearanceId,
    uint EndAppearanceId,
    TimeSpan Duration,
    AnimationEasing Easing,
    int Loop,
    AnimationFlags Flags,
    TimeSpan Delay,
    bool Chained,
    bool Restart,
    int Filter
) {
    private static readonly TimeSpan MaxPlayTime = TimeSpan.FromDays(36500);

    public bool IsParallel => (Flags & (AnimationFlags.AnimationParallel | AnimationFlags.AnimationEndNow)) == AnimationFlags.AnimationParallel;
    public bool EndsOthersNow => (Flags & AnimationFlags.AnimationEndNow) != 0;
    public bool IsLinearTransform => (Flags & AnimationFlags.AnimationLinearTransform) != 0;

    /// <summary>When the animation begins</summary>
    public TimeSpan Begin => Time + Delay;

    /// <summary>When this takes the place of the calls before it, if it isn't parallel or chained to them</summary>
    public TimeSpan ReplacesOthersAt => (Delay > TimeSpan.Zero) ? Begin : Time;

    /// <param name="duration">How long a call and what's chained to it take once</param>
    /// <param name="loop">The call's <see cref="Loop"/></param>
    /// <returns>How long all the loops take, or <see cref="TimeSpan.MaxValue"/> if nobody will see the end</returns>
    public static TimeSpan GetPlayTime(TimeSpan duration, int loop) {
        if (duration <= TimeSpan.Zero)
            return TimeSpan.Zero;

        // loop = INFINITY is some 2 billion times, which can be longer than a TimeSpan holds
        var times = Math.Max(loop, 1);
        return (loop < 0 || duration > MaxPlayTime / times) ? TimeSpan.MaxValue : duration * times;
    }
}
