using System.Globalization;
using DMCompiler.Bytecode;
using OpenDreamRuntime.Map;
using OpenDreamRuntime.Procs.Native;
using OpenDreamRuntime.Rendering;
using OpenDreamRuntime.Resources;
using OpenDreamShared.Dream;

namespace OpenDreamRuntime.Objects.Types;

public sealed class DreamObjectClient : DreamObject {
    public readonly DreamConnection Connection;
    public readonly ClientScreenList Screen;
    public readonly ClientImagesList Images;
    public readonly ClientVerbsList ClientVerbs;
    public ViewRange View { get; private set; }
    public bool ShowPopupMenus { get; private set; } = true;

    /// <summary>Whether control_freak lets the player use macros of their own</summary>
    public bool AllowsPlayerMacros { get; private set; } = true;

    public IconResource? CursorIcon;

    /// <summary>An appearance with client.color, or null if it was never set. <see cref="ServerClientColorSystem"/> sets it.</summary>
    public ImmutableAppearance? Color;

    /// <summary>What animate() is doing to the color</summary>
    public SpriteAnimations? ColorAnimations;

    private readonly ServerClientColorSystem? _colorSystem;

    // The flags of control_freak, as in DMStandard/Defines.dm
    private const int ControlFreakAll = 1 << 0;
    private const int ControlFreakMacros = 1 << 2;

    public DreamObjectClient(DreamObjectDefinition objectDefinition, DreamConnection connection, ServerScreenOverlaySystem? screenOverlaySystem, ServerClientImagesSystem? clientImagesSystem) : base(objectDefinition) {
        Connection = connection;
        Screen = new(ObjectTree, screenOverlaySystem, Connection);
        ClientVerbs = new(ObjectTree, this);
        Images = new(ObjectTree, clientImagesSystem, Connection);

        DreamManager.Clients.Add(this);

        View = DreamManager.WorldInstance.DefaultView;

        if (EntityManager.TrySystem(out _colorSystem) && objectDefinition.Variables.TryGetValue("color", out var color))
            _colorSystem.SetColor(this, color);

        if (objectDefinition.Variables.TryGetValue("control_freak", out var controlFreak))
            AllowsPlayerMacros = LetsPlayerUseMacros(controlFreak);
    }

    /// <summary>
    /// CONTROL_FREAK_MACROS turns the player's own macros off, or back on if CONTROL_FREAK_ALL turned everything off
    /// </summary>
    public static bool LetsPlayerUseMacros(DreamValue controlFreak) {
        var flags = controlFreak.TryGetValueAsInteger(out var value) ? value : 0;

        return ((flags & ControlFreakAll) != 0) == ((flags & ControlFreakMacros) != 0);
    }

    protected override void HandleDeletion() {
        Connection.Session?.Channel.Disconnect("Your client object was deleted");
        DreamManager.Clients.Remove(this);

        Screen.DecRef();
        ClientVerbs.DecRef();
        Images.DecRef();

        base.HandleDeletion();

        // The network only reports it later, and nothing should use this client until then
        Connection.HandleDisconnection();
    }

    protected override bool TryGetVar(string varName, out DreamValue value) {
        switch (varName) {
            case "ckey":
                value = new(DreamProcNativeHelpers.Ckey(Connection.Key));
                return true;
            case "key":
                value = new(Connection.Key);
                return true;
            case "mob":
                Connection.Mob?.IncRef();
                value = new(Connection.Mob);
                return true;
            case "statobj":
                Connection.StatObj.IncRef();
                value = Connection.StatObj;
                return true;
            case "eye":
                Connection.Eye?.IncRef();
                value = new(Connection.Eye);
                return true;
            case "view":
                // Number if square & centerable, string representation otherwise
                if (View.CanSquareRange) {
                    value = new DreamValue(View.SquareRange.Value);
                } else {
                    value = new DreamValue(View.ToString());
                }

                return true;
            case "bounds":
            case "bound_x":
            case "bound_y":
            case "bound_width":
            case "bound_height":
                value = GetBoundsVar(varName);
                return true;
            case "computer_id":
                value = new(DreamConnection.GetComputerId(Connection.Key));
                return true;
            case "opendream_user_id":
                value = new(Connection.UserId.ToString());
                return true;
            case "opendream_account_created":
                value = Connection.AccountCreated is { } created
                    ? new(created.ToUniversalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))
                    : DreamValue.Null;
                return true;
            case "address":
                // TODO: Session could be null if this is gotten from /mob/Logout() or /client/Del()
                // BYOND's behavior there needs tested
                value = new(DreamConnection.GetAddressText(Connection.Session!.Channel.RemoteEndPoint.Address));
                return true;
            case "inactivity":
                value = new(0); // TODO
                return true;
            case "timezone":
                value = new(0); // TODO
                return true;
            case "statpanel":
                value = Connection.SelectedStatPanel is null ? DreamValue.Null : new(Connection.SelectedStatPanel);
                return true;
            case "connection":
                value = new(DreamConnection.ConnectionType);
                return true;
            case "screen":
                Screen.IncRef();
                value = new(Screen);
                return true;
            case "verbs":
                ClientVerbs.IncRef();
                value = new(ClientVerbs);
                return true;
            case "show_popup_menus":
                value = new(ShowPopupMenus ? 1 : 0);
                return true;
            case "images":
                Images.IncRef();
                value = new(Images);
                return true;
            case "mouse_pointer_icon":
                value = CursorIcon is null ? DreamValue.Null : new(CursorIcon);
                return true;
            case "color":
                value = Color is null ? DreamValue.Null : AtomManager.GetAppearanceVar(Color, varName);
                return true;
            default:
                return base.TryGetVar(varName, out value);
        }
    }

    /// <summary>
    /// The part of the map the client sees, in pixels from (1, 1), or null when its eye isn't on the map
    /// </summary>
    private DreamValue GetBoundsVar(string varName) {
        if (Connection.Eye is not { Deleted: false } eye)
            return DreamValue.Null;

        var position = AtomManager.GetAtomPosition(eye);
        if (position.Z == 0)
            return DreamValue.Null;

        var box = DreamBounds.GetViewBox(View, position, DreamManager.WorldInstance.IconSize);

        switch (varName) {
            case "bound_x":
                return new(box.Left + 1);
            case "bound_y":
                return new(box.Bottom + 1);
            case "bound_width":
                return new(box.Width);
            case "bound_height":
                return new(box.Height);
            default: {
                var bounds = ObjectTree.CreateList(5);
                foreach (var number in (ReadOnlySpan<int>)[box.Left + 1, box.Bottom + 1, box.Width, box.Height, box.Z])
                    bounds.Add(new(number));

                return new(bounds);
            }
        }
    }

    protected override void SetVar(string varName, DreamValue value) {
        switch (varName) {
            case "mob": {
                value.TryGetValueAsDreamObject<DreamObjectMob>(out var newMob);

                Connection.Mob = newMob;
                break;
            }
            case "statobj":
                Connection.StatObj = value; // The connection holds the reference
                break;
            case "eye": {
                value.TryGetValueAsDreamObject<DreamObjectAtom>(out var newEye);
                if (newEye is not (DreamObjectMovable or DreamObjectTurf or null)) {
                    throw new DMException($"Cannot set eye to {value}"); // TODO: BYOND allows an area, and shows nothing
                }

                Connection.Eye = value.IsNull ? null : newEye; // The connection holds the reference
                break;
            }
            case "view": {
                if (value.TryGetValueAsInteger(out var viewInt)) {
                    View = new(viewInt);
                } else if (value.TryGetValueAsString(out var viewStr)) {
                    View = new(viewStr);
                } else {
                    View = DreamManager.WorldInstance.DefaultView;
                }

                Connection.SendClientInfoUpdate();
                break;
            }
            case "show_popup_menus": {
                // TODO: See what BYOND does with non-integer values. Per the ref only 0 should disable, but this needs to be verified.
                if (value.TryGetValueAsInteger(out var viewInt) && viewInt == 0) {
                    ShowPopupMenus = false;
                } else {
                    ShowPopupMenus = true;
                }

                Connection.SendClientInfoUpdate();
                break;
            }
            case "control_freak": {
                base.SetVar(varName, value);
                AllowsPlayerMacros = LetsPlayerUseMacros(value);

                Connection.SendClientInfoUpdate();
                break;
            }
            case "screen": {
                if (value.RefEqualsObject(Screen)) // screen = screen
                    break;

                Screen.Cut();

                if (value.TryGetValueAsDreamList(out var valueList)) {
                    foreach (DreamValue screenValue in valueList.Enumerate()) {
                        Screen.Add(screenValue);
                    }
                } else if (!value.IsNull) {
                    Screen.Add(value);
                }

                break;
            }
            case "images": {
                if (value.RefEqualsObject(Images))
                    break;

                Images.Cut();

                if (value.TryGetValueAsDreamList(out var valueList)) {
                    foreach (DreamValue screenValue in valueList.Enumerate()) {
                        Images.Add(screenValue);
                    }
                } else if (!value.IsNull) {
                    Images.Add(value);
                }

                break;
            }
            case "verbs": {
                ClientVerbs.Cut();

                if (value.TryGetValueAsDreamList(out var valueList)) {
                    foreach (DreamValue verbValue in valueList.Enumerate()) {
                        ClientVerbs.Add(verbValue);
                    }
                } else {
                    ClientVerbs.Add(value);
                }

                break;
            }
            case "color":
                _colorSystem?.SetColor(this, value);
                break;
            case "statpanel":
                if (!value.TryGetValueAsString(out var statPanel))
                    return;

                Connection.SelectedStatPanel = statPanel;
                break;
            case "mouse_pointer_icon":
                //resolve the value to an icon file
                CursorIcon = DreamResourceManager.TryLoadIcon(value, out var iconResource) ? iconResource : null;

                Connection.SendClientInfoUpdate();
                break;
            default:
                base.SetVar(varName, value);
                break;
        }
    }

    public override void OperatorOutput(DreamValue b) {
        Connection.OutputDreamValue(b);
    }

    public override string GetDisplayName(StringFormatEncoder.FormatSuffix? suffix = null, ProcState? state = null) {
        // It's correct that this ignores operator"".
        return Connection.Key;
    }
}
