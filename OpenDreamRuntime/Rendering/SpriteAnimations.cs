using System.Linq;
using OpenDreamShared.Dream;
using OpenDreamShared.Rendering;

namespace OpenDreamRuntime.Rendering;

/// <summary>
/// The animate() calls on a sprite that clients still have to play. Clients that come to see the sprite later get them too.
/// </summary>
public sealed class SpriteAnimations {
    /// <summary>
    /// How long to keep what's over. What replaces it may continue from it, and the same tick's other calls come after it.
    /// </summary>
    private static readonly TimeSpan KeepTime = TimeSpan.FromSeconds(1);

    /// <summary>The time of the last call</summary>
    private TimeSpan _lastTime;

    private readonly List<Sequence> _sequences = new();

    /// <summary>The last sequence to be started. It may be over.</summary>
    private Sequence? _last;

    /// <param name="call">The call to add</param>
    /// <param name="start">Its start appearance, which stays registered for as long as it's needed</param>
    /// <param name="end">Its end appearance, likewise</param>
    /// <returns>The call for clients, with what it's chained to and what it goes from worked out</returns>
    public AnimateCall Add(AnimateCall call, ImmutableAppearance start, ImmutableAppearance end) {
        var isLastOver = _last == null || _last.End <= call.Time;
        var isSameTick = _last != null && _lastTime == call.Time;
        _lastTime = call.Time;

        // Animations of a sprite and of its filters play one after another if they're made in the same tick
        if (isSameTick && _last!.Calls[^1].Call.Filter != call.Filter)
            call = call with { Chained = true };

        // One that only jumped to its end can still be the first step of a longer one
        if (call is { Chained: true, IsParallel: false, EndsOthersNow: false } && (!isLastOver || (isSameTick && _last!.Duration == TimeSpan.Zero))) {
            _last!.Calls.Add((call, start, end));
            _last.Duration += call.Duration;
            return call;
        }

        // BYOND doesn't go on from what's showing if DM changed something since
        var isChangedSince = !isLastOver && !isSameTick && !start.Equals(_last!.Calls[^1].End);
        call = call with { Chained = false, Restart = isLastOver || isChangedSince };
        if (!call.IsParallel) {
            foreach (var sequence in _sequences) {
                if (sequence.ReplacedAt > call.ReplacesOthersAt)
                    sequence.ReplacedAt = call.ReplacesOthersAt;
            }
        }

        _last = new Sequence { Calls = { (call, start, end) }, Duration = call.Duration };
        _sequences.Add(_last);
        return call;
    }

    /// <summary>
    /// Forgets the ones that are over
    /// </summary>
    /// <returns>Whether there are any left</returns>
    public bool Prune(TimeSpan now) {
        _sequences.RemoveAll(sequence => (sequence.End < sequence.ReplacedAt ? sequence.End : sequence.ReplacedAt) < now - KeepTime);
        return _sequences.Count > 0;
    }

    public AnimateCall[] GetCalls() {
        return _sequences.SelectMany(sequence => sequence.Calls, (_, call) => call.Call).OrderBy(call => call.Number).ToArray();
    }

    /// <summary>
    /// A call and those chained to it
    /// </summary>
    private sealed class Sequence {
        public readonly List<(AnimateCall Call, ImmutableAppearance Start, ImmutableAppearance End)> Calls = new();

        /// <summary>How long all of it takes once</summary>
        public TimeSpan Duration;

        /// <summary>When a later call takes its place</summary>
        public TimeSpan ReplacedAt = TimeSpan.MaxValue;

        public TimeSpan End {
            get {
                var first = Calls[0].Call;
                var playTime = AnimateCall.GetPlayTime(Duration, first.Loop);

                return (playTime == TimeSpan.MaxValue) ? playTime : first.Begin + playTime;
            }
        }
    }
}
