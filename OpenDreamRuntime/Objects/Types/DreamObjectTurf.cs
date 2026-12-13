using OpenDreamRuntime.Map;
using OpenDreamRuntime.Procs;
using OpenDreamShared.Dream;

namespace OpenDreamRuntime.Objects.Types;

public sealed class DreamObjectTurf : DreamObjectAtom {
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

        if (Variables != null) {
            foreach (var varValue in Variables.Values)
                varValue.DecRef();

            Variables?.Clear();
        }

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

    protected override void HandleDeletion() {
        Contents.DecRef();
        Contents.Delete();
        base.HandleDeletion();
    }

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
            case "contents":
                Contents.IncRef();
                value = new(Contents);
                return true;
            default:
                return base.TryGetVar(varName, out value);
        }
    }

    protected override void SetVar(string varName, DreamValue value) {
        switch (varName) {
            case "density":
                IsDense = value.IsTruthy();
                break;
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
