using System.Linq;
using OpenDreamRuntime.Rendering;
using OpenDreamShared.Dream;
using Robust.Server.GameStates;

namespace OpenDreamRuntime.Objects.Types;

// atom or image vis_contents list
// Operates on an object's appearance
public sealed class VisContentsList : DreamList {
    private readonly PvsOverrideSystem? _pvsOverrideSystem;
    private readonly ServerScreenOverlaySystem? _screenOverlaySystem;

    private readonly List<DreamObjectAtom> _visContents = new();
    private readonly DreamObject _owner; // atom or image

    public VisContentsList(DreamObjectDefinition listDef, PvsOverrideSystem? pvsOverrideSystem, DreamObject atom) : base(listDef) {
        IoCManager.InjectDependencies(this);

        _pvsOverrideSystem = pvsOverrideSystem;
        _owner = atom;
        EntityManager.EntitySysManager.TryGetEntitySystem(out _screenOverlaySystem);
    }

    [Obsolete("Deprecated. Use Enumerate() or ToArray() instead.")]
    public override List<DreamValue> CopyKeys() {
        return Enumerate().ToList();
    }

    public override IEnumerable<DreamValue> Enumerate() {
        foreach (var visContent in _visContents)
            yield return new(visContent);
    }

    public override void Cut(int start = 1, int end = 0) {
        int count = _visContents.Count + 1;
        if (end == 0 || end > count) end = count;

        _visContents.RemoveRange(start - 1, end - start);
        UpdateAppearance();
    }

    /// <summary>
    /// Replaces everything in this list, as <c>vis_contents = list(...)</c> does, with one appearance update.
    /// </summary>
    /// <remarks>
    /// An update for each value would make and send every client an appearance for each, a camera console's 200 turfs
    /// growing one at a time.
    /// </remarks>
    public void SetValues(IEnumerable<DreamValue> values) {
        // All of them first: the values may be this list's own, as in vis_contents = vis_contents,
        // and one that can't be added leaves this list as it was
        var newContents = new List<DreamObjectAtom>();
        foreach (var value in values) {
            if (GetVisContent(value) is { } atom && !newContents.Contains(atom))
                newContents.Add(atom);
        }

        _visContents.Clear();
        foreach (var atom in newContents)
            AddVisContent(atom);

        UpdateAppearance();
    }

    public override DreamValue GetElement(DreamValue key) {
        if (!key.TryGetValueAsInteger(out var visContentsIndex) || visContentsIndex < 1)
            throw new DMException($"Invalid index into vis_contents list: {key}");
        if (visContentsIndex > _visContents.Count)
            throw new DMException($"Atom only has {_visContents.Count} vis_contents element(s), cannot index {visContentsIndex}");

        var value = _visContents[visContentsIndex - 1];
        value.IncRef();
        return new DreamValue(value);
    }

    public override void Set(DreamValue key, DreamValue value, bool allowGrowth = false) {
        throw new DMException("Cannot write to an index of a vis_contents list");
    }

    public override void Add(DreamValue value) {
        if (GetVisContent(value) is not { } atom || _visContents.Contains(atom))
            return; // vis_contents cannot contain nulls or duplicates

        AddVisContent(atom);
        UpdateAppearance();
    }

    public override void Remove(DreamValue value) {
        if (!value.TryGetValueAsDreamObject<DreamObjectAtom>(out var atom) || !_visContents.Remove(atom))
            return;

        UpdateAppearance();
    }

    /// <summary>
    /// <c>vis_contents += list(...)</c>, with one appearance update for all of them
    /// </summary>
    public override DreamValue OperatorAppend(DreamValue b) {
        if (!b.TryGetValueAsDreamList(out var bList))
            return base.OperatorAppend(b);

        var added = false;
        try {
            foreach (var value in bList.Enumerate().ToList()) { // It may be this list
                if (GetVisContent(value) is { } atom && !_visContents.Contains(atom)) {
                    AddVisContent(atom);
                    added = true;
                }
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

        var removed = false;
        foreach (var value in bList.Enumerate().ToList()) { // It may be this list
            if (value.TryGetValueAsDreamObject<DreamObjectAtom>(out var atom) && _visContents.Remove(atom))
                removed = true;
        }

        if (removed)
            UpdateAppearance();

        IncRef();
        return new DreamValue(this);
    }

    /// <returns>The atom a value puts in vis_contents, or null for a value that puts nothing in it</returns>
    private static DreamObjectAtom? GetVisContent(DreamValue value) {
        if (value.TryGetValueAsDreamObject<DreamObjectMovable>(out var movable))
            return movable;

        // Clients draw a turf from the map's tiles, and get what's on it from the view of the screen object holding it
        // (ServerScreenOverlaySystem)
        if (value.TryGetValueAsDreamObject<DreamObjectTurf>(out var turf))
            return turf;
        if (value == DreamValue.Null)
            return null;

        throw new DMException($"Cannot add {value} to a vis_contents list");
    }

    private void AddVisContent(DreamObjectAtom atom) {
        _visContents.Add(atom);

        // TODO: Only override the entity's visibility if its parent atom is visible
        if (atom is DreamObjectMovable movable)
            _pvsOverrideSystem?.AddGlobalOverride(movable.Entity);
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
        // A deleted movable has no entity to give. It's not removed when it's deleted, so it goes now.
        _visContents.RemoveAll(atom => atom.Deleted);

        var visTurfs = new List<VisTurf>();

        AtomManager.UpdateAppearance(_owner, appearance => {
            appearance.VisContents.Clear();
            appearance.VisTurfs.Clear();

            foreach (var atom in _visContents) {
                switch (atom) {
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
        if (!value.TryGetValueAsDreamObject<DreamObjectAtom>(out var dreamObject))
            return false;

        return _visContents.Contains(dreamObject);
    }
}
