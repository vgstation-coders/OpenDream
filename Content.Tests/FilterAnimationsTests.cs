using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using NUnit.Framework;
using OpenDreamClient.Rendering;
using OpenDreamShared.Dream;
using OpenDreamShared.Rendering;
using Robust.Shared.Maths;

namespace Content.Tests;

/// <summary>
/// animate() on filters. The expected values were read off BYOND 516.1689's client.
/// </summary>
[TestFixture]
public sealed class FilterAnimationsTests {
    private static IEnumerable<Type> FilterTypes => DreamFilter.AllTypes;

    private AppearanceAnimations _animations = default!;

    /// <summary>What DM has</summary>
    private ImmutableAppearance _appearance = default!;

    [SetUp]
    public void SetUp() {
        _animations = new AppearanceAnimations();
        _appearance = new ImmutableAppearance(MutableAppearance.Default, null);
        Set(a => a.Filters.AddRange([Shadow(0), Tint(1)]));
    }

    [Test]
    public void ChainAndLoop() {
        AnimateShadow(0, 50, 200);
        AnimateShadow(0, 50, 50, chained: true);
        AssertShown(25, 100);
        AssertShown(61, 167);
        AssertShown(100, 50);
        Assert.That(_animations.IsEmpty);

        SetUp();
        AnimateShadow(0, 40, 200, loop: -1);
        AnimateShadow(0, 0, 0, chained: true);
        AssertShown(37, 185);
        AssertShown(49, 45);
        AssertShown(40025, 125);
    }

    [Test]
    public void TwoFiltersAtOnce() {
        AnimateShadow(0, 100, 200);
        AnimateTint(0, 100, 0, AnimationFlags.AnimationParallel);
        AssertShown(25, 50, 0.75f);
        AssertShown(100, 200, 0);
    }

    [Test]
    public void AtomAndFilter() {
        AnimateShadow(0, 100, 200);
        Animate(0, 100, 0, a => a.PixelOffset = new(200, 0), AnimationFlags.AnimationParallel);
        AssertShown(49, 98);
        Assert.That(Show(49).PixelOffset.X, Is.EqualTo(98));

        SetUp();
        Animate(0, 100, 0, a => a.PixelOffset = new(200, 0));
        AnimateShadow(30, 50, 200); // The atom's own vars get there in this one's time
        AssertShown(49, 76);
        Assert.That(Show(49).PixelOffset.X, Is.EqualTo(113).Within(1));
    }

    [Test]
    public void ReplacedByTheSameFilter() {
        AnimateShadow(0, 100, 200);
        AnimateShadow(30, 50, 0);
        AssertShown(49, 37);
        AssertShown(80, 0);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ReplacedByAnother(bool byAtom) {
        AnimateShadow(0, 100, 200);
        if (byAtom)
            Animate(30, 50, 0, a => a.PixelOffset = new(200, 0));
        else
            AnimateTint(30, 50, 0);

        AssertShown(37, 60, byAtom ? 1 : 0.86f); // It waits
        AssertShown(79, 60, byAtom ? 1 : 0.02f);
        AssertShown(80, 200, byAtom ? 1 : 0); // And is only then where DM left it
    }

    /// <summary>
    /// The space around the icon only grows in steps if this says so, and moves its edges a little
    /// </summary>
    [Test]
    public void AnimatesFilters() {
        Animate(0, 100, 0, a => a.PixelOffset = new(200, 0));
        Assert.That(_animations.AnimatesFilters, Is.False);

        AnimateShadow(10, 100, 200);
        Assert.That(_animations.AnimatesFilters);

        SetUp();
        AnimateShadow(0, 100, 200);
        Animate(0, 100, 0, a => a.PixelOffset = new(200, 0));
        AssertShown(25, 50); // The atom's animation takes the filter along
        Assert.That(_animations.AnimatesFilters);

        SetUp();
        AnimateShadow(0, 20, 200);
        AnimateShadow(0, 20, 0, chained: true); // It ends where it began
        Assert.That(_animations.AnimatesFilters);
    }

    [Test]
    public void OthersMoveAsTheyLoop() {
        AnimateShadow(0, 40, 200, loop: -1);
        AnimateTint(0, 40, 0, chained: true);
        AssertShown(43, 200, 0.93f);
        AssertShown(103, 200, 0.58f); // Back to where the first step had it
        AssertShown(127, 200, 0.83f);
    }

    [Test]
    public void WrittenWhileAnimating() {
        AnimateShadow(0, 100, 200);
        Set(a => a.Filters[0] = Shadow(100, Color.Blue));
        AssertShown(61, 22);
        Assert.That(((DreamFilterDropShadow)Show(61).Filters[0]).Color, Is.EqualTo(Color.Blue));
        AssertShown(100, 100);
    }

    [Test]
    public void ListChangedWhileAnimating() {
        AnimateShadow(0, 100, 200);
        AnimateTint(0, 100, 0, AnimationFlags.AnimationParallel);
        Set(a => a.Filters.Reverse());
        AssertShown(25, 50, 0.75f);
        Set(a => a.Filters.Insert(0, new DreamFilterBlur { FilterType = "blur" }));
        AssertShown(25, 50, 0.75f);
        Set(a => a.Filters.Add(Shadow(50, Color.Blue)));
        AssertShown(25, 50, 0.75f);
        Assert.That(Show(25).Filters[3], Is.EqualTo(Shadow(50, Color.Blue)), "One that isn't animated moves");

        Set(a => a.Filters.RemoveAll(filter => filter is DreamFilterColor));
        AssertShown(25, 50, null);
        Set(a => a.Filters.Clear());
        Assert.That(Show(25).Filters, Is.Empty);
    }

    [Test]
    public void OneOfSeveralAlikeRemoved() {
        Set(a => a.Filters.Add(Shadow(50, Color.Blue)));
        AnimateShadow(0, 100, 200);
        Set(a => a.Filters.RemoveAt(0));
        AssertShown(25, 50); // The other one stays where it is
    }

    [Test]
    public void SameTypeAndDifferentName() {
        Set(a => a.Filters[0] = Shadow(0) with { FilterName = "a" });
        AnimateShadow(0, 100, 200);
        Set(a => a.Filters[0] = Shadow(100));
        AssertShown(25, 100);
        Set(a => a.Filters[0] = Shadow(100) with { FilterName = "a" });
        AssertShown(25, -50);
    }

    /// <summary>
    /// Every var of every type is halfway when the animation is, or already has its new value if there's nothing in between
    /// </summary>
    [Test]
    public void EveryVar([ValueSource(nameof(FilterTypes))] Type filterType) {
        var before = (DreamFilter)Activator.CreateInstance(filterType)!;
        before.FilterType = filterType.Name;
        var after = before with { };
        var fields = filterType.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly)
            .Where(field => field.Name != "Flags") // animate() has an argument of that name itself
            .ToArray();

        foreach (var field in fields) {
            var values = GetValues(field);

            field.SetValue(before, values.Before);
            field.SetValue(after, values.After);
        }

        Set(a => {
            a.Filters.Clear();
            a.Filters.Add(before);
        });
        Animate(0, 100, 1, a => a.Filters[0] = after);

        var shown = Show(50).Filters[0];
        foreach (var field in fields)
            Assert.That(field.GetValue(shown), Is.EqualTo(GetValues(field).Halfway), field.Name);
        Assert.That(Show(100).Filters[0], Is.EqualTo(after));
        return;

        static (object Before, object After, object Halfway) GetValues(FieldInfo field) {
            if (field.Name is "Space" or "BlendMode")
                return (0f, 2f, 2f);
            if (field.FieldType == typeof(float))
                return (2f, 5f, 3.5f);
            if (field.FieldType == typeof(int))
                return (3, 8, 8);
            if (field.FieldType == typeof(string))
                return ("a", "b", "b");
            if (field.FieldType == typeof(Color))
                return (new Color(1f, 0f, 0.5f, 0f), new Color(0f, 1f, 0.5f), new Color(0.5f, 0.5f, 0.5f, 0.5f));
            if (field.FieldType == typeof(ColorMatrix))
                return (ColorMatrix.Identity, new ColorMatrix(Color.Black), new ColorMatrix(new Color(0.5f, 0.5f, 0.5f)));
            if (field.FieldType == typeof(Matrix3x2))
                return (Matrix3x2.Identity, new Matrix3x2(3, 0, 0, 3, 8, 0), new Matrix3x2(2, 0, 0, 2, 4, 0));

            throw new NotSupportedException($"No values for {field.FieldType}");
        }
    }

    private static DreamFilterDropShadow Shadow(float x, Color? color = null) => new() {
        FilterType = "drop_shadow",
        X = x,
        Color = color ?? Color.Red
    };

    private static DreamFilterColor Tint(float green) => new() {
        FilterType = "color",
        Color = new ColorMatrix(new Color(1, green, 1))
    };

    private void AnimateShadow(float time, float duration, float x, AnimationFlags flags = AnimationFlags.None, bool chained = false, int loop = 0) {
        Animate(time, duration, 1, a => a.Filters[0] = (DreamFilterDropShadow)a.Filters[0] with { X = x }, flags, chained, loop);
    }

    private void AnimateTint(float time, float duration, float green, AnimationFlags flags = AnimationFlags.None, bool chained = false) {
        Animate(time, duration, 2, a => a.Filters[1] = Tint(green), flags, chained);
    }

    /// <summary>Times are in DM's deciseconds</summary>
    private void Animate(float time, float duration, int filter, Action<MutableAppearance> change, AnimationFlags flags = AnimationFlags.None,
        bool chained = false, int loop = 0) {
        var start = _appearance;

        Set(change);
        _animations.Start(start, _appearance, new AnimateCall {
            Time = Deciseconds(time),
            Duration = Deciseconds(duration),
            Loop = loop,
            Flags = flags,
            Chained = chained,
            Filter = filter
        }, Deciseconds(time));
    }

    /// <summary>DM sets vars</summary>
    private void Set(Action<MutableAppearance> change) {
        using var appearance = _appearance.ToMutable();

        change(appearance);
        _appearance = new ImmutableAppearance(appearance, null);
    }

    private ImmutableAppearance Show(float time) => _animations.Apply(_appearance, Deciseconds(time));

    /// <param name="x">That of the first shadow, in pixels</param>
    /// <param name="green">How much of it the color filter keeps, or null if there's no such filter</param>
    private void AssertShown(float time, float x, float? green = 1) {
        var filters = Show(time).Filters;

        Assert.Multiple(() => {
            Assert.That(filters.OfType<DreamFilterDropShadow>().First().X, Is.EqualTo(x).Within(1), $"x at {time}");
            Assert.That(filters.OfType<DreamFilterColor>().FirstOrDefault()?.Color.c22, Is.EqualTo(green).Within(0.01f), $"Green at {time}");
        });
    }

    private static TimeSpan Deciseconds(float time) => TimeSpan.FromMilliseconds(time * 100);
}
