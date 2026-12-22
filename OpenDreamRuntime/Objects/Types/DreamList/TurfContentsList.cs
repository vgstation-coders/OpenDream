using System.Buffers;
using System.Linq;
using OpenDreamRuntime.Map;

namespace OpenDreamRuntime.Objects.Types;

// turf.contents list
public sealed class TurfContentsList(DreamObjectDefinition listDef, DreamObjectTurf turf) : DreamList(listDef) {
    private IDreamMapManager.Cell Cell => turf.Cell;

    /// <summary>
    /// The movables on the turf, in contents order, without copying them. Don't run DM code while using it.
    /// </summary>
    public List<DreamObjectMovable> Movables => Cell.Movables;

    /// <summary>
    /// The movables on other turfs that cover this one too. They're in the contents as well, after <see cref="Movables"/>.
    /// </summary>
    public List<DreamObjectMovable>? Reaching => Cell.Reaching;

    /// <remarks>
    /// Without the cost of <see cref="Enumerate"/>: every Move() loops over turf contents several times
    /// </remarks>
    public override int RentElementsCopy(out DreamValue[] buffer) {
        var cell = Cell;
        var count = 0;

        buffer = ArrayPool<DreamValue>.Shared.Rent(GetLength());
        foreach (var movable in cell.Movables)
            buffer[count++] = new(movable);

        if (cell.Reaching != null) {
            foreach (var movable in cell.Reaching)
                buffer[count++] = new(movable);
        }

        return count;
    }

    public override DreamValue GetElement(DreamValue key) {
        if (!key.TryGetValueAsInteger(out var index))
            throw new DMException($"Invalid index into turf contents list: {key}");
        if (index < 1 || index > GetLength())
            throw new DMException($"Out of bounds index on turf contents list: {index}");

        var value = (index <= Cell.Movables.Count) ? Cell.Movables[index - 1] : Cell.Reaching![index - Cell.Movables.Count - 1];
        value.IncRef();
        return new DreamValue(value);
    }

    [Obsolete("Deprecated. Use Enumerate() or ToArray() instead.")]
    public override List<DreamValue> CopyKeys() {
        return Enumerate().ToList();
    }

    public override IEnumerable<DreamValue> Enumerate() {
        foreach (var movable in Cell.Movables)
            yield return new(movable);

        if (Cell.Reaching != null) {
            foreach (var movable in Cell.Reaching)
                yield return new(movable);
        }
    }

    public override void Set(DreamValue key, DreamValue value, bool allowGrowth = false) {
        throw new DMException("Cannot set an index of turf contents list");
    }

    public override void Add(DreamValue value) {
        if (!value.TryGetValueAsDreamObject<DreamObjectMovable>(out var movable))
            throw new DMException($"Cannot add {value} to turf contents");

        movable.SetLoc(Cell.Turf);
    }

    public override void Remove(DreamValue element) {
        throw new NotImplementedException();
    }

    public override void Cut(int start = 1, int end = 0) {
        int movableCount = Cell.Movables.Count + 1;
        if (end == 0 || end > movableCount) end = movableCount;

        for (int i = start; i < end; i++) {
            Cell.Movables[i - 1].SetLoc(null);
        }
    }

    public override int GetLength() {
        return Cell.Movables.Count + (Cell.Reaching?.Count ?? 0);
    }

    public override bool ContainsKey(DreamValue value) {
        if (!value.TryGetValueAsDreamObject<DreamObjectMovable>(out var dreamObject))
            return false;

        return dreamObject.Loc == turf || Cell.Reaching?.Contains(dreamObject) is true;
    }
}
