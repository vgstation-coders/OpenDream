namespace OpenDreamRuntime.Objects.Types;

[Virtual]
public class DreamObjectAtom(DreamObjectDefinition objectDefinition) : DreamObject(objectDefinition) {
    private OverlaysList Overlays => _overlays ??= new(ObjectTree.List.ObjectDefinition, this, AppearanceSystem, false);
    private OverlaysList Underlays => _underlays ??= new(ObjectTree.List.ObjectDefinition, this, AppearanceSystem, true);
    public VisContentsList VisContents => _visContents ??= new(ObjectTree.List.ObjectDefinition, PvsOverrideSystem, this);
    private FiltersList Filters => _filters ??= new(ObjectTree.List.ObjectDefinition, this);
    private VisLocsList VisLocs => _visLocs ??= new(ObjectTree.List.ObjectDefinition, this);

    private OverlaysList? _overlays;
    private OverlaysList? _underlays;
    private VisContentsList? _visContents;
    private FiltersList? _filters;
    private VisLocsList? _visLocs;

    /// <summary>The vis_contents list, if something was ever put in it</summary>
    public VisContentsList? VisContentsOrNull => _visContents;

    /// <summary>
    /// The vis_contents lists this is in, in the order it was put in them. Only for <see cref="VisContentsList"/> to change.
    /// </summary>
    public LinkedList<VisContentsList>? VisHolders;

    protected string GetRTEntityDesc() {
        if (AtomManager.TryGetAppearance(this, out var appearance) && appearance.Desc != null)
            return appearance.Desc;

        return ObjectDefinition.Type;
    }

    /// <summary>
    /// Drops the cached filters list, whose filter objects mirror the appearance's filters,
    /// for when this atom gets a fresh appearance without them (a turf changing type, as in BYOND)
    /// </summary>
    protected void ResetFilters() {
        _filters?.DecRef();
        _filters = null;
    }

    protected override void HandleDeletion() {
        // It leaves the vis_contents it's in, as in BYOND
        while (VisHolders?.First is { } holder)
            holder.Value.Remove(new(this));

        _overlays?.DecRef();
        _underlays?.DecRef();
        _visContents?.HandleOwnerDeletion();
        _filters?.DecRef();
        _visLocs?.Delete();

        base.HandleDeletion();

        // Last, as it can delete what's in it. Any list DM code still has becomes null, as in BYOND.
        _visContents?.Delete();
    }

    /// <summary>
    /// Whether this atom's type has the var. Not every atom has every appearance var: an area has no glide_size, as
    /// in BYOND.
    /// </summary>
    private bool HasVar(string varName) => ObjectDefinition.Variables.ContainsKey(varName);

    protected override bool TryGetVar(string varName, out DreamValue value) {
        switch (varName) {
            // x/y/z/loc should be overriden by subtypes
            case "x":
            case "y":
            case "z":
                value = new(0);
                return true;
            case "loc":
                value = DreamValue.Null;
                return true;
            case "appearance":
                var appearanceCopy = AtomManager.MustGetAppearance(this).ToMutable();

                value = new(AtomManager.WithoutVisContents(appearanceCopy));
                return true;
            case "overlays":
                Overlays.IncRef();
                value = new(Overlays);
                return true;
            case "underlays":
                Underlays.IncRef();
                value = new(Underlays);
                return true;
            case "verbs":
                value = new(new VerbsList(ObjectTree, AtomManager, this));
                return true;
            case "filters":
                Filters.IncRef();
                value = new(Filters);
                return true;
            // Turfs and movables have these, areas don't
            case "vis_locs" when HasVar(varName):
                VisLocs.IncRef();
                value = new(VisLocs);
                return true;
            case "vis_contents" when HasVar(varName):
                VisContents.IncRef();
                value = new(VisContents);
                return true;

            default:
                if (AtomManager.IsValidAppearanceVar(varName) && HasVar(varName) &&
                    AtomManager.TryGetAppearance(this, out var appearance)) {
                    value = AtomManager.GetAppearanceVar(appearance, varName);
                    return true;
                }

                return base.TryGetVar(varName, out value);
        }
    }

    protected override void SetVar(string varName, DreamValue value) {
        switch (varName) {
            // Movables override these; areas and turfs can't change them, as in BYOND
            case "x":
            case "y":
            case "z":
            case "loc":
            case "pixloc" or "screen_loc" when this is not DreamObjectMovable:
            case "verbs": // Changed in place, as with verbs += /proc/x, never replaced
            case "locs":
                throw new DMException($"Cannot write to atom.{varName}.");
            case "appearance":
                if (!AtomManager.TryCreateAssignedAppearance(this, value, out var newAppearance))
                    return; // Ignore attempts to set an invalid appearance

                AtomManager.SetAtomAppearance(this, newAppearance);
                newAppearance.Dispose();
                break;
            case "overlays": {
                Overlays.Cut();

                if (value.TryGetValueAsDreamList(out var valueList)) {
                    // TODO: This should postpone UpdateAppearance until after everything is added
                    foreach (DreamValue overlayValue in valueList.Enumerate()) {
                        Overlays.Add(overlayValue);
                    }
                } else if (!value.IsNull) {
                    Overlays.Add(value);
                }

                break;
            }
            case "underlays": {
                Underlays.Cut();

                if (value.TryGetValueAsDreamList(out var valueList)) {
                    // TODO: This should postpone UpdateAppearance until after everything is added
                    foreach (DreamValue underlayValue in valueList.Enumerate()) {
                        Underlays.Add(underlayValue);
                    }
                } else if (!value.IsNull) {
                    Underlays.Add(value);
                }

                break;
            }
            case "vis_contents" when HasVar(varName):
                VisContents.SetValues(value);
                break;
            case "vis_locs" when HasVar(varName):
                VisLocs.SetValues(value);
                break;
            case "filters": {
                if (value.TryGetValueAsDreamList(out var ownFilters) && ownFilters == _filters)
                    break; // They stay as they are

                Filters.Cut();

                // filters = list("type"=...) or list(filter(...), filter(...))
                if (value.TryGetValueAsDreamList(out var valueList)) {
                    using var typeArg = valueList.GetElement(new("type"));

                    if (typeArg != DreamValue.Null) { // It's a single filter
                        var filterObject = DreamObjectFilter.TryCreateFilter(ObjectTree, valueList);
                        if (filterObject == null) // list() with invalid "type" is ignored
                            break;

                        Filters.Add(new(filterObject));
                        filterObject.DecRef();
                    } else { // It's a list of filters
                        foreach (var filter in valueList.Enumerate()) {
                            if (filter.TryGetValueAsDreamObject<DreamObjectFilter>(out _)) {
                                Filters.Add(filter); // Not made here, so not released here
                                continue;
                            }

                            if (!filter.TryGetValueAsDreamList(out var filterValues))
                                continue;

                            var filterObject = DreamObjectFilter.TryCreateFilter(ObjectTree, filterValues);
                            if (filterObject == null)
                                continue;

                            Filters.Add(new(filterObject));
                            filterObject.DecRef(); // Release the one made here, now that it is added
                        }
                    }
                } else if (!value.IsNull) {
                    Filters.Add(value);
                }

                break;
            }
            case "luminosity":
                // vg sets the same luminosity on every lit turf and lighting overlay over and over;
                // skip the appearance churn when nothing changes
                if (AtomManager.TryGetAppearance(this, out var currentAppearance) &&
                    currentAppearance.Luminosity == AtomManager.GetLuminosityValue(value))
                    break;

                goto default;
            default:
                if (AtomManager.IsValidAppearanceVar(varName) && HasVar(varName)) {
                    // Basically AtomManager.UpdateAppearance() but without the performance impact of using actions
                    using var appearance = AtomManager.MustGetAppearance(this).ToMutable();
                    AtomManager.SetAppearanceVar(appearance, varName, value);
                    AtomManager.SetAtomAppearance(this, appearance);
                    break;
                }

                base.SetVar(varName, value);
                break;
        }
    }
}
