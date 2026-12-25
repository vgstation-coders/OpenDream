using System.Buffers;
using System.Linq;
using OpenDreamRuntime.Rendering;
using OpenDreamShared.Dream;
using Robust.Server.GameStates;

namespace OpenDreamRuntime.Objects.Types;

// atom or image vis_contents list
// Operates on an object's appearance. As in BYOND, it keeps what's in it alive, and what's deleted leaves it.
public sealed class VisContentsList : DreamList {
    private readonly PvsOverrideSystem? _pvsOverrideSystem;
    private readonly ServerScreenOverlaySystem? _screenOverlaySystem;

    /// <param name="Atom">What's shown</param>
    /// <param name="Holder">This list among the atom's <see cref="DreamObjectAtom.VisHolders"/>, to take it out without a search</param>
    private readonly record struct VisContent(DreamObjectAtom Atom, LinkedListNode<VisContentsList> Holder);

    private readonly List<VisContent> _visContents = new();
    private readonly DreamObject _owner; // atom or image

    public DreamObject Owner => _owner;

    public VisContentsList(DreamObjectDefinition listDef, PvsOverrideSystem? pvsOverrideSystem, DreamObject atom) : base(listDef) {
        IoCManager.InjectDependencies(this);

        _pvsOverrideSystem = pvsOverrideSystem;
        _owner = atom;
        EntityManager.EntitySysManager.TryGetEntitySystem(out _screenOverlaySystem);
    }

    protected override void HandleDeletion() {
        while (_visContents.Count > 0) { // Loops in case Del() code puts something back in
            var count = _visContents.Count;

            ReleaseRented(TakeOut(0, count), count);
        }

        base.HandleDeletion();
    }

    [Obsolete("Deprecated. Use Enumerate() or ToArray() instead.")]
    public override List<DreamValue> CopyKeys() {
        return Enumerate().ToList();
    }

    public override IEnumerable<DreamValue> Enumerate() {
        foreach (var visContent in _visContents)
            yield return new(visContent.Atom);
    }

    public override void Cut(int start = 1, int end = 0) {
        var count = CheckCutRange(ref start, end, _visContents.Count);
        if (count == 0)
            return;

        var removed = TakeOut(start - 1, count);
        try {
            UpdateAppearance();
        } finally {
            ReleaseRented(removed, count);
        }
    }

    /// <summary>
    /// The range of a <c>Cut()</c> of vis_contents or vis_locs. BYOND doesn't take one that goes past the list.
    /// </summary>
    /// <returns>How many to cut, from <paramref name="start"/> on</returns>
    public static int CheckCutRange(ref int start, int end, int length) {
        if (start < 0 || start > length + 1 || end < 0 || end > length + 1)
            throw new DMException($"Cut({start}, {end}) is out of bounds of a list of {length}");

        if (start == 0) start = 1;
        if (end == 0) end = length + 1;
        return Math.Max(end - start, 0);
    }

    /// <summary>
    /// Replaces everything in this list, as <c>vis_contents = list(...)</c> does, with one appearance update.
    /// </summary>
    /// <remarks>
    /// An update for each value would make and send every client an appearance for each, a camera console's 200 turfs
    /// growing one at a time.
    /// </remarks>
    /// <param name="value">A list. BYOND empties this one for anything else, even something it could hold.</param>
    public void SetValues(DreamValue value) {
        // All of them first: one that can't be added leaves this list as it was
        var newContents = new List<DreamObjectAtom>();
        if (value.TryGetValueAsDreamList(out var valueList)) {
            foreach (var newValue in valueList.Enumerate()) {
                if (GetVisContent(newValue) is { } atom)
                    newContents.Add(atom);
            }
        }

        // They may be this list's own, as in vis_contents = vis_contents
        foreach (var atom in newContents)
            atom.IncRef();

        try {
            // The old ones go before the new ones come, as in BYOND: what their Del() does to this list doesn't affect those
            var count = _visContents.Count;
            ReleaseRented(TakeOut(0, count), count);

            HashSet<DreamObjectMovable>? shownOn = null;
            foreach (var atom in newContents)
                TryAddVisContent(atom, ref shownOn);

            UpdateAppearance();
        } finally {
            foreach (var atom in newContents)
                atom.DecRef();
        }
    }

    public override DreamValue GetElement(DreamValue key) {
        if (!key.TryGetValueAsInteger(out var visContentsIndex) || visContentsIndex < 1)
            throw new DMException($"Invalid index into vis_contents list: {key}");
        if (visContentsIndex > _visContents.Count)
            throw new DMException($"Atom only has {_visContents.Count} vis_contents element(s), cannot index {visContentsIndex}");

        var value = _visContents[visContentsIndex - 1].Atom;
        value.IncRef();
        return new DreamValue(value);
    }

    public override void Set(DreamValue key, DreamValue value, bool allowGrowth = false) {
        throw new DMException("Cannot write to an index of a vis_contents list");
    }

    public override void Add(DreamValue value) {
        HashSet<DreamObjectMovable>? shownOn = null;
        if (GetVisContent(value) is { } atom && TryAddVisContent(atom, ref shownOn))
            UpdateAppearance();
    }

    public override void Remove(DreamValue value) {
        var index = IndexOf(value);
        if (index != -1)
            Cut(index + 1, index + 2);
    }

    /// <summary>
    /// <c>vis_contents += list(...)</c>, with one appearance update for all of them
    /// </summary>
    public override DreamValue OperatorAppend(DreamValue b) {
        if (!b.TryGetValueAsDreamList(out var bList))
            return base.OperatorAppend(b);

        var added = false;
        HashSet<DreamObjectMovable>? shownOn = null;
        try {
            foreach (var value in bList.Enumerate().ToList()) { // It may be this list
                if (GetVisContent(value) is { } atom && TryAddVisContent(atom, ref shownOn))
                    added = true;
            }
        } finally {
            // Even if a value couldn't be added, the ones before it were
            if (added)
                UpdateAppearance();
        }

        IncRef();
        return new DreamValue(this);
    }

    /// <summary>
    /// <c>vis_contents -= list(...)</c>, with one appearance update for all of them
    /// </summary>
    public override DreamValue OperatorRemove(DreamValue b) {
        if (!b.TryGetValueAsDreamList(out var bList))
            return base.OperatorRemove(b);

        if (bList == this) {
            Cut();
        } else {
            // What's removed goes to the end first, to be cut at once
            var kept = _visContents.Count;
            foreach (var value in bList.Enumerate()) {
                var index = IndexOf(value);
                if (index == -1 || index >= kept)
                    continue;

                var visContent = _visContents[index];
                _visContents.RemoveAt(index);
                _visContents.Add(visContent);
                kept--;
            }

            Cut(kept + 1);
        }

        IncRef();
        return new DreamValue(this);
    }

    /// <returns>The atom a value puts in vis_contents, or null for a value that puts nothing in it</returns>
    private DreamObjectAtom? GetVisContent(DreamValue value) {
        // Clients draw a turf from the map's tiles, and get what's on it from the view of the screen object holding it
        // (ServerScreenOverlaySystem)
        if (value.TryGetValueAsDreamObject<DreamObjectAtom>(out var atom) && atom is DreamObjectMovable or DreamObjectTurf)
            return atom;

        // TODO: BYOND takes images, and what's in a list in a list
        if (value.TryGetValueAsDreamObject<DreamObjectImage>(out _) || value.TryGetValueAsDreamList(out _))
            throw new DMException($"Cannot add {value} to a vis_contents list");

        return null; // BYOND ignores anything else
    }

    /// <param name="atom">What to add</param>
    /// <param name="shownOn">
    /// What shows the owner, for <see cref="ShowsOwner"/> to find once for everything that's added in one go
    /// </param>
    /// <returns>False if the atom is deleted, is in the list already, or would show itself</returns>
    private bool TryAddVisContent(DreamObjectAtom atom, ref HashSet<DreamObjectMovable>? shownOn) {
        // The list goes with its owner, which the Del() of something that was in it may have deleted
        if (Deleted)
            return false;

        // Something deleted has no entity, nor does what was in it. The server stops if it's told to send clients one.
        if (atom.Deleting || atom.Deleted || (atom is DreamObjectMovable movable && !EntityManager.EntityExists(movable.Entity)))
            return false;

        if (Contains(atom) || ShowsOwner(atom, ref shownOn))
            return false;

        atom.IncRef();
        atom.VisHolders ??= new();
        _visContents.Add(new(atom, atom.VisHolders.AddLast(this)));

        // TODO: Only override the entity's visibility if its parent atom is visible
        if (atom is DreamObjectMovable shown)
            _pvsOverrideSystem?.AddGlobalOverride(shown.Entity);

        return true;
    }

    /// <summary>
    /// Whether an atom is the owner, or has it in its vis_contents however deep: clients would never be done drawing it.
    /// BYOND doesn't add those either. It also refuses loops through a turf, unless what's added is the turf, but clients
    /// can draw them all.
    /// </summary>
    private bool ShowsOwner(DreamObjectAtom atom, ref HashSet<DreamObjectMovable>? shownOn) {
        if (atom == _owner)
            return true;

        // Most things show nothing, or go in something that isn't shown on anything
        if (atom is not DreamObjectMovable { VisContentsOrNull._visContents.Count: > 0 } movable ||
            _owner is not DreamObjectMovable { VisHolders.Count: > 0 } owner)
            return false;

        if (shownOn == null) {
            shownOn = new();

            var toCheck = new Stack<DreamObjectMovable>();
            toCheck.Push(owner);
            while (toCheck.TryPop(out var shown)) {
                if (shown.VisHolders == null)
                    continue;

                foreach (var holder in shown.VisHolders) {
                    // Each only once, as many ways may lead to it
                    if (holder.Owner is DreamObjectMovable shownOnThis && shownOn.Add(shownOnThis))
                        toCheck.Push(shownOnThis);
                }
            }
        }

        return shownOn.Contains(movable);
    }

    /// <summary>
    /// Takes some out without updating the appearance. Release them after that: it can delete them, and their Del() may
    /// change this list.
    /// </summary>
    private DreamValue[] TakeOut(int index, int count) {
        var removed = ArrayPool<DreamValue>.Shared.Rent(count);
        for (int i = 0; i < count; i++) {
            var (atom, holder) = _visContents[index + i];

            holder.List!.Remove(holder);
            removed[i] = new(atom);

            // Nothing shows it any more, so only clients near it need it
            if (atom is DreamObjectMovable movable && atom.VisHolders!.Count == 0)
                _pvsOverrideSystem?.RemoveGlobalOverride(movable.Entity);
        }

        _visContents.RemoveRange(index, count);
        return removed;
    }

    private bool Contains(DreamObjectAtom atom) {
        if (atom.VisHolders is not { Count: > 0 } holders)
            return false;

        // Usually it's in few lists, so looking there is quicker than going over a long one
        return holders.Count < _visContents.Count ? holders.Contains(this) : IndexOf(new(atom)) != -1;
    }

    private int IndexOf(DreamValue value) {
        for (int i = 0; i < _visContents.Count; i++) {
            if (value.RefEqualsObject(_visContents[i].Atom))
                return i;
        }

        return -1;
    }

    /// <summary>
    /// For an owner being deleted: clients stop being sent what's on its turfs, though it may still be in their screen
    /// </summary>
    public void HandleOwnerDeletion() {
        if (_owner is DreamObjectMovable owner)
            _screenOverlaySystem?.UpdateVisTurfs(owner, []);
    }

    /// <summary>
    /// Puts what's in this list in the owner's appearance: movables by their entity, turfs by their coordinates
    /// </summary>
    private void UpdateAppearance() {
        if (_owner.Deleting || _owner.Deleted)
            return;

        var visTurfs = new List<VisTurf>();

        AtomManager.UpdateAppearance(_owner, appearance => {
            appearance.VisContents.Clear();
            appearance.VisTurfs.Clear();

            foreach (var visContent in _visContents) {
                switch (visContent.Atom) {
                    case DreamObjectMovable movable:
                        appearance.VisContents.Add(EntityManager.GetNetEntity(movable.Entity));
                        break;
                    case DreamObjectTurf turf:
                        visTurfs.Add(new(turf.X, turf.Y, turf.Z));
                        break;
                }
            }

            appearance.VisTurfs.AddRange(visTurfs);
        });

        if (_owner is DreamObjectMovable owner)
            _screenOverlaySystem?.UpdateVisTurfs(owner, visTurfs);
    }

    public override int GetLength() {
        return _visContents.Count;
    }

    public override bool ContainsKey(DreamValue value) {
        return value.TryGetValueAsDreamObject<DreamObjectAtom>(out var atom) && Contains(atom);
    }
}
