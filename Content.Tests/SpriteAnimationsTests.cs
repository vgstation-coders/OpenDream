using System;
using System.Linq;
using NUnit.Framework;
using OpenDreamRuntime.Rendering;
using OpenDreamShared.Dream;
using OpenDreamShared.Rendering;

namespace Content.Tests;

/// <summary>
/// Which animate() calls a client gets when it comes to see a sprite
/// </summary>
[TestFixture]
public sealed class SpriteAnimationsTests {
    private static readonly ImmutableAppearance Appearance = new(MutableAppearance.Default, null);

    /// <summary>Not what the last call left it as</summary>
    private static readonly ImmutableAppearance ChangedAppearance = GetChangedAppearance();

    private SpriteAnimations _animations = default!;
    private uint _count;

    [SetUp]
    public void SetUp() {
        _animations = new();
        _count = 0;
    }

    [Test]
    public void LoopsAreKeptUntilReplaced() {
        Animate(0, 2, loop: -1);
        Animate(0, 2, chained: true);
        AssertKept(1000, 1, 2);

        Animate(1000, 5);
        AssertKept(1000.5, 1, 2, 3); // This may go on from it
        AssertKept(1003, 3);
        AssertKept(1010);
    }

    [Test]
    public void InfinityLoops() {
        Animate(0, 600, loop: int.MaxValue); // These take longer than a TimeSpan can be
        AssertKept(100000, 1);
    }

    [Test]
    public void ChainsAreKeptWhole() {
        Animate(0, 2);
        Animate(1, 2, chained: true);
        Animate(1, 20, flags: AnimationFlags.AnimationParallel, chained: true);
        AssertKept(3, 1, 2, 3);
        AssertKept(6, 3);

        Animate(30, 1, chained: true); // There's nothing left for this to come after
        AssertKept(30.5, 4);
    }

    [Test]
    public void NothingIsChainedToAnOlderOne() {
        Animate(0, 2, loop: -1);
        Animate(0, 2, flags: AnimationFlags.AnimationParallel, chained: true);
        AssertKept(5, 1);

        Animate(5, 2, chained: true); // After the last one, which is over, and not after the loop
        AssertKept(7.5, 3);
    }

    [Test]
    public void DelayedOnesReplaceOthersLater() {
        Animate(0, 100);
        Animate(1, 2, delay: 10);
        AssertKept(8, 1, 2);
        AssertKept(12.5, 2);
        AssertKept(15);
    }

    [Test]
    public void EndNow() {
        Animate(0, 2, loop: -1);
        Animate(5, 10, flags: AnimationFlags.AnimationEndNow);
        AssertKept(7, 2);
    }

    [Test]
    public void ContinuesWhatIsShown() {
        Animate(0, 6);
        Animate(3, 6);
        Assert.That(Last.Restart, Is.False);

        Animate(9, 6);
        Assert.That(Last.Restart, Is.True, "The one before it ended on that very tick");

        Animate(10, 6, start: ChangedAppearance);
        Assert.That(Last.Restart, Is.True, "DM set something in between");
        Assert.That(Last.StartAppearanceId, Is.EqualTo(4));
    }

    [Test]
    public void ChangedBetweenTwoInOneTick() {
        Animate(0, 6);
        Animate(0, 5, start: ChangedAppearance);
        Assert.That(Last.Restart, Is.False); // Clients work out where this goes from
    }

    [Test]
    public void ChainedToAJump() {
        Animate(0, 0, loop: -1);
        Animate(0, 1, chained: true);
        Assert.That(Last.Chained, Is.True);
        AssertKept(1000, 1, 2);

        Animate(1000, 0);
        Animate(1001, 2, chained: true); // It's been there for a while
        Assert.That(Last.Chained, Is.False);
        AssertKept(1003.5, 4);
    }

    [Test]
    public void OthersInOneTickAreChained() {
        Animate(0, 5, filter: 1);
        Animate(0, 5, filter: 2);
        Assert.That(Last.Chained, Is.True);
        Animate(0, 5);
        Assert.That(Last.Chained, Is.True);
        Animate(0, 5);
        Assert.That(Last.Chained, Is.False, "This one takes the place of the one before it");
        AssertKept(5.5, 4);

        Animate(10, 5, filter: 1);
        Animate(10, 5, AnimationFlags.AnimationParallel, filter: 2);
        Assert.That(Last.Chained, Is.False);
        Animate(11, 5, filter: 1);
        Assert.That(Last.Chained, Is.False, "Those were made in another tick");
        Animate(11, 5, AnimationFlags.AnimationEndNow, filter: 2);
        Assert.That(Last.Chained, Is.False);
    }

    private static ImmutableAppearance GetChangedAppearance() {
        using var appearance = Appearance.ToMutable();

        appearance.Alpha = 100;
        return new ImmutableAppearance(appearance, null);
    }

    private AnimateCall Last => _animations.GetCalls()[^1];

    private void Animate(double time, double duration, AnimationFlags flags = AnimationFlags.None, double delay = 0, int loop = 0, bool chained = false,
        ImmutableAppearance? start = null, int filter = 0) {
        _animations.Add(new AnimateCall {
            Number = ++_count,
            StartAppearanceId = _count,
            Time = TimeSpan.FromSeconds(time),
            Duration = TimeSpan.FromSeconds(duration),
            Flags = flags,
            Delay = TimeSpan.FromSeconds(delay),
            Loop = loop,
            Chained = chained,
            Filter = filter
        }, start ?? Appearance, Appearance);
    }

    private void AssertKept(double time, params int[] numbers) {
        Assert.That(_animations.Prune(TimeSpan.FromSeconds(time)), Is.EqualTo(numbers.Length > 0));
        Assert.That(_animations.GetCalls().Select(call => (int)call.Number), Is.EqualTo(numbers), $"At {time}");
    }
}
