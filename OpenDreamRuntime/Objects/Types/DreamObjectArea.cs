using OpenDreamShared.Dream;

namespace OpenDreamRuntime.Objects.Types;

public sealed class DreamObjectArea : DreamObjectAtom {
    // Areas are reference counted, but BYOND never garbage collects them
    public override bool ShouldGarbageCollect => false;

    public int X {
        get {
            UpdateCoordinateCache();
            return _cachedX!.Value;
        }
    }

    public int Y {
        get {
            UpdateCoordinateCache();
            return _cachedY!.Value;
        }
    }

    public int Z {
        get {
            UpdateCoordinateCache();
            return _cachedZ!.Value;
        }
    }

    public ImmutableAppearance Appearance;
    public readonly HashSet<DreamObjectTurf> Turfs;

    /// <summary>
    /// The area's luminosity var. Any non-zero value lights every turf in the area ("bathed in light"),
    /// but unlike other atoms an area's light doesn't spread past it.
    /// </summary>
    public int Luminosity { get; private set; }

    public bool IsLit => Luminosity != 0;

    /// <summary>
    /// Not BYOND behaviour: the area's opendream_outdoors var. Its turfs are lit by the sky over them (opendream_sky()).
    /// </summary>
    public bool Outdoors { get; private set; }

    private readonly AreaContentsList _contents;

    // Iterating all our turfs to find the one with the lowest coordinates is slow business
    private int? _cachedX, _cachedY, _cachedZ;

    public DreamObjectArea(DreamObjectDefinition objectDefinition) : base(objectDefinition) {
        Appearance = AppearanceSystem!.DefaultAppearance;
        Turfs = new();
        _contents = new(ObjectTree.List.ObjectDefinition, this);
        AtomManager.SetAtomAppearance(this, AtomManager.GetAppearanceFromDefinition(ObjectDefinition));

        objectDefinition.TryGetVariable("luminosity", out var luminosity);
        Luminosity = AtomManager.GetLuminosityValue(luminosity);
        Outdoors = objectDefinition.TryGetVariable("opendream_outdoors", out var outdoors) && outdoors.IsTruthy();
    }

    protected override void HandleDeletion() {
        _contents.DecRef();
        _contents.Delete();
        base.HandleDeletion();
    }

    /// <summary>
    /// Forces us to find the up-to-date "lowest" turf on next coordinate var access
    /// </summary>
    public void ResetCoordinateCache() {
        _cachedX = _cachedY = _cachedZ = null;
    }

    public override bool IsListedVar(string varName) =>
        varName is not ("loc" or "x" or "y" or "z" or "animate_movement" or "screen_loc");

    protected override bool TryGetVar(string varName, out DreamValue value) {
        switch (varName) {
            case "x" or "y" or "z" when Turfs.Count == 0: // An area with no turfs has no coordinates
                value = DreamValue.Null;
                return true;
            case "x":
                value = new(X);
                return true;
            case "y":
                value = new(Y);
                return true;
            case "z":
                value = new(Z);
                return true;
            case "contents":
                _contents.IncRef();
                value = new(_contents);
                return true;
            case "luminosity":
                value = new(Luminosity);
                return true;
            case "opendream_outdoors":
                value = new(Outdoors ? 1 : 0);
                return true;
            default:
                return base.TryGetVar(varName, out value);
        }
    }

    protected override void SetVar(string varName, DreamValue value) {
        switch (varName) {
            case "x":
            case "y":
            case "z":
                throw new DMException($"Cannot set coordinate var '{varName}' on an area");
            case "contents":
                // TODO
                break;
            case "luminosity": {
                // Kept out of the area's appearance: that is an overlay on every turf in the area,
                // so changing it would rebuild all of their appearances
                var wasLit = IsLit;

                Luminosity = AtomManager.GetLuminosityValue(value);
                if (IsLit != wasLit) {
                    // Send the turfs' new lit flag to clients
                    foreach (var turf in Turfs)
                        DreamMapManager.UpdateTileFlags(turf);
                }

                break;
            }
            case "opendream_outdoors": {
                var wasOutdoors = Outdoors;

                Outdoors = value.IsTruthy();
                if (Outdoors != wasOutdoors) {
                    // Send the turfs' new outdoors flag to clients, and work their light out again
                    foreach (var turf in Turfs)
                        DreamMapManager.UpdateOutdoors(turf);
                }

                break;
            }
            default:
                base.SetVar(varName, value);
                break;
        }
    }

    public override void OperatorOutput(DreamValue b) {
        // Like BYOND, output reaches the players whose mobs stand on one of this area's turfs,
        // but not those whose mobs are inside something else there
        foreach (var connection in DreamManager.Connections) {
            if (connection.Mob?.Loc is DreamObjectTurf turf && turf.Cell.Area == this)
                connection.OutputDreamValue(b);
        }
    }

    /// <summary>
    /// Updates our cached coordinates with the location of the "lowest" turf, if we don't already have them cached.
    /// <br/>
    /// The "lowest" turf is the turf with the lowest z, y, then x.
    /// </summary>
    private void UpdateCoordinateCache() {
        if (_cachedX != null)
            return;

        foreach (var turf in Turfs) {
            if (_cachedX != null) {
                if (turf.Z > _cachedZ)
                    continue;

                int index = turf.Y * DreamMapManager.Size.X + turf.X;
                if (index >= _cachedY * DreamMapManager.Size.X + _cachedX)
                    continue;
            }

            _cachedX = turf.X;
            _cachedY = turf.Y;
            _cachedZ = turf.Z;
        }

        // 0 if there were no turfs
        _cachedX ??= _cachedY = _cachedZ = 0;
    }
}
