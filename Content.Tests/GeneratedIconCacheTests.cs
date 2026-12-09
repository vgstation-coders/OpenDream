using System;
using NUnit.Framework;
using OpenDreamRuntime.Resources;

namespace Content.Tests;

/// <summary>
/// The keys and bookkeeping of <see cref="GeneratedIconCache"/>
/// </summary>
[TestFixture]
public sealed class GeneratedIconCacheTests {
    private static IconRecipe Recipe(params object[] steps) {
        var recipe = IconRecipe.Empty;
        foreach (var step in steps)
            recipe = recipe.Append(step)!;

        return recipe;
    }

    [Test]
    public void RecipesWithEqualStepsAreEqual() {
        var a = Recipe(("insert", 4), ("blend", "#ff0000"));
        var b = Recipe(("insert", 4), ("blend", "#ff0000"));

        Assert.That(a, Is.Not.SameAs(b));
        Assert.That(a, Is.EqualTo(b));
        Assert.That(a.GetHashCode(), Is.EqualTo(b.GetHashCode()));
    }

    [Test]
    public void RecipesWithDifferentStepsAreNotEqual() {
        var red = Recipe(("insert", 4), ("blend", "#ff0000"));

        Assert.That(Recipe(("insert", 4), ("blend", "#00ff00")), Is.Not.EqualTo(red));
        Assert.That(Recipe(("insert", 5), ("blend", "#ff0000")), Is.Not.EqualTo(red));
        Assert.That(Recipe(("blend", "#ff0000"), ("insert", 4)), Is.Not.EqualTo(red));
        Assert.That(Recipe(("insert", 4)), Is.Not.EqualTo(red));
        Assert.That(Recipe(("insert", 4), ("blend", "#ff0000"), ("blend", "#ff0000")), Is.Not.EqualTo(red));
    }

    [Test]
    public void AppendingLeavesTheRecipeAlone() {
        var shared = Recipe(("insert", 4));
        var red = shared.Append(("blend", "#ff0000"));
        var green = shared.Append(("blend", "#00ff00"));

        Assert.That(shared, Is.EqualTo(Recipe(("insert", 4))));
        Assert.That(red, Is.EqualTo(Recipe(("insert", 4), ("blend", "#ff0000"))));
        Assert.That(green, Is.Not.EqualTo(red));
    }

    [Test]
    public void StepsWithoutKeysOrTooManyStepsMakeNoRecipe() {
        Assert.That(IconRecipe.Empty.Append(null), Is.Null);

        var recipe = IconRecipe.Empty;
        for (int i = 0; i < IconRecipe.MaxLength; i++)
            recipe = recipe.Append(i)!;

        Assert.That(recipe.Length, Is.EqualTo(IconRecipe.MaxLength));
        Assert.That(recipe.Append(0), Is.Null);
    }

    [Test]
    public void CacheForgetsTheLeastRecentlyUsedRecipe() {
        var cache = new GeneratedIconCache(2);
        var first = new IconResource(1, Array.Empty<byte>());
        var second = new IconResource(2, Array.Empty<byte>());
        var third = new IconResource(3, Array.Empty<byte>());

        cache.Add(Recipe(1), first);
        cache.Add(Recipe(2), second);
        Assert.That(cache.TryGet(Recipe(1), out var found), Is.True);
        Assert.That(found, Is.SameAs(first));

        cache.Add(Recipe(3), third); // The second is now the least recently used
        Assert.That(cache.Count, Is.EqualTo(2));
        Assert.That(cache.TryGet(Recipe(2), out _), Is.False);
        Assert.That(cache.TryGet(Recipe(1), out found), Is.True);
        Assert.That(found, Is.SameAs(first));
        Assert.That(cache.TryGet(Recipe(3), out found), Is.True);
        Assert.That(found, Is.SameAs(third));
        Assert.That(cache.Hits, Is.EqualTo(3));
        Assert.That(cache.Misses, Is.EqualTo(1));

        cache.Clear();
        Assert.That(cache.Count, Is.Zero);
        Assert.That(cache.TryGet(Recipe(1), out _), Is.False);
    }
}
