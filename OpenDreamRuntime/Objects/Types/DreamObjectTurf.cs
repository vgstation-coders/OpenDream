using OpenDreamRuntime.Map;
using OpenDreamRuntime.Procs;
using OpenDreamShared.Dream;

namespace OpenDreamRuntime.Objects.Types;

public sealed class DreamObjectTurf : DreamObjectAtom {
    // A turf lasts as long as its place on the map. BYOND never garbage collects them.
    public override bool ShouldGarbageCollect => false;

    public readonly int X, Y, Z;
    public readonly TurfContentsList Contents;

    /// <summary>
    /// The appearance clients draw: <see cref="OwnAppearance"/> with the area's appearance as an overlay
    /// </summary>
    public ImmutableAppearance Appearance;

    /// <summary>
    /// The turf's appearance as DM code sees it, without its area's appearance. In BYOND, the area isn't one of the
    /// turf's overlays, and isn't copied along with its appearance.
    /// </summary>
    public ImmutableAppearance OwnAppearance;

    public IDreamMapManager.Cell Cell;
    public bool IsDense;

    /// <summary>
    /// Not BYOND behaviour: the turf's opendream_exposed var. Rain and snow fall on it (opendream_weather()).
    /// </summary>
    public bool IsExposed { get; private set; }

    private bool _isBeingReplaced;

    public DreamObjectTurf(DreamObjectDefinition objectDefinition, int x, int y, int z) : base(objectDefinition) {
        X = x;
        Y = y;
        Z = z;

        Cell = default!; // NEEDS to be set by DreamMapManager after creation
        Appearance = default!; // This will be set by DreamMapManager
        OwnAppearance = default!;
        Contents = new TurfContentsList(ObjectTree.List.ObjectDefinition, this);
    }

    public override void Initialize(DreamProcArguments args) {
        base.Initialize(args);

        ObjectDefinition.TryGetVariable("density", out var density);
        IsDense = density.IsTruthy();
    }

    public void SetTurfType(DreamObjectDefinition objectDefinition) {
        if (!objectDefinition.IsSubtypeOf(ObjectTree.Turf))
            throw new DMException($"Cannot set turf's type to {objectDefinition.Type}");

        ObjectDefinition = objectDefinition;

        // The new type starts with a fresh appearance: like BYOND, it drops the filters (vis_contents carry over)
        ResetFilters();

        ReleaseVariables();

        Initialize(new());
    }

    public void OnAreaChange(DreamObjectArea oldArea) {
        if (Cell == null!)
            return;

        // Draw the new area over our own appearance in place of the old one
        DreamMapManager.SetTurfAppearance(this, OwnAppearance);
    }

    public override void OperatorOutput(DreamValue b) {
        // Like BYOND, output reaches the players whose mobs stand on this turf,
        // but not those whose mobs are inside something on it
        if (Cell == null!)
            return;

        foreach (var movable in Contents.Movables) {
            if (movable is DreamObjectMob mob)
                mob.Connection?.OutputDreamValue(b);
        }
    }

    /// <summary>
    /// Like BYOND, calls Del() and then puts a new world.turf in this one's place, so there's never a hole in the map.
    /// References to the turf now refer to the new one, which keeps the area and everything on the turf.
    /// </summary>
    public override void Delete() {
        if (_isBeingReplaced || Deleting || Deleted)
            return;

        _isBeingReplaced = true;
        SpawnProc("Del").Dispose();
        _isBeingReplaced = false;

        DreamMapManager.SetDefaultTurf(this);
    }

    /// <summary>
    /// Deletes the turf without replacing it, for when its place on the map is gone
    /// </summary>
    public void DeleteWithCell() {
        base.Delete();
    }

    protected override void HandleDeletion() {
        Contents.DecRef();
        Contents.Delete();
        base.HandleDeletion();
    }

    public override bool IsListedVar(string varName) =>
        varName is not ("animate_movement" or "screen_loc" or "opendream_enter_contents");

    protected override bool TryGetVar(string varName, out DreamValue value) {
        switch (varName) {
            case "x":
                value = new(X);
                return true;
            case "y":
                value = new(Y);
                return true;
            case "z":
                value = new(Z);
                return true;
            case "loc":
                Cell.Area.IncRef();
                value = new(Cell.Area);
                return true;
            case "density":
                value = IsDense ? DreamValue.True : DreamValue.False;
                return true;
            case "opendream_exposed":
                value = IsExposed ? DreamValue.True : DreamValue.False;
                return true;
            case "contents":
                Contents.IncRef();
                value = new(Contents);
                return true;
            case "opendream_enter_contents": {
                if (!DreamManager.WorldInstance.LegacyMovement) {
                    value = DreamValue.Null;
                    return true;
                }

                if (!Cell.HasMultiTile)
                    goto case "contents";

                var singleTile = ObjectTree.CreateList();
                foreach (var movable in Cell.Movables) {
                    if (movable.Reach == null)
                        singleTile.Add(new(movable));
                }

                value = new(singleTile);
                return true;
            }
            default:
                return base.TryGetVar(varName, out value);
        }
    }

    protected override void SetVar(string varName, DreamValue value) {
        switch (varName) {
            case "density":
                IsDense = value.IsTruthy();
                break;
            case "opendream_exposed": {
                var wasExposed = IsExposed;

                IsExposed = value.IsTruthy();
                if (IsExposed != wasExposed)
                    DreamMapManager.UpdateTileFlags(this);

                break;
            }
            case "contents":
                Contents.Cut();

                if (value.TryGetValueAsDreamList(out var valueList)) {
                    foreach (DreamValue contentValue in valueList.Enumerate()) {
                        Contents.Add(contentValue);
                    }
                }

                break;
            default:
                base.SetVar(varName, value);
                break;
        }
    }
}
