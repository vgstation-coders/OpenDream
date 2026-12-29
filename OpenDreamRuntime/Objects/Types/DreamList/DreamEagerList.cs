using System.Buffers;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using JetBrains.Annotations;
using OpenDreamRuntime.Procs;

namespace OpenDreamRuntime.Objects.Types;

/// <summary>
/// The parent type for DreamLists that are backed by a live collection contained within the list object itself.
/// </summary>
[Virtual]
public class DreamEagerList : DreamList {
    #region Variables

    protected static readonly Stack<List<DreamValue>> ListPool = new();

    public override bool IsAssociative => false;

    protected readonly List<DreamValue> Elements;

    #if TOOLS
    private ProfilerMemory? _tracyContentsMemoryId;
    #endif

    #endregion

    #region Constructors/Initializers/Destructors

    public DreamEagerList(DreamObjectDefinition listDef, int size) : base(listDef) {
        if (size >= DreamManager.ListPoolThreshold && ListPool.TryPop(out var poppedValues)) {
            Elements = poppedValues;
            Elements.EnsureCapacity(size);
        } else {
            Elements = new List<DreamValue>(size);
        }
    }

    /// <summary>
    /// Create a new DreamList using an existing list of values (does not copy them)
    /// </summary>
    public DreamEagerList(DreamObjectDefinition listDef, List<DreamValue> values) : base(listDef) {
        Elements = values;

        foreach (var value in Elements)
            value.IncRef();

        #if TOOLS
        TracyMemoryId = Profiler.BeginMemoryZone(1, "/list instance");
        UpdateTracyContentsMemory();
        #endif
    }

    public override void Initialize(DreamProcArguments args) {
        base.Initialize(args);

        // Named arguments are ignored
        if (args.Count == 1 && args.GetArgument(0).TryGetValueAsInteger(out int size)) {
            Resize(size);
        } else if (args.Count > 1) {
            DreamEagerList[] lists = [this];

            int dimensions = args.Count;
            for (int argIndex = 0; argIndex < dimensions; argIndex++) {
                DreamValue arg = args.GetArgument(argIndex);

                // BYOND coerces negative/non-num values to zero for multidimensional lists
                if (!arg.TryGetValueAsInteger(out size) || size < 0)
                    size = 0;

                DreamEagerList[] newLists = new DreamEagerList[size * lists.Length];

                for (int i = 0; i < lists.Length; i++) {
                    DreamEagerList list = lists[i];

                    for (int j = 0; j < size; j++) {
                        if (argIndex < dimensions - 1) {
                            DreamEagerList newList = ObjectTree.CreateList();

                            list.Add(new DreamValue(newList));
                            newLists[i * size + j] = newList;
                            newList.DecRef();
                        } else {
                            list.Add(DreamValue.Null);
                        }
                    }
                }

                lists = newLists;
            }
        }
    }

    protected override void HandleDeletion() {
        // Like BYOND, deleting a list only releases what it holds; nothing is deleted that is referenced elsewhere.
        // Loops in case Del() code puts something back in.
        while (Elements.Count > 0)
            ReleaseAll();

        // Hold on to large lists for reuse later
        if (Elements.Capacity > DreamManager.ListPoolThreshold && ListPool.Count < DreamManager.ListPoolSize) {
            Elements.Clear();
            ListPool.Push(Elements);
        }

        base.HandleDeletion();
    }

    /// <summary>
    /// Empties the list, then releases what it held: releasing an element can delete it, and its Del() may change this list.
    /// </summary>
    protected virtual void ReleaseAll() {
        var count = Elements.Count;
        var elements = ArrayPool<DreamValue>.Shared.Rent(count);
        CollectionsMarshal.AsSpan(Elements).CopyTo(elements);
        Elements.Clear();

        ReleaseRented(elements, count);
    }

    #endregion

    #region Pure Methods

    /// <summary>
    /// The elements kept in this list, without copying them.
    /// Don't run DM code while using it, it could change the list.
    /// </summary>
    public ReadOnlySpan<DreamValue> ElementsSpan => CollectionsMarshal.AsSpan(Elements);

    public override int RentElementsCopy(out DreamValue[] buffer) {
        buffer = ArrayPool<DreamValue>.Shared.Rent(Elements.Count);
        CollectionsMarshal.AsSpan(Elements).CopyTo(buffer);
        return Elements.Count;
    }

    public override IEnumerable<DreamValue> Enumerate() {
        return Elements;
    }

    /// <summary>
    /// Returns a copy of the list of array values. Doesn't include the associative values indexable by some of these.
    /// </summary>
    [Obsolete("Deprecated. Use Enumerate() or ToArray() instead.")]
    public override List<DreamValue> CopyKeys() {
        return [..Elements];
    }

    protected override List<DreamValue> GetKeysCollection() {
        return Elements;
    }

    public override int GetLength() {
        return Elements.Count;
    }

    [MustDisposeResource]
    public override DreamValue GetElement(DreamValue key) {
        if (key.TryGetValueAsInteger(out int keyInteger)) {
            var value = Elements[keyInteger - 1]; //1-indexed

            value.IncRef();
            return value;
        }

        return DreamValue.Null;
    }

    public override bool ContainsKey(DreamValue value) {
        var count = Elements.Count;

        for (int i = 0; i < count; i++) {
            if (Elements[i].Equals(value))
                return true;
        }

        return false;
    }

    public override int FindIndex(DreamValue value, int start = 1, int end = 0) {
        if (end == 0 || end > Elements.Count) end = Elements.Count + 1;

        for (int i = start; i < end; i++) {
            if (Elements[i - 1].Equals(value)) return i;
        }

        return 0;
    }

    /// <summary>
    /// Searches <see cref="Elements"/> from the end, as BYOND does to remove a value or to look for a key
    /// that has no association. "L += key; L[key] = value" depends on that to fill a list in linear time.
    /// </summary>
    /// <returns>The zero-based index of the last element equal to the value, or -1</returns>
    protected int FindLastElementIndex(DreamValue value) {
        // A live object only equals itself, so compare references directly. DreamValue.Equals dereferences
        // every element to check Deleted, which is slow on long lists. Everything else keeps the full comparison.
        if (value.Type == DreamValue.DreamValueType.DreamObject && value.MustGetValueAsDreamObject() is { } needle) {
            var span = CollectionsMarshal.AsSpan(Elements);
            for (int i = span.Length - 1; i >= 0; i--) {
                if (span[i].RefEqualsObject(needle))
                    return i;
            }

            return -1;
        }

        return Elements.LastIndexOf(value);
    }

    public override DreamValue[] ToArray() {
        return Elements.ToArray();
    }

    #endregion

    #region Impure Methods

    public override void SetElementByIndex(DreamValue index, DreamValue element, bool allowGrowth = false) {
        if (!index.TryGetValueAsInteger(out int keyInteger)) {
            throw new InvalidOperationException("Attempted set element by index with a non-integer value.");
        }

        if (allowGrowth && keyInteger == GetLength() + 1) {
            Add(element);
            return;
        }

        if (keyInteger < 1 || keyInteger > Elements.Count) {
            throw new IndexOutOfRangeException();
        }

        DreamValue oldElement = Elements[keyInteger - 1];
        Elements[keyInteger - 1] = element;
        element.IncRef();
        oldElement.DecRef();
    }

    public override void Set(DreamValue key, DreamValue value, bool allowGrowth = false) {
        if (key.TryGetValueAsInteger(out int keyInteger)) {
            if (allowGrowth && keyInteger == Elements.Count + 1) {
                value.IncRef();
                Elements.Add(value);
            } else {
                var oldValue = Elements[keyInteger - 1];

                value.IncRef();
                Elements[keyInteger - 1] = value;

                // Release the old value only once the list is in its new state: that can delete it,
                // and its Del() may change this list
                oldValue.DecRef();
            }
        } else {
            if (FindLastElementIndex(key) == -1) {
                Elements.Add(key);
                key.IncRef();
            }
        }

        UpdateTracyContentsMemory();
    }

    public override void Remove(DreamValue key) {
        int valueIndex = FindLastElementIndex(key);

        if (valueIndex != -1) {
            var element = Elements[valueIndex];

            Elements.RemoveAt(valueIndex);
            element.DecRef(); // Once it's out of the list, as in Set()
        }

        UpdateTracyContentsMemory();
    }

    public override void Add(DreamValue value) {
        Elements.Add(value);
        value.IncRef();
        UpdateTracyContentsMemory();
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

        // Take the elements out of the list, then release them
        var count = end - start;
        var removed = CutElements(start, count);
        UpdateTracyContentsMemory();
        ReleaseRented(removed, count);
    }

    /// <summary>
    /// Takes elements out of <see cref="Elements"/>. The caller must release them, with <see cref="DreamList.ReleaseRented"/>.
    /// </summary>
    /// <returns>The elements, in an array rented from <see cref="ArrayPool{T}.Shared"/></returns>
    protected DreamValue[] CutElements(int start, int count) {
        var removed = ArrayPool<DreamValue>.Shared.Rent(count);

        Elements.CopyTo(start - 1, removed, 0, count);
        Elements.RemoveRange(start - 1, count);
        return removed;
    }

    public override void Insert(int index, DreamValue value) {
        Elements.Insert(index - 1, value);
        value.IncRef();
        UpdateTracyContentsMemory();
    }

    public override void Resize(int size) {
        if (size > Elements.Count) {
            Elements.EnsureCapacity(size);

            for (int i = Elements.Count; i < size; i++) {
                Add(DreamValue.Null);
            }
        } else {
            if (size < 0) {
                DreamManager.OptionalException<InvalidOperationException>(DMCompiler.Compiler.WarningCode.ListNegativeSizeException, "Setting a list size to a negative value is invalid");
                size = 0;
            }

            Cut(size + 1);
        }

        UpdateTracyContentsMemory();
    }

    #if TOOLS
    /// <summary>
    /// The number of DreamValues this list stores, for memory profiling.
    /// </summary>
    protected virtual int TracyContentsCount => Elements.Count;
    #endif

    [Conditional("TOOLS")]
    protected void UpdateTracyContentsMemory() {
        #if TOOLS
        var valueCount = TracyContentsCount;
        var totalSize = Unsafe.SizeOf<DantomList>() + valueCount * Unsafe.SizeOf<DreamValue>();

        _tracyContentsMemoryId?.ReleaseMemory();
        _tracyContentsMemoryId = Profiler.BeginMemoryZone((ulong)totalSize, "/list contents");
        #endif
    }

    #endregion
}
