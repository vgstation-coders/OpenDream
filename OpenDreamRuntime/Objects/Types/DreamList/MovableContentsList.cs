using System.Buffers;
using System.Diagnostics.CodeAnalysis;

namespace OpenDreamRuntime.Objects.Types;

// mob.contents, obj.contents list
public sealed class MovableContentsList(DreamObjectDefinition listDef, DreamObjectMovable owner) : DreamList(listDef) {
    /// <summary>
    /// What's in the owner, in the order it went in. Null until something does, as most movables never hold anything.
    /// </summary>
    private List<DreamObjectMovable>? _movables;

    public DreamObjectMovable? First => _movables is { Count: > 0 } ? _movables[0] : null;

    /// <summary>
    /// Keeps the list up to date. Only for <see cref="DreamObjectMovable.SetLoc"/>, which everything that changes
    /// this list goes through.
    /// </summary>
    public void OnEntered(DreamObjectMovable movable) {
        (_movables ??= new(1)).Add(movable);
    }

    /// <inheritdoc cref="OnEntered"/>
    public void OnExited(DreamObjectMovable movable) {
        _movables?.Remove(movable);
    }

    /// <summary>
    /// Replaces the contents, as <c>contents = list(...)</c> does. They end up in the order of the given list.
    /// Anything but a list only takes out what's in here.
    /// </summary>
    public void SetContents(DreamValue value) {
        DreamValue[] values = [];
        var count = 0;
        if (value.TryGetValueAsDreamList(out var list))
            count = list.RentElementsCopy(out values);

        // The given list may be these contents, and what's in here may have nothing but its loc to keep it
        for (int i = 0; i < count; i++)
            values[i].IncRef();

        try {
            // BYOND goes on until something that can't be in here, and has what was in here taken out by then
            var validCount = 0;
            HashSet<DreamObjectMovable> newContents = new(count);
            while (validCount < count && TryGetMovable(values[validCount], out var movable)) {
                newContents.Add(movable);
                validCount++;
            }

            TakeOut(1, GetLength() + 1, except: newContents);
            for (int i = 0; i < validCount; i++)
                Add(values[i]);

            if (validCount < count)
                throw new DMException($"Cannot add {values[validCount]} to movable contents");
        } finally {
            if (count > 0)
                ReleaseRented(values, count);
        }
    }

    /// <summary>
    /// Takes out what's from start up to end, except for some
    /// </summary>
    private void TakeOut(int start, int end, HashSet<DreamObjectMovable>? except = null) {
        if (_movables == null || end <= start)
            return;

        var count = 0;
        var removed = ArrayPool<DreamValue>.Shared.Rent(end - start);
        for (int i = start; i < end; i++) {
            var movable = _movables[i - 1];
            if (except?.Contains(movable) is true)
                continue;

            movable.IncRef();
            removed[count++] = new(movable);
        }

        for (int i = 0; i < count; i++)
            Remove(removed[i]);

        // Losing their loc can delete them. Their Del() comes once all of them are out, as in BYOND.
        ReleaseRented(removed, count);
    }

    public override DreamValue GetElement(DreamValue key) {
        if (!key.TryGetValueAsInteger(out var index))
            throw new DMException($"Invalid index into movable contents list: {key}");
        if (_movables == null || index < 1 || index > _movables.Count)
            throw new DMException($"Out of bounds index on movable contents list: {index}");

        var movable = _movables[index - 1];
        movable.IncRef();
        return new DreamValue(movable);
    }

    [Obsolete("Deprecated. Use Enumerate() or ToArray() instead.")]
    public override List<DreamValue> CopyKeys() {
        List<DreamValue> keys = new(GetLength());

        if (_movables != null) {
            foreach (var movable in _movables)
                keys.Add(new(movable));
        }

        return keys;
    }

    /// <remarks>
    /// Goes over a copy: putting what's in here in another movable takes it out of this list
    /// </remarks>
    public override IEnumerable<DreamValue> Enumerate() {
        return GetLength() > 0 ? CopyKeys() : [];
    }

    /// <remarks>
    /// Without the copy that <see cref="Enumerate"/> makes
    /// </remarks>
    public override int RentElementsCopy(out DreamValue[] buffer) {
        var count = GetLength();

        buffer = ArrayPool<DreamValue>.Shared.Rent(count);
        for (int i = 0; i < count; i++)
            buffer[i] = new(_movables![i]);

        return count;
    }

    public override int FindIndex(DreamValue value, int start = 1, int end = 0) {
        if (!ContainsKey(value) || !value.TryGetValueAsDreamObject<DreamObjectMovable>(out var movable))
            return 0;

        var index = _movables!.IndexOf(movable) + 1;
        return (index >= start && (end <= 0 || index < end)) ? index : 0;
    }

    public override void Set(DreamValue key, DreamValue value, bool allowGrowth = false) {
        throw new DMException("Cannot set an index of movable contents list");
    }

    private static bool TryGetMovable(DreamValue value, [NotNullWhen(true)] out DreamObjectMovable? movable) {
        return value.TryGetValueAsDreamObject(out movable) && !movable.Deleted;
    }

    public override void Add(DreamValue value) {
        if (!TryGetMovable(value, out var movable))
            throw new DMException($"Cannot add {value} to movable contents");

        movable.SetLoc(owner);
    }

    public override void Insert(int index, DreamValue value) {
        Add(value); // BYOND puts it last, whatever the index
    }

    public override void Remove(DreamValue value) {
        // Removing something that isn't in the list, such as null, does nothing
        if (!value.TryGetValueAsDreamObject<DreamObjectMovable>(out var movable))
            return;
        if (movable.Loc != owner)
            return; // This object wasn't in our contents to begin with

        movable.SetLoc(null);
    }

    public override bool ContainsKey(DreamValue value) {
        if (!value.TryGetValueAsDreamObject<DreamObjectMovable>(out var dreamObject))
            return false;

        return dreamObject.Loc == owner;
    }

    public override void Cut(int start = 1, int end = 0) {
        ArgumentOutOfRangeException.ThrowIfNegative(start);

        if (start == 0) start = 1;
        if (end == 0 || end > GetLength() + 1) end = GetLength() + 1;

        TakeOut(start, end);
    }

    public override void Resize(int size) {
        if (size > GetLength())
            throw new DMException("Cannot make a movable contents list longer by setting its len");

        Cut(Math.Max(size, 0) + 1);
    }

    public override int GetLength() {
        return _movables?.Count ?? 0;
    }
}
