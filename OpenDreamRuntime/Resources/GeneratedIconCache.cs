using System.Diagnostics.CodeAnalysis;

namespace OpenDreamRuntime.Resources;

/// <summary>
/// Everything done to a <see cref="Objects.DreamIcon"/>, as a chain of steps that compare by value.
/// Every step only refers to immutable resources by ID, so two icons with equal recipes draw the same DMI.
/// </summary>
/// <remarks>Immutable; appending a step makes a new recipe that shares this one as its prefix</remarks>
public sealed class IconRecipe : IEquatable<IconRecipe> {
    /// <summary>
    /// Recipes longer than this aren't worth keeping as cache keys
    /// </summary>
    public const int MaxLength = 64;

    public static readonly IconRecipe Empty = new(null, null);

    public readonly int Length;

    private readonly IconRecipe? _previous;
    private readonly object? _step;
    private readonly int _hash;

    private IconRecipe(IconRecipe? previous, object? step) {
        _previous = previous;
        _step = step;
        Length = (previous?.Length + 1) ?? 0;
        _hash = previous == null ? 0 : HashCode.Combine(previous._hash, step);
    }

    /// <param name="step">The step's key, or null if the step can't be described by one</param>
    /// <returns>The new recipe, or null if it can't be used as a cache key</returns>
    public IconRecipe? Append(object? step) {
        if (step == null || Length >= MaxLength)
            return null;

        return new(this, step);
    }

    public bool Equals(IconRecipe? other) {
        if (other is null || other._hash != _hash || other.Length != Length)
            return false;

        // Both chains have the same length, so they reach a shared prefix (at worst Empty) together
        var a = this;
        var b = other;
        while (!ReferenceEquals(a, b)) {
            if (!Equals(a._step, b._step))
                return false;

            a = a._previous!;
            b = b._previous!;
        }

        return true;
    }

    public override bool Equals(object? obj) => obj is IconRecipe other && Equals(other);

    public override int GetHashCode() => _hash;
}

/// <summary>
/// Icon resources that were generated from an <see cref="IconRecipe"/>, so an icon built the same way again
/// reuses the resource instead of drawing and encoding a new DMI.
/// </summary>
/// <remarks>Holds at most <see cref="Capacity"/> recipes and forgets the least recently used one first</remarks>
public sealed class GeneratedIconCache(int capacity) {
    public readonly int Capacity = capacity;

    public int Count => _entries.Count;
    public long Hits { get; private set; }
    public long Misses { get; private set; }

    private readonly Dictionary<IconRecipe, LinkedListNode<(IconRecipe Recipe, IconResource Icon)>> _entries = new();
    private readonly LinkedList<(IconRecipe Recipe, IconResource Icon)> _recentlyUsed = new();

    public bool TryGet(IconRecipe recipe, [NotNullWhen(true)] out IconResource? icon) {
        if (!_entries.TryGetValue(recipe, out var node)) {
            Misses++;
            icon = null;
            return false;
        }

        MoveToFront(node);
        Hits++;
        icon = node.Value.Icon;
        return true;
    }

    public void Add(IconRecipe recipe, IconResource icon) {
        if (_entries.TryGetValue(recipe, out var existing)) {
            existing.Value = (recipe, icon);
            MoveToFront(existing);
            return;
        }

        if (_entries.Count >= Capacity) {
            var oldest = _recentlyUsed.Last!;

            _recentlyUsed.RemoveLast();
            _entries.Remove(oldest.Value.Recipe);
        }

        _entries.Add(recipe, _recentlyUsed.AddFirst((recipe, icon)));
    }

    public void Clear() {
        _entries.Clear();
        _recentlyUsed.Clear();
    }

    private void MoveToFront(LinkedListNode<(IconRecipe Recipe, IconResource Icon)> node) {
        if (node == _recentlyUsed.First)
            return;

        _recentlyUsed.Remove(node);
        _recentlyUsed.AddFirst(node);
    }
}
