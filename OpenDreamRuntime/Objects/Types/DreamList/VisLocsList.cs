namespace OpenDreamRuntime.Objects.Types;

// atom vis_locs list: what has the atom in its vis_contents, in the order it was put in them (BYOND's order is its own)
// Changing it changes those vis_contents. As in BYOND, it doesn't keep what's in it alive.
public sealed class VisLocsList(DreamObjectDefinition listDef, DreamObjectAtom owner) : DreamList(listDef) {
    [Obsolete("Deprecated. Use Enumerate() or ToArray() instead.")]
    public override List<DreamValue> CopyKeys() {
        var keys = new List<DreamValue>(GetLength());
        if (owner.VisHolders != null) {
            foreach (var holder in owner.VisHolders)
                keys.Add(new(holder.Owner));
        }

        return keys;
    }

    /// <remarks>
    /// Goes over a copy: taking the owner out of the vis_contents of one of these takes that one out of here
    /// </remarks>
    public override IEnumerable<DreamValue> Enumerate() {
        return GetLength() > 0 ? CopyKeys() : [];
    }

    public override DreamValue GetElement(DreamValue key) {
        if (!key.TryGetValueAsInteger(out var index) || index < 1 || index > GetLength())
            throw new DMException($"Invalid index into vis_locs list: {key}");

        var holder = owner.VisHolders!.First!;
        for (int i = 1; i < index; i++)
            holder = holder.Next!;

        holder.Value.Owner.IncRef();
        return new(holder.Value.Owner);
    }

    public override void Set(DreamValue key, DreamValue value, bool allowGrowth = false) {
        throw new DMException("Cannot write to an index of a vis_locs list");
    }

    public override void Add(DreamValue value) {
        GetVisContents(value)?.Add(new(owner));
    }

    public override void Remove(DreamValue value) {
        GetVisContents(value)?.Remove(new(owner));
    }

    public override void Cut(int start = 1, int end = 0) {
        var count = VisContentsList.CheckCutRange(ref start, end, GetLength());
        if (count == 0)
            return;

        var holder = owner.VisHolders!.First!;
        for (int i = 1; i < start; i++)
            holder = holder.Next!;

        owner.IncRef(); // These may be all that keeps it
        try {
            for (int i = 0; i < count; i++) {
                var next = holder.Next!;

                holder.Value.Remove(new(owner));
                holder = next;
            }
        } finally {
            owner.DecRef();
        }
    }

    /// <summary>
    /// Replaces everything in this list, as <c>vis_locs = list(...)</c> does. BYOND empties it for anything but a list.
    /// </summary>
    public void SetValues(DreamValue value) {
        value.TryGetValueAsDreamList(out var valueList);
        var values = valueList?.ToArray() ?? []; // It may be this list

        owner.IncRef();
        try {
            Cut();
            foreach (var newValue in values)
                Add(newValue);
        } finally {
            owner.DecRef();
        }
    }

    public override int GetLength() {
        return owner.VisHolders?.Count ?? 0;
    }

    public override bool ContainsKey(DreamValue value) {
        return GetVisContents(value)?.ContainsKey(new(owner)) is true;
    }

    /// <returns>The vis_contents of what's put in vis_locs, or null if it has none. BYOND ignores those.</returns>
    private static VisContentsList? GetVisContents(DreamValue value) {
        if (!value.TryGetValueAsDreamObject<DreamObject>(out var dreamObject) || dreamObject.Deleted)
            return null;

        return dreamObject switch {
            DreamObjectMovable or DreamObjectTurf => ((DreamObjectAtom)dreamObject).VisContents,
            DreamObjectImage image => image.VisContents,
            _ => null
        };
    }
}
