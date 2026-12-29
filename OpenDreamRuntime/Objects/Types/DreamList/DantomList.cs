using System.Buffers;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using JetBrains.Annotations;
using OpenDreamRuntime.Procs;

namespace OpenDreamRuntime.Objects.Types;

/// <summary>
///  The /list type.
/// </summary>
[Virtual]
public class DantomList : DreamEagerList {
    public override bool IsAssociative => _associativeValues is { Count: > 0 };

    private Dictionary<DreamValue, DreamValue>? _associativeValues;

    public DantomList(DreamObjectDefinition listDef, int size) : base(listDef, size) {
    }

    /// <summary>
    /// Create a new DreamList using an existing list of values (does not copy them)
    /// </summary>
    public DantomList(DreamObjectDefinition listDef, List<DreamValue> values, Dictionary<DreamValue, DreamValue>? associativeValues) : base(listDef, values) {
        _associativeValues = associativeValues;

        if (_associativeValues != null) {
            foreach (var assocValue in _associativeValues.Values) {
                assocValue.IncRef();
            }
        }

        UpdateTracyContentsMemory();
    }

    protected override void ReleaseAll() {
        var associations = _associativeValues;
        _associativeValues = null;

        base.ReleaseAll();
        if (associations != null) {
            foreach (var assocValue in associations.Values)
                assocValue.DecRef();
        }
    }

    /// <summary>
    /// Whether a key can have an associated value in a normal list. Numbers are indices there, so only an alist can have
    /// them as keys. BYOND adds them without their value to a normal list.
    /// </summary>
    public static bool CanHoldAssociation(DreamValue key) {
        return key.Type != DreamValue.DreamValueType.Float;
    }

    public override IEnumerable<KeyValuePair<DreamValue, DreamValue>> EnumerateLoosePairs() {
        foreach (var value in Elements) {
            if (_associativeValues?.TryGetValue(value, out var associativeValue) is true) {
                yield return new(value, associativeValue);
            } else {
                yield return new(value, DreamValue.Null);
            }
        }
    }

    public Dictionary<DreamValue, DreamValue> CopyPairs() {
        if (_associativeValues is null)
            return new();

        return new(_associativeValues);
    }

    public override Dictionary<DreamValue, DreamValue> GetTightPairs() {
        return _associativeValues ??= new Dictionary<DreamValue, DreamValue>();
    }

    public override IEnumerable<KeyValuePair<DreamValue, DreamValue>> EnumerateTightPairs() {
        return GetTightPairs();
    }

    public override Dictionary<DreamValue, DreamValue>? GetAssociationsOrNull() {
        return _associativeValues is { Count: > 0 } ? _associativeValues : null;
    }

    [MustDisposeResource]
    public override DreamValue GetElement(DreamValue key) {
        if (key.TryGetValueAsInteger(out int keyInteger)) {
            var value = Elements[keyInteger - 1]; //1-indexed

            value.IncRef();
            return value;
        }

        if (_associativeValues?.TryGetValue(key, out DreamValue assocValue) is true) {
            assocValue.IncRef();
            return assocValue;
        }

        return DreamValue.Null;
    }

    public override bool TryGetElementByKey(DreamValue key, [MustDisposeResource] out DreamValue value) {
        if (_associativeValues is null) {
            value = default;
            return false;
        }

        if (_associativeValues.TryGetValue(key, out var associatedValue)) {
            value = associatedValue;
            value.IncRef();
            return true;
        }

        value = default;
        return false;
    }

    public override void Set(DreamValue key, DreamValue value, bool allowGrowth = false) {
        if (key.TryGetValueAsInteger(out int keyInteger)) {
            if (allowGrowth && keyInteger == Elements.Count + 1) {
                value.IncRef();
                Elements.Add(value);
            } else {
                var oldValue = Elements[keyInteger - 1];

                // BYOND drops the association of an element that is overwritten by index.
                // It does so when the same value is written back, and when the list holds the value a second time.
                DreamValue oldAssociation = DreamValue.Null;
                _associativeValues?.Remove(oldValue, out oldAssociation);

                value.IncRef();
                Elements[keyInteger - 1] = value;

                // Release the old values only once the list is in its new state: that can delete them,
                // and their Del() may change this list
                oldAssociation.DecRef();
                oldValue.DecRef();
            }
        } else {
            _associativeValues ??= new Dictionary<DreamValue, DreamValue>(1);
            value.IncRef();

            if (_associativeValues.TryGetValue(key, out var oldValue)) {
                // A key with an association is always in the list, so there is no need to search for it.
                // Everything that takes an element out of the list drops its association.
                _associativeValues[key] = value;
                oldValue.DecRef(); // Once the new value is stored, as above
            } else {
                if (FindLastElementIndex(key) == -1) {
                    Elements.Add(key);
                    key.IncRef();
                }

                _associativeValues[key] = value;
            }
        }

        UpdateTracyContentsMemory();
    }

    public override void Remove(DreamValue value) {
        int valueIndex = FindLastElementIndex(value);

        if (valueIndex != -1) {
            var element = Elements[valueIndex];
            DreamValue associatedValue = DreamValue.Null;
            _associativeValues?.Remove(value, out associatedValue);
            Elements.RemoveAt(valueIndex);

            // Released once they are out of the list, as in Set()
            associatedValue.DecRef();
            element.DecRef();
        }

        UpdateTracyContentsMemory();
    }

    public override bool ElementHasAssociation(DreamValue value) {
        return _associativeValues != null && _associativeValues.ContainsKey(value);
    }

    public override void Cut(int start = 1, int end = 0) {
        start = start switch {
            < 0 => throw new ArgumentOutOfRangeException(nameof(start), start, "Parameter start is less than zero."),
            0 => 1,
            _ => start
        };
        if (end == 0 || end > (Elements.Count + 1)) end = Elements.Count + 1;

        if (end <= start)
            return;

        // Take the elements and their associations out of the list, then release them
        var count = end - start;
        DreamValue[]? associations = null;
        int associationCount = 0;
        if (_associativeValues is { Count: > 0 }) {
            associations = ArrayPool<DreamValue>.Shared.Rent(count);
            foreach (var key in ElementsSpan.Slice(start - 1, count)) {
                if (_associativeValues.Remove(key, out var assocValue))
                    associations[associationCount++] = assocValue;
            }
        }

        var elements = CutElements(start, count);
        UpdateTracyContentsMemory();

        ReleaseRented(elements, count);
        if (associations != null)
            ReleaseRented(associations, associationCount);
    }

    public override void Swap(int index1, int index2) {
        // Swap() keeps both elements' associations, which setting an element by index would drop
        (Elements[index1 - 1], Elements[index2 - 1]) = (Elements[index2 - 1], Elements[index1 - 1]);
    }

    #if TOOLS
    protected override int TracyContentsCount => Elements.Count + (_associativeValues?.Count ?? 0);
    #endif

    #region Operators

    public override DreamValue OperatorAppend(DreamValue b) {
        if (b.TryGetValueAsDreamList(out var bList)) {
            if (bList is DreamEagerList plainList && bList.GetAssociationsOrNull() == null) {
                AddElements(plainList.ElementsSpan);
            } else {
                // A copy: replacing an associated value can delete the old one, and its Del() may change the lists
                var keys = bList.CopyKeys();
                foreach (var key in keys)
                    AddFrom(bList, key);
            }
        } else {
            Add(b);
        }

        IncRef();
        return new DreamValue(this);
    }

    public override DreamValue OperatorCombine(DreamValue b, DMProcState state) {
        if (b.TryGetValueAsDreamList(out var bList)) {
            if (bList != this)
                Combine(bList);
        } else if (!ContainsKey(b)) {
            Add(b);
        }

        IncRef();
        return new DreamValue(this);
    }

    /// <summary>
    /// Adds the items of another list that this list doesn't have yet. Like BYOND, this counts repeats: if a value is here
    /// once and three times in the other list, its first two there are added.
    /// Only a key that wasn't here at all brings its associated value.
    /// </summary>
    private void Combine(DreamList other) {
        const int maxCompared = 8; // Up to this many items, comparing them is faster than a dictionary

        var length = Elements.Count;
        var count = other.RentElementsCopy(out var added);
        var missing = count > maxCompared ? CountMissing(added.AsSpan(0, count)) : null;

        for (int i = 0; i < count; i++) {
            var key = added[i];
            bool isNew;

            if (missing != null) {
                ref var entry = ref CollectionsMarshal.GetValueRefOrNullRef(missing, key);
                if (entry.Count <= 0)
                    continue;

                entry.Count--;
                isNew = entry.IsNew;
            } else {
                var mine = ElementsSpan[..length];
                var rest = added.AsSpan(i + 1, count - i - 1);

                isNew = !mine.Contains(key);
                if (!isNew && (!rest.Contains(key) || mine.Count(key) > rest.Count(key)))
                    continue;
            }

            if (isNew)
                AddFrom(other, key);
            else
                Add(key);
        }

        ArrayPool<DreamValue>.Shared.Return(added, clearArray: true);
    }

    /// <summary>
    /// Counts how many more of each value there are in the given values than in this list, and whether this list has none.
    /// Deleted objects among the given values become null.
    /// </summary>
    private Dictionary<DreamValue, (int Count, bool IsNew)> CountMissing(Span<DreamValue> values) {
        var missing = new Dictionary<DreamValue, (int Count, bool IsNew)>(values.Length);

        foreach (ref var value in values) {
            if (value.IsNull)
                value = DreamValue.Null; // A deleted object equals null, but has another hash code

            ref var entry = ref CollectionsMarshal.GetValueRefOrAddDefault(missing, value, out _);
            entry.Count++;
            entry.IsNew = true;
        }

        foreach (var element in ElementsSpan) {
            ref var entry = ref CollectionsMarshal.GetValueRefOrNullRef(missing, element.IsNull ? DreamValue.Null : element);
            if (Unsafe.IsNullRef(ref entry))
                continue;

            entry.Count--;
            entry.IsNew = false;
        }

        return missing;
    }

    /// <summary>
    /// Adds elements to the end. They can be this list's own.
    /// </summary>
    private void AddElements(ReadOnlySpan<DreamValue> elements) {
        foreach (var element in elements)
            element.IncRef();

        Elements.AddRange(elements);
        UpdateTracyContentsMemory();
    }

    /// <summary>
    /// Adds a key of another list to the end, with the value it has there. That replaces the value it has here.
    /// </summary>
    private void AddFrom(DreamList other, DreamValue key) {
        Add(key);

        if (CanHoldAssociation(key) && other.TryGetElementByKey(key, out var assocValue)) {
            _associativeValues ??= new();

            ref var slot = ref CollectionsMarshal.GetValueRefOrAddDefault(_associativeValues, key, out _);
            var oldAssocValue = slot;
            slot = assocValue; // Takes over the reference TryGetElementByKey() gave
            oldAssocValue.DecRef(); // Once the new value is stored, as in Set()
        }
    }

    #endregion Operators
}
