using OpenDreamRuntime.Map;
using OpenDreamRuntime.Procs;
using OpenDreamRuntime.Rendering;
using OpenDreamShared.Dream;
using Robust.Shared.Map;

namespace OpenDreamRuntime.Objects.Types;

[Virtual]
public class DreamObjectMovable : DreamObjectAtom {
    public EntityUid Entity;
    public readonly DMISpriteComponent SpriteComponent;
    public DreamObjectAtom? Loc;

    /// <summary>How many clients have this in their screen</summary>
    public int ScreenCount;

    // TODO: Cache this shit. GetWorldPosition is slow.
    public Vector2i Position => (Vector2i?)TransformSystem?.GetWorldPosition(_transformComponent) ?? (0, 0);
    public int X => Position.X;
    public int Y => Position.Y;
    public int Z => (int)_transformComponent.MapID;

    /// <summary>
    /// Our bounding box, in pixels from the bottom left of our loc. Null when it's exactly one tile. The step_* and bound_*
    /// vars set it.
    /// </summary>
    public DreamBounds.Box? CustomBounds { get; private set; }

    /// <summary>
    /// The tiles <see cref="CustomBounds"/> covers, relative to our loc. Null when that's our loc and nothing else, as it is
    /// for nearly everything. Each turf this covers has us in its contents.
    /// </summary>
    public DreamBounds.TileBlock? Reach { get; private set; }

    private readonly TransformComponent _transformComponent;
    private readonly MovableContentsList _contents;
    private string? _screenLoc;

    private string? ScreenLoc {
        get => _screenLoc;
        set => SetScreenLoc(value);
    }

    public DreamObjectParticles? Particles {
        get;
        set {
            if(field == value)
                return;

            // Swap first: releasing the old particles can delete them, and their deletion sets this property again
            var oldParticles = field;
            field = value;

            if(value is not null) {
                value.AddOwner(this);
                value.IncRef();
            }

            if(oldParticles is not null) {
                oldParticles.RemoveOwner(this);
                oldParticles.DecRef();
            }
        }
    }

    public DreamObjectMovable(DreamObjectDefinition objectDefinition) : base(objectDefinition) {
        Entity = AtomManager.CreateMovableEntity(this);
        SpriteComponent = EntityManager.GetComponent<DMISpriteComponent>(Entity);
        AtomManager.SetSpriteAppearance((Entity, SpriteComponent), AtomManager.GetAppearanceFromDefinition(ObjectDefinition));

        _transformComponent = EntityManager.GetComponent<TransformComponent>(Entity);
        _contents = new MovableContentsList(ObjectTree.List.ObjectDefinition, this);
    }

    public override void Initialize(DreamProcArguments args) {
        base.Initialize(args);

        ObjectDefinition.Variables["screen_loc"].TryGetValueAsString(out var screenLoc);
        ScreenLoc = screenLoc;

        if (EntityManager.TryGetComponent(Entity, out MetaDataComponent? metaData)) {
            MetaDataSystem?.SetEntityName(Entity, GetDisplayName(), metaData);
            MetaDataSystem?.SetEntityDescription(Entity, GetRTEntityDesc(), metaData);
        }

        UpdateCustomBounds();

        args.GetArgument(0).TryGetValueAsDreamObject<DreamObjectAtom>(out var loc);
        SetLoc(loc); //loc is set before /New() is ever called
    }

    protected override void HandleDeletion() {
        DeleteContents();

        // It leaves every screen, as in BYOND
        foreach (var client in DreamManager.Clients) {
            if (ScreenCount == 0)
                break;

            ((DreamObjectClient)client).Screen.Remove(new(this));
        }

        SetLoc(null);
        WalkManager.StopWalks(this);
        Particles = null;
        AtomManager.DeleteMovableEntity(this);

        _contents.DecRef();
        _contents.Delete();
        base.HandleDeletion();
    }

    /// <summary>
    /// What's in it is deleted first, as in BYOND. Each leaves right before its Del() runs, so that can still move the ones
    /// after it out.
    /// </summary>
    protected void DeleteContents() {
        while (_contents.First is { } movable) {
            movable.IncRef(); // Its loc may be all that keeps it
            try {
                movable.SetLoc(null);
                movable.Delete();
            } catch (Exception e) { // The rest still goes, and so does this
                DreamManager.HandleException(e, e.ToString());
            }
        }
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
                Loc?.IncRef();
                value = new(Loc);
                return true;
            case "bound_width":
            case "bound_height":
            case "step_size":
                // Defaults to the icon size. Movement and turf contents only care about which turfs the bounds cover.
                // step_size is only read back (e.g. to scale glide_size); it doesn't change how far Move() goes.
                if (base.TryGetVar(varName, out value) && !value.IsNull)
                    return true;

                value = new(DreamManager.WorldInstance.IconSize);
                return true;
            case "bound_x":
            case "bound_y":
            case "step_x":
            case "step_y":
                if (base.TryGetVar(varName, out value) && !value.IsNull)
                    return true;

                value = new(0);
                return true;
            case "screen_loc":
                value = (ScreenLoc != null) ? new(ScreenLoc) : DreamValue.Null;
                return true;
            case "contents":
                _contents.IncRef();
                value = new(_contents);
                return true;
            case "locs":
                // The turfs our bounds cover, or just our loc when we aren't on the map
                DantomList locs = ObjectTree.CreateList();
                if (DreamBounds.TryGetBox(this, DreamManager.WorldInstance.IconSize, out var box)) {
                    foreach (var turf in DreamBounds.GetTurfs(DreamMapManager, DreamManager.WorldInstance.IconSize, box))
                        locs.Add(new(turf));
                } else if (Loc != null) {
                    locs.Add(new(Loc));
                }

                value = new DreamValue(locs);
                return true;
            case "particles":
                Particles?.IncRef();
                value = new(Particles);
                return true;
            default:
                return base.TryGetVar(varName, out value);
        }
    }

    protected override void SetVar(string varName, DreamValue value) {
        switch (varName) {
            case "x":
            case "y":
            case "z": {
                int x = (varName == "x") ? value.MustGetValueAsInteger() : X;
                int y = (varName == "y") ? value.MustGetValueAsInteger() : Y;
                int z = (varName == "z") ? value.MustGetValueAsInteger() : Z;

                DreamMapManager.TryGetTurfAt((x, y), z, out var newLoc);
                SetLoc(newLoc);
                break;
            }
            case "loc": {
                if (!value.TryGetValueAsDreamObject<DreamObjectAtom>(out var newLoc) && !value.IsNull)
                    throw new DMException($"Invalid loc {value}");

                SetLoc(newLoc);
                break;
            }
            case "name":
            case "desc": {
                base.SetVar(varName, value); // Let DreamObjectAtom do its own name/desc handling

                if (varName == "name") {
                    MetaDataSystem?.SetEntityName(Entity, GetDisplayName());
                } else {
                    value.TryGetValueAsString(out string? valueStr);

                    MetaDataSystem?.SetEntityDescription(Entity, valueStr ?? string.Empty);
                }

                break;
            }
            case "bound_width":
            case "bound_height":
            case "bound_x":
            case "bound_y":
            case "step_x":
            case "step_y": {
                // Code that moves things often sets these to what they are already
                using var oldValue = GetVariable(varName);
                if (oldValue.Equals(value))
                    break;

                base.SetVar(varName, value);
                UpdateCustomBounds();
                break;
            }
            case "screen_loc":
                value.TryGetValueAsString(out var screenLoc);

                ScreenLoc = screenLoc;
                break;
            case "contents":
                _contents.SetContents(value);
                break;
            case "particles":
                value.TryGetValueAsDreamObject<DreamObjectParticles>(out var particles);

                Particles = particles;
                break;
            default:
                base.SetVar(varName, value);
                break;
        }
    }

    public void SetLoc(DreamObjectAtom? loc) {
        // Once it's deleted, what only its variables kept goes too, and the Del() of that can still try to move it. In BYOND
        // nothing refers to it anymore by then.
        var isGone = Deleting && !EntityManager.EntityExists(Entity);
        if (isGone)
            loc = null;

        // An area as loc puts the atom on the area's first turf, which becomes its loc, as BYOND does.
        // An area with no turfs stays the loc, and the atom is off the map.
        if (loc is DreamObjectArea area)
            loc = GetFirstTurf(area) ?? (DreamObjectAtom)area;

        // Nothing can be in itself, or in something that's in it. BYOND leaves it where it is.
        for (var container = loc as DreamObjectMovable; container != null; container = container.Loc as DreamObjectMovable) {
            if (container == this)
                return;
        }

        var oldLoc = Loc;

        loc?.IncRef();
        Loc = loc;

        // Putting it in what it's already in moves it to the end of the contents
        (oldLoc as DreamObjectMovable)?._contents.OnExited(this);
        (loc as DreamObjectMovable)?._contents.OnEntered(this);

        if (TransformSystem == null || isGone) {
            oldLoc?.DecRef();
            return;
        }

        if (DreamMapManager.TryGetCellAt(Position, Z, out var oldMapCell))
            oldMapCell.Movables.Remove(this);
        if (Reach != null && oldLoc is DreamObjectTurf oldTurf)
            RemoveReach(oldTurf);

        // Lights clients draw themselves (opendream_light()) are stopped by what's opaque, and DM code is told how bright
        // tiles are from them
        var stopsLight = ServerDreamLightsSystem.StopsLight(SpriteComponent.Appearance);
        if (stopsLight && oldMapCell != null)
            EntityManager.System<ServerDreamLightsSystem>().TurfContentsChanged(oldMapCell.Turf.X, oldMapCell.Turf.Y, oldMapCell.Turf.Z);

        switch (loc) {
            case DreamObjectTurf turf:
                TransformSystem.SetParent(Entity, DreamMapManager.GetZLevelEntity(turf.Z));
                TransformSystem.SetWorldPosition(Entity, new Vector2(turf.X, turf.Y));

                turf.Cell.Movables.Add(this);
                if (Reach != null)
                    AddReach(turf);
                if (stopsLight)
                    EntityManager.System<ServerDreamLightsSystem>().TurfContentsChanged(turf.X, turf.Y, turf.Z);
                if (oldLoc is null)
                    IncRef();
                break;
            case DreamObjectMovable movable:
                TransformSystem.SetParent(Entity, movable.Entity);
                TransformSystem.SetLocalPosition(Entity, Vector2.Zero);
                if (oldLoc is null)
                    IncRef();
                break;
            case DreamObjectArea: // An area with no turfs
                TransformSystem.SetParent(Entity, MapManager.GetMapOrInvalid(MapId.Nullspace));
                if (oldLoc is null)
                    IncRef();
                break;
            case null:
                TransformSystem.SetParent(Entity, MapManager.GetMapOrInvalid(MapId.Nullspace));
                if (oldLoc is not null)
                    DecRef();
                break;
            default:
                throw new ArgumentException($"Invalid loc {loc}");
        }

        // Release the old loc once this has moved: that can delete it, and its Del() may move this again
        oldLoc?.DecRef();
    }

    private void UpdateCustomBounds() {
        var iconSize = DreamManager.WorldInstance.IconSize;
        CustomBounds = DreamBounds.ReadCustomBounds(this, iconSize);

        var reach = DreamBounds.GetReach(CustomBounds, iconSize);
        if (reach == Reach)
            return;

        var turf = Loc as DreamObjectTurf;
        if (Reach != null && turf != null)
            RemoveReach(turf);

        Reach = reach;
        if (Reach != null && turf != null)
            AddReach(turf);
    }

    /// <summary>Puts us in the contents of the turfs we cover with our loc at this turf</summary>
    private void AddReach(DreamObjectTurf loc) {
        loc.Cell.MultiTileMovables++;

        foreach (var turf in DreamBounds.GetTurfs(DreamMapManager, DreamBounds.GetTilesAt(this, loc), loc.Z)) {
            if (turf != loc)
                (turf.Cell.Reaching ??= new()).Add(this);
        }
    }

    private void RemoveReach(DreamObjectTurf loc) {
        loc.Cell.MultiTileMovables--;

        foreach (var turf in DreamBounds.GetTurfs(DreamMapManager, DreamBounds.GetTilesAt(this, loc), loc.Z)) {
            if (turf != loc)
                turf.Cell.Reaching?.Remove(this);
        }
    }

    // The area's first turf in world order: lowest z, then lowest y, then lowest x
    private static DreamObjectTurf? GetFirstTurf(DreamObjectArea area) {
        DreamObjectTurf? first = null;
        foreach (var t in area.Turfs) {
            if (first == null || t.Z < first.Z || (t.Z == first.Z && (t.Y < first.Y || (t.Y == first.Y && t.X < first.X))))
                first = t;
        }

        return first;
    }

    private void SetScreenLoc(string? screenLoc) {
        _screenLoc = screenLoc;
        AtomManager.SetMovableScreenLoc(this, !string.IsNullOrEmpty(screenLoc) ? new ScreenLocation(screenLoc) : new ScreenLocation(0, 0, 0, 0));
    }
}
