using System.Buffers;
using System.Linq;
using JetBrains.Annotations;
using OpenDreamRuntime.Procs;

namespace OpenDreamRuntime.Objects.Types;

public abstract class DreamList(DreamObjectDefinition listDef) : DreamObject(listDef) {
	public override bool ShouldCallNew => false;

	public virtual bool IsAssociative => false;

	/// <summary>
	/// Returns the flat contents of a list as an entire collection instead of enumeration. Some DreamList types can return direct references instead of a new collection.
	/// </summary>
	/// <returns>Either a direct reference to the internal backing List, or a new List from enumeration depending on the implementation.</returns>
	protected virtual List<DreamValue> GetKeysCollection() {
		return CopyKeys();
	}

    /// <summary>
    /// This takes a zero-index Index and returns the key at that location, if any.
    /// </summary>
    [MustDisposeResource]
    public abstract DreamValue GetElement(DreamValue key);

    /// <summary>
    /// Returns an associated Value using the given Key, if present. IncRefs the returned element.
    /// </summary>
	public virtual bool TryGetElementByKey(DreamValue key, [MustDisposeResource] out DreamValue element) {
        element = default;
        return false;
	}

	/// <summary>
	/// Returns whether or not the given element exists within the first dimension of the list.
	/// </summary>
	public virtual bool ContainsKey(DreamValue element) {
        return Enumerate().Contains(element);
    }

	/// <summary>
	/// Returns the position of the given Element from within the Keys list.
	/// </summary>
	public virtual int FindIndex(DreamValue element, int start = 1, int end = 0) {
        if (start < 1) start = 1;

        int i = 1;
        foreach (var value in Enumerate()) {
            if (end > 0 && i >= end)
                break;
            if (i >= start && value.Equals(element))
                return i;

            i++;
        }

        return 0;
    }

	/// <summary>
	/// Returns if an element within the Keys list has an associated Value.
	/// </summary>
	public virtual bool ElementHasAssociation(DreamValue key) {
		return false;
	}

	/// <summary>
	/// Returns the number of elements in the 1-dimensional portion of the list.
	/// </summary>
	public abstract int GetLength();

	/// <summary>
	/// Returns an Array of the 1-dimensional list elements.
	/// </summary>
	public virtual DreamValue[] ToArray() {
		return Enumerate().ToArray();
	}

	/// <summary>
	/// Returns a new List containing the 1-dimensional elements of the list. Prefer EnumerateKeys() or ToArray() if possible.
	/// </summary>
	[Obsolete("Deprecated. Use Enumerate() or ToArray() instead.")]
	public abstract List<DreamValue> CopyKeys();

	/// <summary>
	/// Returns an IEnumerable of the 1-dimensional elements of the list.
	/// </summary>
	public abstract IEnumerable<DreamValue> Enumerate();

    /// <summary>
    /// Copies the elements, as <see cref="Enumerate"/> gives them, into an array rented from <see cref="ArrayPool{T}.Shared"/>.
    /// No references are added.
    /// </summary>
    /// <returns>The amount of elements copied</returns>
    public virtual int RentElementsCopy(out DreamValue[] buffer) {
        return ListSnapshot.RentCopy(Enumerate(), 16, out buffer);
    }

    /// <summary>
    /// The associations kept in this list itself (what <see cref="GetTightPairs"/> gives), or null if there are none.
    /// Doesn't allocate. Don't run DM code while using it, it could change the list.
    /// </summary>
    public virtual Dictionary<DreamValue, DreamValue>? GetAssociationsOrNull() {
        return null;
    }

	/// <summary>
	/// Returns a dictionary of key-value associations. Does not copy or include any elements without associations.
	/// </summary>
	public virtual Dictionary<DreamValue, DreamValue> GetTightPairs() {
		if(!IsAssociative) {
			return new Dictionary<DreamValue, DreamValue>();
		}

		return EnumerateTightPairs().ToDictionary();
	}

	/// <summary>
	/// Returns a Dictionary of key-value pairs. Any elements without an association are associated with DreamValue.Null.
	/// </summary>
	public virtual Dictionary<DreamValue, DreamValue> GetLoosePairs() {
		return new(EnumerateLoosePairs());
	}

	/// <summary>
	/// Returns an enumerable of key-value associations. Elements without associations are included, associated with DreamValue.Null.
	/// </summary>
	public virtual IEnumerable<KeyValuePair<DreamValue, DreamValue>> EnumerateLoosePairs() {
        foreach (var key in Enumerate()) {
            if (TryGetElementByKey(key, out var associativeValue)) {
                associativeValue.Dispose();
                yield return new(key, associativeValue);
            } else {
                yield return new(key, DreamValue.Null);
            }
        }
	}

	/// <summary>
	/// Returns an enumerable of key-value associations. Elements without associations are excluded.
	/// </summary>
	public virtual IEnumerable<KeyValuePair<DreamValue, DreamValue>> EnumerateTightPairs() {
        return Enumerable.Empty<KeyValuePair<DreamValue, DreamValue>>();
	}

	/// <summary>
	/// Set a key-value pair within a list.
	/// </summary>
	public abstract void Set(DreamValue key, DreamValue value, bool allowGrowth = false);

	/// <summary>
	/// Set an element by numeric index. Unimplemented on most types of lists.
	/// </summary>
	public virtual void SetElementByIndex(DreamValue index, DreamValue element, bool allowGrowth = false) {
		throw new Exception($"Unable to index list of type {ObjectDefinition.Type}");
	}

	/// <summary>
	/// Adds an Element to the Keys list if present.
	/// </summary>
	public abstract void Add(DreamValue newElement);

	/// <summary>
	/// Removes an Element from the Keys list if present.
	/// </summary>
	public abstract void Remove(DreamValue element);

	/// <summary>
	/// Removes all elements from index Start (Inclusive) to End (Exclusive). End 0 will cut everything up to and including the final element.
	/// </summary>
	public virtual void Cut(int start = 1, int end = 0) {
        throw new DMException($"Cut() not implemented for type ({GetType().Name})");
    }

	public virtual void Insert(int index, DreamValue value) {
        throw new DMException($"Insert() not implemented for type ({GetType().Name})");
    }

	public virtual void Swap(int index1, int index2) {
        throw new DMException($"Swap() not implemented for type ({GetType().Name})");
    }

    /// <summary>
    /// Sets the length of the list, as setting its len var does
    /// </summary>
    public virtual void Resize(int size) {
        if (size < 0) {
            DreamManager.OptionalException<InvalidOperationException>(DMCompiler.Compiler.WarningCode.ListNegativeSizeException, "Setting a list size to a negative value is invalid");
            size = 0;
        }

        var length = GetLength();
        if (size <= length) {
            Cut(size + 1);
        } else {
            for (int i = length; i < size; i++)
                Add(DreamValue.Null);
        }
    }

    /// <summary>
    /// Releases values that were taken out of a list, and returns the array they were copied into to <see cref="ArrayPool{T}.Shared"/>.
    /// Call it once the list is in its new state: releasing a value can delete it, and its Del() may change the list.
    /// </summary>
    protected static void ReleaseRented(DreamValue[] values, int count) {
        for (int i = 0; i < count; i++)
            values[i].DecRef();

        ArrayPool<DreamValue>.Shared.Return(values, clearArray: true);
    }

	/// <summary>
	/// Returns a shallow copy of the list (and associations) from index Start (Inclusive) to End (Exclusive) as a DreamList. End 0 will copy everything up to and including the final element.
	/// </summary>
	public virtual DantomList ToDantomList(int start = 1, int end = 0) {
		if (start == 0)
            ++start; //start being 0 and start being 1 are equivalent

		var keys = GetKeysCollection();
		if (end > keys.Count + 1 || start > keys.Count + 1)
			throw new DMException("list index out of bounds");

		if (end == 0)
			end = keys.Count + 1;

		if (end <= start)
			return new DantomList(ObjectTree.List.ObjectDefinition, 0);

		List<DreamValue> copyValues = keys.GetRange(start - 1, end - start);
		Dictionary<DreamValue, DreamValue>? associativeValues = GetAssociationsOrNull();

		Dictionary<DreamValue, DreamValue>? newAssociativeValues = null;
		if (associativeValues != null) {
			newAssociativeValues = new(end - start);
			foreach (var key in copyValues) {
				if (DantomList.CanHoldAssociation(key) && associativeValues.TryGetValue(key, out var value))
					newAssociativeValues[key] = value;
			}
		}

		return new DantomList(ObjectTree.List.ObjectDefinition, copyValues, newAssociativeValues);
	}

    public DantomList Union(DreamList other) {
        DantomList newList = new DantomList(ObjectTree.List.ObjectDefinition, Enumerate().Union(other.Enumerate()).ToList(), null);
        Dictionary<DreamValue, DreamValue>? ourAssociations = GetAssociationsOrNull();
        Dictionary<DreamValue, DreamValue>? otherAssociations = other.GetAssociationsOrNull();
        if (ourAssociations == null && otherAssociations == null)
            return newList;

        foreach (DreamValue value in newList.Enumerate()) {
            if (!DantomList.CanHoldAssociation(value))
                continue;

            // Existing left pairs win, only values newly contributed by the right list use its association
            if (ourAssociations?.TryGetValue(value, out DreamValue leftAssociatedValue) is true)
                newList.Set(value, leftAssociatedValue);
            else if (otherAssociations?.TryGetValue(value, out DreamValue rightAssociatedValue) is true)
                newList.Set(value, rightAssociatedValue);
        }

        return newList;
    }

    public override string ToString() {
        string assoc = IsAssociative ? ", assoc" : "";
        return $"/list{{len={GetLength()}{assoc}}}";
    }

    protected override bool TryGetVar(string varName, out DreamValue value) {
        if (varName == "len") {
            value = new(GetLength());
            return true;
        }

        // Note that invalid vars on /list will give null and not error in BYOND
        // We don't replicate that
        return base.TryGetVar(varName, out value);
    }

    protected override void SetVar(string varName, DreamValue value) {
        if (varName == "len") {
            value.TryGetValueAsInteger(out var newLen);

            Resize(newLen);
        } else {
            base.SetVar(varName, value);
        }
    }

    #region Operators

    public override DreamValue OperatorIndex(DreamValue index, DMProcState state) {
        return GetElement(index);
    }

    public override DreamValue OperatorAdd(DreamValue b, DMProcState state) {
        DantomList listCopy = ToDantomList();

        if (b.TryGetValueAsDreamList(out var bList)) {
            foreach (DreamValue key in bList.Enumerate()) {
                if (DantomList.CanHoldAssociation(key) && bList.TryGetElementByKey(key, out var assocValue)) {
                    using (assocValue) {
                        listCopy.Set(key, assocValue);
                    }
                } else {
                    listCopy.Add(key);
                }
            }
        } else {
            listCopy.Add(b);
        }

        return new DreamValue(listCopy);
    }

    public override DreamValue OperatorSubtract(DreamValue b, DMProcState state) {
        DantomList listCopy = ToDantomList();

        if (b.TryGetValueAsDreamList(out var bList)) {
            foreach (DreamValue value in bList.Enumerate()) {
                listCopy.Remove(value);
            }
        } else {
            listCopy.Remove(b);
        }

        return new DreamValue(listCopy);
    }

    public override DreamValue OperatorOr(DreamValue b, DMProcState state) {
        DantomList list;

        if (b.TryGetValueAsDreamList(out var bList)) {  // List | List
            list = Union(bList);
        } else {                                        // List | x
            list = ToDantomList();
            list.Add(b);
        }

        return new DreamValue(list);
    }

    public override DreamValue OperatorAnd(DreamValue b, DMProcState state) {
        DantomList newList = state.Proc.ObjectTree.CreateList();
        Dictionary<DreamValue, DreamValue>? associativeValues = GetAssociationsOrNull();
        b.TryGetValueAsDreamList(out DreamList? bList);
        Dictionary<DreamValue, int>? remainingValues = null;
        bool scalarAvailable = true;

        if (bList != null) {
            remainingValues = new Dictionary<DreamValue, int>(bList.GetLength());
            foreach (DreamValue value in bList.Enumerate()) {
                remainingValues.TryGetValue(value, out int count);
                remainingValues[value] = count + 1;
            }
        }

        // BYOND intersection retains min(left count, right count) occurrences in left-list order
        // associative values come from the retained left pair

        foreach (DreamValue value in Enumerate()) {
            bool retained;
            if (remainingValues != null) {
                retained = remainingValues.TryGetValue(value, out int count) && count > 0;
                if (retained)
                    remainingValues[value] = count - 1;
            } else {
                retained = scalarAvailable && value == b;
                if (retained)
                    scalarAvailable = false;
            }

            if (!retained)
                continue;

            newList.Add(value);
            if (DantomList.CanHoldAssociation(value) && associativeValues?.TryGetValue(value, out DreamValue associatedValue) is true)
                newList.Set(value, associatedValue);
        }

        return new DreamValue(newList);
    }

    public override DreamValue OperatorAppend(DreamValue b) {
        if (b.TryGetValueAsDreamList(out var bList)) {
            var keys = bList.CopyKeys();
            var valueCount = keys.Count;
            for (int i = 0; i < valueCount; i++) {
                var key = keys[i];

                Add(key); // Always add the value
            }
        } else {
            Add(b);
        }

        IncRef();
        return new DreamValue(this);
    }

    public override DreamValue OperatorRemove(DreamValue b) {
        if (b.TryGetValueAsDreamList(out var bList)) {
            if (bList == this) {
                Cut();
            } else {
                foreach (DreamValue key in bList.Enumerate()) {
                    Remove(key);
                }
            }
        } else {
            Remove(b);
        }

        IncRef();
        return new DreamValue(this);
    }

    public override DreamValue OperatorCombine(DreamValue b, DMProcState state) {
        if (b.TryGetValueAsDreamList(out var bList)) {
            foreach (DreamValue key in bList.Enumerate()) {
                if (!ContainsKey(key))
                    Add(key);
            }
        } else if (!ContainsKey(b)) {
            Add(b);
        }

        IncRef();
        return new DreamValue(this);
    }

    public override DreamValue OperatorMask(DreamValue b, DMProcState state) {
        if (b.TryGetValueAsDreamList(out var bList)) {
            var remainingValues = new Dictionary<DreamValue, int>(bList.GetLength());
            foreach (DreamValue value in bList.Enumerate()) {
                remainingValues.TryGetValue(value, out int count);
                remainingValues[value] = count + 1;
            }

            for (int i = 1; i <= GetLength(); i++) {
                using var value = GetElement(new DreamValue(i));

                if (!remainingValues.TryGetValue(value, out int count) || count == 0) {
                    Cut(i, i + 1);
                    i--;
                } else {
                    remainingValues[value] = count - 1;
                }
            }
        } else {
            bool scalarAvailable = true;
            for (int i = 1; i <= GetLength(); i++) {
                using var value = GetElement(new DreamValue(i));

                if (!scalarAvailable || value != b) {
                    Cut(i, i + 1);
                    i--;
                } else {
                    scalarAvailable = false;
                }
            }
        }

        IncRef();
        return new DreamValue(this);
    }

    public override DreamValue OperatorEquivalent(DreamValue b) {
        if (!b.TryGetValueAsDreamList(out var secondList))
            return DreamValue.False;

        if (GetLength() != secondList.GetLength())
            return DreamValue.False;

        var firstValues = CopyKeys();
        var secondValues = secondList.CopyKeys();

        var firstListAssoc = GetTightPairs();
        var secondListAssoc = secondList.GetTightPairs();

        for (var i = 0; i < firstValues.Count; i++) {
            // Starting with 516, equivalence checks assoc values
            if (IsAssociative || secondList.IsAssociative) {
                if(!firstListAssoc.TryGetValue(firstValues[i], out var firstAssocVal)) firstAssocVal = DreamValue.Null;
                if(!secondListAssoc.TryGetValue(firstValues[i], out var secondAssocVal)) secondAssocVal = DreamValue.Null;
                if (!firstAssocVal.Equals(secondAssocVal))
                    return DreamValue.False;
            }

            if (!firstValues[i].Equals(secondValues[i]))
                return DreamValue.False;
        }

        return DreamValue.True;
    }

    public override void OperatorOutput(DreamValue b) {
        HashSet<DreamConnection> passedConnections = new(); // BYOND only outputs to a client once per list

        foreach(var value in Enumerate()) {
            DreamConnection? connection = null;
            if(value.TryGetValueAsDreamObject<DreamObjectClient>(out var dreamClient))
                connection = dreamClient.Connection;
            else if(value.TryGetValueAsDreamObject<DreamObjectMob>(out var dreamMob))
                connection = dreamMob.Connection;

            if(connection is null || !passedConnections.Add(connection))
                continue;

            connection.OutputDreamValue(b);
        }
    }

    #endregion
}
