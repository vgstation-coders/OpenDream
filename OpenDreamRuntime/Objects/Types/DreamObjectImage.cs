using System.Linq;
using OpenDreamRuntime.Procs;
using OpenDreamRuntime.Rendering;
using OpenDreamShared.Dream;
using Robust.Shared.Map;

namespace OpenDreamRuntime.Objects.Types;

public sealed class DreamObjectImage : DreamObject {
    public EntityUid Entity = EntityUid.Invalid;
    public readonly DMISpriteComponent? SpriteComponent;
    private DreamObject? _loc; // Not a reference that keeps the loc alive, as in BYOND
    private DreamList _overlays;
    private DreamList _underlays;
    private readonly DreamList _visContents;
    private readonly DreamList _filters;
    private DreamList? _verbs; // A /mutable_appearance's verbs var, a normal list. Only made once it's used.
    public readonly bool IsMutableAppearance;

    /// <summary>How many clients have this in their images</summary>
    public int ClientCount;

    /// <summary>What the clients that have this in their images were told it's on: an entity, or a turf's coordinates</summary>
    public (NetEntity Entity, Vector3 TurfCoords)? ClientTarget;

    /// <summary>
    /// A /mutable_appearance's own vars. Its overlays, underlays and verbs vars are lists apart from this,
    /// so use <see cref="UpdateMutableAppearance"/> where those matter too.
    /// </summary>
    public MutableAppearance? MutableAppearance;

    /// <summary>The vis_contents of an image. A /mutable_appearance's is a normal list.</summary>
    public VisContentsList? VisContents => _visContents as VisContentsList;

    private bool _convertingLists;

    /// <summary>
    /// All the args in /image/New() after "icon" and "loc", in their correct order
    /// </summary>
    private static readonly string[] IconCreationArgs = {
        "icon_state",
        "layer",
        "dir",
        "pixel_x",
        "pixel_y"
    };

    public DreamObjectImage(DreamObjectDefinition objectDefinition) : base(objectDefinition) {
        if (objectDefinition.IsSubtypeOf(ObjectTree.MutableAppearance)) {
            // /mutable_appearance.overlays and /mutable_appearance.underlays are normal lists
            _overlays = ObjectTree.CreateList();
            _underlays = ObjectTree.CreateList();
            _visContents = ObjectTree.CreateList();
            _filters = ObjectTree.CreateList();
            IsMutableAppearance = true;
        } else {
            _overlays = new OverlaysList(ObjectTree.List.ObjectDefinition, this, AppearanceSystem, false);
            _underlays = new OverlaysList(ObjectTree.List.ObjectDefinition, this, AppearanceSystem, true);
            _visContents = new VisContentsList(ObjectTree.List.ObjectDefinition, PvsOverrideSystem, this);
            _filters = new FiltersList(ObjectTree.List.ObjectDefinition, this);
            IsMutableAppearance = false;
            Entity = EntityManager.SpawnEntity(null, new MapCoordinates(0, 0, MapId.Nullspace)); //spawning an entity in nullspace means it never actually gets sent to any clients until it's placed on the map, or it gets a PVS override
            SpriteComponent = EntityManager.AddComponent<DMISpriteComponent>(Entity);
        }

        AtomManager.SetAtomAppearance(this, AtomManager.GetAppearanceFromDefinition(ObjectDefinition));
    }

    public override void Initialize(DreamProcArguments args) {
        base.Initialize(args);

        DreamValue icon = args.GetArgument(0);
        if (icon.IsNull || !AtomManager.TryCreateAppearanceFrom(icon, out var mutableAppearance)) {
            // Use a default appearance, but log a warning about it if icon wasn't null
            mutableAppearance = IsMutableAppearance ? MutableAppearance! : AtomManager.MustGetAppearance(this).ToMutable(); //object def appearance is created in the constructor
            if (!icon.IsNull)
                Logger.GetSawmill("opendream.image")
                    .Warning($"Attempted to create an /image from {icon}. This is invalid and a default image was created instead.");
        }

        int argIndex = 1;
        DreamValue loc = args.GetArgument(1);
        if (loc.TryGetValueAsDreamObject(out _loc)) { // If it's not a DreamObject, it's actually icon_state and not loc
            argIndex = 2;
        }

        foreach (string argName in IconCreationArgs) {
            var arg = args.GetArgument(argIndex++);
            if (arg.IsNull)
                continue;

            AtomManager.SetAppearanceVar(mutableAppearance, argName, arg);
            if (argName == "dir" && arg.TryGetValueAsInteger(out var argDir) && argDir > 0) {
                // If a dir is explicitly given in the constructor then overlays using this won't use their owner's dir
                // Setting dir after construction does not affect this
                // This is undocumented and I hate it
                mutableAppearance.InheritsDirection = false;
            }
        }

        AtomManager.SetAtomAppearance(this, mutableAppearance);
        mutableAppearance.Dispose();
        TakeListsFromAppearance();
    }

    /// <summary>
    /// Gives <see cref="MutableAppearance"/> the overlays, underlays and verbs that are on a /mutable_appearance's lists now.
    /// </summary>
    /// <remarks>
    /// BYOND does this whenever the mutable appearance is used as an appearance, not when something is put on the lists:
    /// an image changed in between shows the change. From then on the lists hold appearances, and it no longer does.
    /// </remarks>
    public MutableAppearance UpdateMutableAppearance() {
        if (Deleted)
            return MutableAppearance!;

        _convertingLists = true;
        try {
            MutableAppearance!.Overlays.Clear();
            MutableAppearance.Underlays.Clear();
            ConvertList(ref _overlays, MutableAppearance.Overlays);
            ConvertList(ref _underlays, MutableAppearance.Underlays);
            if (_verbs != null)
                AtomManager.SetAppearanceVar(MutableAppearance, "verbs", new(_verbs));
        } finally {
            _convertingLists = false;
        }

        return MutableAppearance;
    }

    private void ConvertList(ref DreamList list, List<ImmutableAppearance> appearances) {
        if (list.GetLength() == 0)
            return;

        var converted = ObjectTree.CreateList(list.GetLength());
        foreach (var value in list.Enumerate()) {
            if (CreateOverlay(value) is not { } overlay) // BYOND leaves out what can't be an overlay
                continue;

            appearances.Add(AppearanceSystem!.AddAppearance(overlay));
            converted.Add(new(overlay));
        }

        // A new list, because code that still has the old one no longer changes this with it
        ReplaceList(ref list, converted);
    }

    private MutableAppearance? CreateOverlay(DreamValue value) {
        // Not itself, nor one that this is an overlay of
        if (value.IsNull || value.RefEqualsObject(this) || value.TryGetValueAsDreamObject<DreamObjectImage>(out var image) && image._convertingLists)
            return null;

        return OverlaysList.CreateOverlayAppearance(AtomManager, value, MutableAppearance!.Icon);
    }

    /// <summary>
    /// Fills a /mutable_appearance's overlays, underlays and verbs lists after <see cref="MutableAppearance"/> was set to a whole appearance
    /// </summary>
    private void TakeListsFromAppearance() {
        if (!IsMutableAppearance)
            return;

        TakeList(ref _overlays, MutableAppearance!.Overlays);
        TakeList(ref _underlays, MutableAppearance.Underlays);
        _verbs?.DecRef();
        _verbs = null;
    }

    private void TakeList(ref DreamList list, List<ImmutableAppearance> appearances) {
        if (appearances.Count == 0 && list.GetLength() == 0)
            return;

        var taken = ObjectTree.CreateList(appearances.Count);
        foreach (var appearance in appearances)
            taken.Add(new(appearance.ToMutable()));

        ReplaceList(ref list, taken);
    }

    /// <summary>
    /// Sets the overlays or underlays var of a /mutable_appearance, which are normal lists and not the special OverlaysList.<br/>
    /// A list is copied. Anything else becomes the only overlay, or leaves none if it can't be one.
    /// </summary>
    private void SetMutableAppearanceList(ref DreamList list, DreamValue value) {
        if (value.TryGetValueAsDreamList(out var valueList)) {
            ReplaceList(ref list, valueList.ToDantomList());
            return;
        }

        var newList = ObjectTree.CreateList();
        if (CreateOverlay(value) is { } overlay)
            newList.Add(new(overlay));

        ReplaceList(ref list, newList);
    }

    private static void ReplaceList(ref DreamList list, DreamList newList) {
        var oldList = list;

        list = newList;
        oldList.DecRef();
    }

    private DreamList CreateVerbsList() {
        var verbs = ObjectTree.CreateList(MutableAppearance!.Verbs.Count);

        if (VerbSystem != null) {
            foreach (var verbId in MutableAppearance.Verbs)
                verbs.Add(new(VerbSystem.GetVerb(verbId)));
        }

        return verbs;
    }

    // A mutable appearance has these at compile time only
    private bool IsCompileTimeOnly(string varName) =>
        IsMutableAppearance && varName is "pixloc" or "vis_locs" or "vis_flags";

    public override bool IsListedVar(string varName) => !IsCompileTimeOnly(varName);

    protected override bool TryGetVar(string varName, out DreamValue value) {
        // TODO: filters, transform
        switch(varName) {
            case "pixloc" or "vis_locs" when IsCompileTimeOnly(varName):
                throw new DMException($"undefined variable /var/{varName}");
            case "loc": {
                _loc?.IncRef();
                value = new(_loc);
                return true;
            }
            case "overlays":
                _overlays.IncRef();
                value = new(_overlays);
                return true;
            case "underlays":
                _underlays.IncRef();
                value = new(_underlays);
                return true;
            case "vis_contents":
                _visContents.IncRef();
                value = new(_visContents);
                return true;
            case "filters":
                _filters.IncRef();
                value = new(_filters);
                return true;
            case "verbs" when IsMutableAppearance:
                _verbs ??= CreateVerbsList();
                _verbs.IncRef();
                value = new(_verbs);
                return true;
            case "verbs":
                value = new(new VerbsList(ObjectTree, AtomManager, this));
                return true;
            default: {
                // Only those of its vars: an image has no vis_flags, unlike a mutable appearance
                if (AtomManager.IsValidAppearanceVar(varName) && ObjectDefinition.Variables.ContainsKey(varName)) {
                    if (IsMutableAppearance)
                        value = AtomManager.GetAppearanceVar(varName == "appearance" ? UpdateMutableAppearance() : MutableAppearance!, varName);
                    else
                        value = AtomManager.GetAppearanceVar(AtomManager.MustGetAppearance(this), varName);

                    return true;
                } else {
                    return base.TryGetVar(varName, out value);
                }
            }
        }
    }

    protected override void SetVar(string varName, DreamValue value) {
        switch (varName) {
            case "pixloc" or "vis_locs" when IsCompileTimeOnly(varName):
                throw new DMException($"Undefined variable /var/{varName}");
            case "particles": // BYOND ignores it, though an image has no particles var
                break;
            case "verbs" when !IsMutableAppearance: // Changed in place, as with verbs += /proc/x, never replaced
                throw new DMException("Cannot write to atom.verbs.");
            case "verbs": {
                // Takes one proc or a list of them, and leaves out anything else
                var newVerbs = ObjectTree.CreateList();
                foreach (var verb in value.TryGetValueAsDreamList(out var verbs) ? verbs.Enumerate() : [value]) {
                    if (verb.TryGetValueAsProc(out _))
                        newVerbs.Add(verb);
                }

                _verbs?.DecRef();
                _verbs = newVerbs;
                break;
            }
            case "contents":
                throw new DMException("special list may not be cut");
            case "appearance": // Appearance var is mutable, don't use AtomManager.SetAppearanceVar()
                // A /mutable_appearance keeps nothing it had
                if (!(IsMutableAppearance
                        ? AtomManager.TryCreateAppearanceFrom(value, out var newAppearance)
                        : AtomManager.TryCreateAssignedAppearance(this, value, out newAppearance)))
                    return; // Ignore attempts to set an invalid appearance

                AtomManager.SetAtomAppearance(this, newAppearance);
                newAppearance.Dispose();
                TakeListsFromAppearance();
                break;
            case "loc":
                value.TryGetValueAsDreamObject(out var loc);
                SetLoc(loc);
                break;
            case "overlays" when IsMutableAppearance:
                SetMutableAppearanceList(ref _overlays, value);
                break;
            case "overlays": {
                value.TryGetValueAsDreamList(out var valueList);

                _overlays.Cut();

                if (valueList != null) {
                    // TODO: This should postpone UpdateAppearance until after everything is added
                    foreach (DreamValue overlayValue in valueList.Enumerate()) {
                        _overlays.Add(overlayValue);
                    }
                } else if (!value.IsNull) {
                    _overlays.Add(value);
                }

                break;
            }
            case "underlays" when IsMutableAppearance:
                SetMutableAppearanceList(ref _underlays, value);
                break;
            case "underlays": {
                value.TryGetValueAsDreamList(out var valueList);

                _underlays.Cut();

                if (valueList != null) {
                    // TODO: This should postpone UpdateAppearance until after everything is added
                    foreach (DreamValue underlayValue in valueList.Enumerate()) {
                        _underlays.Add(underlayValue);
                    }
                } else if (!value.IsNull) {
                    _underlays.Add(value);
                }

                break;
            }
            case "vis_contents": {
                value.TryGetValueAsDreamList(out var valueList);

                if (VisContents != null) { // One appearance update for all of them
                    VisContents.SetValues(value);
                    break;
                }

                _visContents.Cut();

                if (valueList != null) {
                    foreach (DreamValue visContentValue in valueList.Enumerate()) {
                        _visContents.Add(visContentValue);
                    }
                } else if (!value.IsNull) {
                    _visContents.Add(value);
                }

                break;
            }
            case "filters": {
                value.TryGetValueAsDreamList(out var valueList);
                if (valueList == _filters)
                    break; // They stay as they are

                _filters.Cut();

                // filters = list("type"=...) or list(filter(...), filter(...))
                if (valueList != null) { // filters = list("type"=...)
                    using var typeArg = valueList.GetElement(new("type"));

                    if (typeArg != DreamValue.Null) { // It's a single filter
                        var filterObject = DreamObjectFilter.TryCreateFilter(ObjectTree, valueList);
                        if (filterObject == null) // list() with invalid "type" is ignored
                            break;

                        _filters.Add(new(filterObject));
                        filterObject.DecRef();
                    } else { // It's a list of filters
                        foreach (var filter in valueList.Enumerate()) {
                            if (filter.TryGetValueAsDreamObject<DreamObjectFilter>(out _)) {
                                _filters.Add(filter); // Not made here, so not released here
                                continue;
                            }

                            if (!filter.TryGetValueAsDreamList(out var filterValues))
                                continue;

                            var filterObject = DreamObjectFilter.TryCreateFilter(ObjectTree, filterValues);
                            if (filterObject == null)
                                continue;

                            _filters.Add(new(filterObject));
                            filterObject.DecRef(); // Release the one made here, now that it is added
                        }
                    }
                } else if (!value.IsNull) {
                    _filters.Add(value);
                }

                break;
            }
            case "override": {
                using var mutableAppearance = IsMutableAppearance ? MutableAppearance! : AtomManager.MustGetAppearance(this).ToMutable();
                mutableAppearance.Override = value.IsTruthy();
                AtomManager.SetAtomAppearance(this, mutableAppearance);
                break;
            }
            default:
                if (AtomManager.IsValidAppearanceVar(varName)) {
                    using var mutableAppearance = IsMutableAppearance ? MutableAppearance! : AtomManager.MustGetAppearance(this).ToMutable();
                    AtomManager.SetAppearanceVar(mutableAppearance, varName, value);
                    AtomManager.SetAtomAppearance(this, mutableAppearance);
                    break;
                }

                base.SetVar(varName, value);
                break;
        }
    }

    public DreamObject? GetAttachedLoc() {
        return _loc;
    }

    private void SetLoc(DreamObject? loc) {
        if (loc == _loc)
            return;

        // Clients keep an image with what it's on, so those that have this take it off the old loc and put it on the new one
        var viewers = ClientCount == 0 ? [] : DreamManager.Clients.Cast<DreamObjectClient>()
            .Where(client => client.Images.ContainsKey(new(this))).Take(ClientCount).ToArray();

        foreach (var viewer in viewers)
            EntityManager.System<ServerClientImagesSystem>().RemoveImageObject(viewer.Connection, this);

        _loc = loc; // An image holds no reference to its loc, as in BYOND, so there is none to release here
        ClientTarget = null;

        foreach (var viewer in viewers)
            EntityManager.System<ServerClientImagesSystem>().AddImageObject(viewer.Connection, this);
    }

    protected override void HandleDeletion() {
        // It leaves every client's images, as in BYOND
        foreach (var client in DreamManager.Clients) {
            if (ClientCount == 0)
                break;

            ((DreamObjectClient)client).Images.Remove(new(this));
        }

        if (Entity != EntityUid.Invalid) {
            EntityManager.DeleteEntity(Entity);
        }

        MutableAppearance?.Dispose();
        _overlays.DecRef();
        _underlays.DecRef();
        _filters.DecRef();
        _verbs?.DecRef();
        base.HandleDeletion();

        _visContents.DecRef();
        VisContents?.Delete(); // Any list DM code still has becomes null, as with an atom's
    }
}
