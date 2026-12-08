using System.Buffers;
using OpenDreamRuntime.Objects;
using OpenDreamRuntime.Objects.Types;

namespace OpenDreamRuntime.Procs;

public interface IDreamValueEnumerator : IDisposable {
    /// <summary>
    /// Perform the next enumeration, used to advance the state of many types of loops.
    /// </summary>
    /// <param name="state">The proc state that is executing this</param>
    /// <param name="reference">The var to assign the output to</param>
    /// <param name="assocReference">The var to assign an associated value to, for use by key-value pair loops</param>
    /// <returns>Whether the enumeration succeeded or not</returns>
    public bool Enumerate(DMProcState state, DreamReference reference, DreamReference assocReference);
}

/// <summary>
/// Enumerates a range of numbers with a given step
/// <code>for (var/i in 1 to 10 step 2)</code>
/// </summary>
internal sealed class DreamValueRangeEnumerator(float rangeStart, float rangeEnd, float step) : IDreamValueEnumerator {
    private float _current = rangeStart - step;

    public bool Enumerate(DMProcState state, DreamReference reference, DreamReference assocReference) {
        _current += step;

        bool successful = (step > 0) ? _current <= rangeEnd : _current >= rangeEnd;
        if (successful) { // Only assign if it was successful
            state.AssignReference(reference, new DreamValue(_current));
            state.AssignReference(assocReference, DreamValue.Null);
        }

        return successful;
    }

    public void Dispose() { }
}

/// <summary>
/// Enumerates over an IEnumerable of DreamObjects, possibly filtering for a certain type
/// </summary>
internal sealed class DreamObjectEnumerator(IEnumerable<DreamObject> dreamObjects, TreeEntry? filterType = null) : IDreamValueEnumerator {
    private readonly IEnumerator<DreamObject> _dreamObjectEnumerator = dreamObjects.GetEnumerator();

    public bool Enumerate(DMProcState state, DreamReference reference, DreamReference assocReference) {
        bool success = _dreamObjectEnumerator.MoveNext();

        while(success && _dreamObjectEnumerator.Current.Deleted) //skip over deleted
            success = _dreamObjectEnumerator.MoveNext();

        if (filterType != null) {
            while (success && (_dreamObjectEnumerator.Current.Deleted || !_dreamObjectEnumerator.Current.IsSubtypeOf(filterType))) {
                success = _dreamObjectEnumerator.MoveNext();
            }
        }

        // Assign regardless of success
        state.AssignReference(reference, success ? new DreamValue(_dreamObjectEnumerator.Current) : DreamValue.Null);
        state.AssignReference(assocReference, DreamValue.Null);
        return success;
    }

    public void Dispose() {
        _dreamObjectEnumerator.Dispose();
    }
}

/// <summary>
/// The copy of a list that a for-in loop iterates over, like BYOND's: changes to the list during the loop don't affect it.
/// The copy holds a reference to each element and associated value, so an element removed from the list by the loop body
/// isn't garbage collected before the loop reaches it.
/// The arrays are rented from <see cref="ArrayPool{T}.Shared"/> and returned by <see cref="Release"/>, instead of every loop allocating its own.
/// </summary>
internal struct ListSnapshot {
    private static ArrayPool<DreamValue> Pool => ArrayPool<DreamValue>.Shared;

    /// <summary>The list's elements. Only the first <see cref="Count"/> are used.</summary>
    public DreamValue[] Values;

    /// <summary>The value associated with each element, or null if the list has no associations.</summary>
    public DreamValue[]? AssocValues;

    public int Count;

    public static ListSnapshot Take(IDreamList list) {
        var snapshot = new ListSnapshot();

        switch (list) {
            case DreamAssocList assocList: {
                var pairs = assocList.GetPairs();

                snapshot.Count = pairs.Count;
                snapshot.Values = Pool.Rent(pairs.Count);
                snapshot.AssocValues = Pool.Rent(pairs.Count);

                int i = 0;
                foreach (var pair in pairs) {
                    snapshot.Values[i] = pair.Key;
                    snapshot.AssocValues[i] = pair.Value;
                    i++;
                }

                break;
            }
            case DreamList dreamList:
                snapshot.Count = dreamList.RentElementsCopy(out snapshot.Values);

                // Matches DreamList.CopyPairs(), which only covers associations kept in the list itself
                var associations = dreamList.GetAssociationsOrNull();
                if (associations != null) {
                    snapshot.AssocValues = Pool.Rent(snapshot.Count);
                    for (int i = 0; i < snapshot.Count; i++)
                        snapshot.AssocValues[i] = associations.GetValueOrDefault(snapshot.Values[i], DreamValue.Null);
                }

                break;
            default:
                snapshot.Count = RentCopy(list.Enumerate(), 16, out snapshot.Values);
                if (list.IsAssociative) {
                    var pairsCopy = list.CopyPairs();

                    snapshot.AssocValues = Pool.Rent(snapshot.Count);
                    for (int i = 0; i < snapshot.Count; i++)
                        snapshot.AssocValues[i] = pairsCopy.GetValueOrDefault(snapshot.Values[i], DreamValue.Null);
                }

                break;
        }

        for (int i = 0; i < snapshot.Count; i++)
            snapshot.Values[i].IncRef();
        if (snapshot.AssocValues != null) {
            for (int i = 0; i < snapshot.Count; i++)
                snapshot.AssocValues[i].IncRef();
        }

        return snapshot;
    }

    /// <summary>
    /// Copies the values into an array rented from the pool, growing it as needed
    /// </summary>
    /// <returns>The amount of values copied</returns>
    public static int RentCopy(IEnumerable<DreamValue> values, int sizeHint, out DreamValue[] buffer) {
        buffer = Pool.Rent(Math.Max(sizeHint, 1));

        int count = 0;
        foreach (var value in values) {
            if (count == buffer.Length) {
                var bigger = Pool.Rent(buffer.Length * 2);

                Array.Copy(buffer, bigger, count);
                Array.Clear(buffer, 0, count);
                Pool.Return(buffer);
                buffer = bigger;
            }

            buffer[count++] = value;
        }

        return count;
    }

    /// <summary>
    /// Drops the references held on values from <paramref name="firstValue"/> on and on every associated value,
    /// then returns the arrays to the pool
    /// </summary>
    public void Release(int firstValue) {
        var values = Values;
        var assocValues = AssocValues;
        var count = Count;
        if (values == null)
            return;

        // Clear our fields first, so the snapshot can't be released twice
        Values = null!;
        AssocValues = null;
        Count = 0;

        // Dropping a reference can delete an object, and run its Del()
        for (int i = firstValue; i < count; i++)
            values[i].Dispose();
        if (assocValues != null) {
            for (int i = 0; i < count; i++)
                assocValues[i].Dispose();

            Array.Clear(assocValues, 0, count);
            if (assocValues.Length > 0) // Rent(0) gives Array.Empty(), which isn't the pool's
                Pool.Return(assocValues);
        }

        Array.Clear(values, 0, count);
        if (values.Length > 0)
            Pool.Return(values);
    }
}

/// <summary>
/// Enumerates over a copy of a list
/// <code>for (var/i in list(1, 2, 3))</code>
/// </summary>
internal sealed class DreamValueArrayEnumerator(ListSnapshot snapshot) : IDreamValueEnumerator {
    private ListSnapshot _snapshot = snapshot;
    private int _current = -1;

    public bool Enumerate(DMProcState state, DreamReference reference, DreamReference assocReference) {
        _current++;

        bool success = _current < _snapshot.Count;
        var value = success ? _snapshot.Values[_current] : DreamValue.Null;

        // Assign regardless of success
        state.AssignReference(reference, value);
        if (assocReference != DreamReference.NoRef)
            state.AssignReference(assocReference, (success && _snapshot.AssocValues != null) ? _snapshot.AssocValues[_current] : DreamValue.Null);
        return success;
    }

    public void Dispose() {
        _snapshot.Release(0);
    }
}

/// <summary>
/// Enumerates over a copy of a list, filtering for a certain type
/// <code>for (var/obj/item/I in contents)</code>
/// </summary>
internal sealed class FilteredDreamValueArrayEnumerator(ListSnapshot snapshot, TreeEntry filterType) : IDreamValueEnumerator {
    private ListSnapshot _snapshot = snapshot;
    private int _current = -1;

    public bool Enumerate(DMProcState state, DreamReference reference, DreamReference assocReference) {
        do {
            _current++;
            if (_current >= _snapshot.Count) {
                state.AssignReference(reference, DreamValue.Null);
                state.AssignReference(assocReference, DreamValue.Null);
                return false;
            }

            DreamValue value = _snapshot.Values[_current];
            if (value.TryGetValueAsDreamObject(out var dreamObject) && (dreamObject?.IsSubtypeOf(filterType) ?? false)) {
                state.AssignReference(reference, value);
                if (assocReference != DreamReference.NoRef)
                    state.AssignReference(assocReference, _snapshot.AssocValues?[_current] ?? DreamValue.Null);
                value.Dispose();
                return true;
            } else {
                value.Dispose();
            }
        } while (true);
    }

    public void Dispose() {
        // Values up to _current had their reference dropped as the loop went past them
        _snapshot.Release(_current + 1);
    }
}

/// <summary>
/// A for-in loop over something that isn't a list, or an empty list
/// </summary>
internal sealed class EmptyEnumerator : IDreamValueEnumerator {
    public static readonly EmptyEnumerator Instance = new();

    public bool Enumerate(DMProcState state, DreamReference reference, DreamReference assocReference) {
        state.AssignReference(reference, DreamValue.Null);
        if (assocReference != DreamReference.NoRef)
            state.AssignReference(assocReference, DreamValue.Null);
        return false;
    }

    public void Dispose() { }
}

/// <summary>
/// Enumerates over all atoms in the world, possibly filtering for a certain type
/// <code>for (var/obj/item/I in world)</code>
/// </summary>
internal sealed class WorldContentsEnumerator(AtomManager atomManager, TreeEntry? filterType) : IDreamValueEnumerator {
    private readonly IEnumerator<DreamObjectAtom> _enumerator = atomManager.EnumerateAtoms(filterType).GetEnumerator();

    public bool Enumerate(DMProcState state, DreamReference reference, DreamReference assocReference) {
        bool success = _enumerator.MoveNext();

        // Assign regardless of success
        state.AssignReference(reference, new DreamValue(_enumerator.Current));
        state.AssignReference(assocReference, DreamValue.Null);
        return success;
    }

    public void Dispose() {
        _enumerator.Dispose();
    }
}
