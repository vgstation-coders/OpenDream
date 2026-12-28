using System.Linq;
using OpenDreamClient.Interface.Controls;
using OpenDreamShared.Interface.Descriptors;
using OpenDreamShared.Interface.DMF;
using Robust.Client.Input;
using Robust.Client.UserInterface;
using Robust.Shared.Input;
using Robust.Shared.Input.Binding;
using Robust.Shared.Player;
using Key = Robust.Client.Input.Keyboard.Key;

namespace OpenDreamClient.Interface;

public sealed class InterfaceMacroSet : InterfaceElement {
    public readonly Dictionary<string, InterfaceMacro> Macros = new();

    private const string InputContextPrefix = "macroSet_";

    private readonly IInputManager _inputManager;
    private readonly IInputCmdContext _inputContext;
    private readonly IUserInterfaceManager _uiManager;

    private readonly string _inputContextName;

    private readonly ISawmill _sawmill = Logger.GetSawmill("opendream.macroset");

    public InterfaceMacroSet(MacroSetDescriptor descriptor, IInputManager inputManager, IUserInterfaceManager uiManager) : base(descriptor) {
        _inputManager = inputManager;
        _uiManager = uiManager;

        _inputContextName = $"{InputContextPrefix}{ElementDescriptor.Id}";
        if (inputManager.Contexts.TryGetContext(_inputContextName, out var existingContext)) {
            _inputContext = existingContext;
        } else {
            _inputContext = inputManager.Contexts.New(_inputContextName, "common");
        }

        foreach (MacroDescriptor macro in descriptor.Macros) {
            AddChild(macro);
        }
    }

    public override void AddChild(ElementDescriptor descriptor) {
        if (descriptor is not MacroDescriptor macroDescriptor)
            throw new ArgumentException($"Attempted to add a {descriptor} to a macro set", nameof(descriptor));

        Macros.Add(macroDescriptor.Id.AsRaw(), new InterfaceMacro(_inputContextName, macroDescriptor, _inputManager, _inputContext, _uiManager));
    }

    /// <summary>
    /// Whether one of the macros that work while an INPUT control has the focus is on this key combination.
    /// +UP macros don't count, as they leave the press to the text box.
    /// </summary>
    internal bool HasMacroIn(InputLineEdit input, IKeyBinding binding) {
        return Macros.Values.Any(macro => macro.WorksIn(input) && !macro.IsRelease && macro.Binding is { } macroBinding &&
                                          macroBinding.BaseKey == binding.BaseKey && macroBinding.Mod1 == binding.Mod1 &&
                                          macroBinding.Mod2 == binding.Mod2 && macroBinding.Mod3 == binding.Mod3);
    }

    /// <summary>Whether what the player types goes to the command bar without clicking it, see <see cref="ParsedKeybind.KeepsTypingFromInput"/></summary>
    public bool LeavesTypingToInput => !Macros.Values.Any(macro => macro.KeepsTypingFromInput);

    public bool IsActive => _inputManager.Contexts.ActiveContext == _inputContext;

    public static void SetActive(IInputManager inputManager, InterfaceMacroSet? macroSet) {
        if (macroSet is not null) {
            macroSet._sawmill.Verbose($"Activating macroset {macroSet.Id}");
        }

        inputManager.Contexts.SetActiveContext(GetContextName(macroSet));
    }

    /// <summary>The input context to have active for a macro set to work</summary>
    public static string GetContextName(InterfaceMacroSet? macroSet) {
        // Without one it's RT's default input context, to ensure things like buttons still work
        return macroSet is null ? "common" : $"{InputContextPrefix}{macroSet.Id}";
    }
}

public struct ParsedKeybind {
    public bool Up;
    public bool Rep;
    public bool Shift;
    public bool Ctrl;
    public bool Alt;
    public bool IsAny;
    public bool IsCenter;
    public Key? Key;

    /// <inheritdoc cref="Types(Key, bool, bool)"/>
    public bool TypesInInput => Key is { } key && (IsCenter ? !Ctrl && !Alt : Types(key, Ctrl || Alt, Up));

    /// <summary>
    /// Whether a macro set with this macro in it keeps typing from the command bar while the map has the focus. In BYOND
    /// a macro on any letter or digit does, unless it takes Ctrl or Alt, as does an ANY macro.
    /// </summary>
    public bool KeepsTypingFromInput => IsAny || (!Ctrl && !Alt && Key is
        (>= Keyboard.Key.A and <= Keyboard.Key.Z) or (>= Keyboard.Key.Num0 and <= Keyboard.Key.Num9));

    // Any case works in a skin, but ANY macros send these names as they are here, so they need BYOND's casing
    private static readonly Dictionary<string, Key> KeysByName = new(StringComparer.OrdinalIgnoreCase) {
        {"A", Keyboard.Key.A},
        {"B", Keyboard.Key.B},
        {"C", Keyboard.Key.C},
        {"D", Keyboard.Key.D},
        {"E", Keyboard.Key.E},
        {"F", Keyboard.Key.F},
        {"G", Keyboard.Key.G},
        {"H", Keyboard.Key.H},
        {"I", Keyboard.Key.I},
        {"J", Keyboard.Key.J},
        {"K", Keyboard.Key.K},
        {"L", Keyboard.Key.L},
        {"M", Keyboard.Key.M},
        {"N", Keyboard.Key.N},
        {"O", Keyboard.Key.O},
        {"P", Keyboard.Key.P},
        {"Q", Keyboard.Key.Q},
        {"R", Keyboard.Key.R},
        {"S", Keyboard.Key.S},
        {"T", Keyboard.Key.T},
        {"U", Keyboard.Key.U},
        {"V", Keyboard.Key.V},
        {"W", Keyboard.Key.W},
        {"X", Keyboard.Key.X},
        {"Y", Keyboard.Key.Y},
        {"Z", Keyboard.Key.Z},
        {"0", Keyboard.Key.Num0},
        {"1", Keyboard.Key.Num1},
        {"2", Keyboard.Key.Num2},
        {"3", Keyboard.Key.Num3},
        {"4", Keyboard.Key.Num4},
        {"5", Keyboard.Key.Num5},
        {"6", Keyboard.Key.Num6},
        {"7", Keyboard.Key.Num7},
        {"8", Keyboard.Key.Num8},
        {"9", Keyboard.Key.Num9},
        {"F1", Keyboard.Key.F1},
        {"F2", Keyboard.Key.F2},
        {"F3", Keyboard.Key.F3},
        {"F4", Keyboard.Key.F4},
        {"F5", Keyboard.Key.F5},
        {"F6", Keyboard.Key.F6},
        {"F7", Keyboard.Key.F7},
        {"F8", Keyboard.Key.F8},
        {"F9", Keyboard.Key.F9},
        {"F10", Keyboard.Key.F10},
        {"F11", Keyboard.Key.F11},
        {"F12", Keyboard.Key.F12},
        {"F13", Keyboard.Key.F13},
        {"F14", Keyboard.Key.F14},
        {"F15", Keyboard.Key.F15},
        {"F16", Keyboard.Key.F16},
        {"F17", Keyboard.Key.F17},
        {"F18", Keyboard.Key.F18},
        {"F19", Keyboard.Key.F19},
        {"F20", Keyboard.Key.F20},
        {"F21", Keyboard.Key.F21},
        {"F22", Keyboard.Key.F22},
        {"F23", Keyboard.Key.F23},
        {"F24", Keyboard.Key.F24},
        {"Numpad0", Keyboard.Key.NumpadNum0},
        {"Numpad1", Keyboard.Key.NumpadNum1},
        {"Numpad2", Keyboard.Key.NumpadNum2},
        {"Numpad3", Keyboard.Key.NumpadNum3},
        {"Numpad4", Keyboard.Key.NumpadNum4},
        {"Numpad5", Keyboard.Key.NumpadNum5},
        {"Numpad6", Keyboard.Key.NumpadNum6},
        {"Numpad7", Keyboard.Key.NumpadNum7},
        {"Numpad8", Keyboard.Key.NumpadNum8},
        {"Numpad9", Keyboard.Key.NumpadNum9},
        {"North", Keyboard.Key.Up},
        {"South", Keyboard.Key.Down},
        {"East", Keyboard.Key.Right},
        {"West", Keyboard.Key.Left},
        {"Northwest", Keyboard.Key.Home},
        {"Southwest", Keyboard.Key.End},
        {"Northeast", Keyboard.Key.PageUp},
        {"Southeast", Keyboard.Key.PageDown},
        //{"Center", Keyboard.Key.Clear},
        {"Return", Keyboard.Key.Return},
        {"Escape", Keyboard.Key.Escape},
        {"Tab", Keyboard.Key.Tab},
        {"Space", Keyboard.Key.Space},
        {"Back", Keyboard.Key.BackSpace},
        {"Insert", Keyboard.Key.Insert},
        {"Delete", Keyboard.Key.Delete},
        {"Pause", Keyboard.Key.Pause},
        //{"Snapshot", Keyboard.Key.PrintScreen},
        {"LWin", Keyboard.Key.LSystem},
        {"RWin", Keyboard.Key.RSystem},
        {"Apps", Keyboard.Key.Menu},
        {"Capslock", Keyboard.Key.CapsLock},
        {"Scroll", Keyboard.Key.ScrollLock},
        {"Help", Keyboard.Key.Help},
        {"Multiply", Keyboard.Key.NumpadMultiply},
        {"Add", Keyboard.Key.NumpadAdd},
        {"Subtract", Keyboard.Key.NumpadSubtract},
        {"Divide", Keyboard.Key.NumpadDivide},
        {"Decimal", Keyboard.Key.NumpadDecimal},
        // Undocumented but work in BYOND
        {";", Keyboard.Key.SemiColon},
        {",", Keyboard.Key.Comma},
        {".", Keyboard.Key.Period},
        {"`", Keyboard.Key.Tilde},
        {"/", Keyboard.Key.Slash},
        {"\\", Keyboard.Key.BackSlash},
        {"[", Keyboard.Key.LBracket},
        {"]", Keyboard.Key.RBracket},
        {"'", Keyboard.Key.Apostrophe},
        {"=", Keyboard.Key.Equal},
        {"-", Keyboard.Key.Minus},
        //TODO: Right shift/ctrl/alt
        {"Shift", Keyboard.Key.Shift},
        {"Ctrl", Keyboard.Key.Control},
        {"Alt", Keyboard.Key.Alt},
    };

    private static Dictionary<Key, string>? _keyToKeyName;

    public static Key KeyNameToKey(string key) {
        // BYOND's CENTER is numpad 5 with NumLock off, which we can't tell apart from NUMPAD5.
        // It's kept out of KeysByName so that NumpadNum5 is still named Numpad5.
        if (key == "CENTER")
            return Keyboard.Key.NumpadNum5;

        return KeysByName.GetValueOrDefault(key, Keyboard.Key.Unknown);
    }

    public static string? KeyToKeyName(Key key) {
        if (_keyToKeyName == null) {
            _keyToKeyName = new Dictionary<Key, string>();
            foreach (KeyValuePair<string, Key> entry in KeysByName) {
                _keyToKeyName[entry.Value] = entry.Key;
            }
        }

        return _keyToKeyName.GetValueOrDefault(key);
    }

    /// <summary>
    /// Whether a key is for typing in an INPUT control that has the focus. BYOND gives those to the control, and runs
    /// the macros on all others: Tab, the arrows, the function keys, the numpad, and letters or digits with Ctrl or Alt.
    /// The +UP macros on Space, Return, Backspace and Delete run as well.
    /// </summary>
    public static bool Types(Key key, bool ctrlOrAlt, bool up) {
        return key switch {
            Keyboard.Key.BackSpace or Keyboard.Key.Delete or Keyboard.Key.Return => !up,
            Keyboard.Key.Shift or Keyboard.Key.Control or Keyboard.Key.Alt => true,
            Keyboard.Key.Space => !ctrlOrAlt && !up,
            _ when IsCharacter(key) => !ctrlOrAlt,
            _ => false
        };
    }

    public static bool IsCharacter(Key key) {
        return key is (>= Keyboard.Key.A and <= Keyboard.Key.Z) or (>= Keyboard.Key.Num0 and <= Keyboard.Key.Num9) or
            Keyboard.Key.SemiColon or Keyboard.Key.Comma or Keyboard.Key.Period or Keyboard.Key.Tilde or
            Keyboard.Key.Slash or Keyboard.Key.BackSlash or Keyboard.Key.LBracket or Keyboard.Key.RBracket or
            Keyboard.Key.Apostrophe or Keyboard.Key.Equal or Keyboard.Key.Minus;
    }

    /// <summary>
    /// Whether a key of the numpad types a character. In BYOND it doesn't if a macro runs on the press.
    /// </summary>
    public static bool IsNumpadCharacter(Key key) {
        return key is (>= Keyboard.Key.NumpadNum0 and <= Keyboard.Key.NumpadNum9) or Keyboard.Key.NumpadDecimal or
            Keyboard.Key.NumpadAdd or Keyboard.Key.NumpadSubtract or Keyboard.Key.NumpadMultiply or Keyboard.Key.NumpadDivide;
    }

    public static ParsedKeybind Parse(string keybind) {
        ParsedKeybind parsed = new ParsedKeybind();

        bool foundKey = false;
        // A winset() without quotes around the name turns its + into a space. BYOND reads both.
        string[] parts = keybind.ToUpperInvariant().Split(['+', ' '], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
            throw new Exception($"Invalid keybind: \"{keybind}\"");

        foreach (string part in parts) {
            switch (part) {
                case "UP":
                    parsed.Up = true;
                    break;
                case "REP":
                    parsed.Rep = true;
                    break;
                case "SHIFT":
                    parsed.Shift = true;
                    break;
                case "CTRL":
                    parsed.Ctrl = true;
                    break;
                case "ALT":
                    parsed.Alt = true;
                    break;
                default:
                    if (part == "ANY") {
                        parsed.IsAny = true;
                    } else {
                        parsed.Key = KeyNameToKey(part);
                        parsed.IsCenter = part == "CENTER"; // With NumLock on, its key types a 5
                        if (parsed.Key == Keyboard.Key.Unknown) {
                            throw new Exception($"Invalid keybind part: {part}");
                        }
                    }

                    if (foundKey) {
                        throw new Exception($"Duplicate key in keybind: {part}");
                    }

                    foundKey = true;
                    break;
            }
        }

        // If we haven't found a key and the first part is a modifier, treat it as the keybind instead of a modifier
        if (!foundKey) {
            if (parts[0] == "SHIFT") {
                parsed.Key = KeyNameToKey(parts[0]);
                parsed.Shift = false;
            } else if (parts[0] == "CTRL") {
                parsed.Key = KeyNameToKey(parts[0]);
                parsed.Ctrl = false;
            } else if (parts[0] == "ALT") {
                parsed.Key = KeyNameToKey(parts[0]);
                parsed.Alt = false;
            }
        }

        if (parsed.IsAny && (parsed.Shift || parsed.Ctrl || parsed.Alt || parsed.Rep))
            throw new Exception("ANY can only be combined with the +UP modifier");

        if (parsed is { Rep: true, Up: true })
            throw new Exception("A macro cannot be both +REP and +UP");

        return parsed;
    }
}

public sealed class InterfaceMacro : InterfaceElement {
    public string Command => MacroDescriptor.Command;

    /// <summary>The key it's on, unless that couldn't be read or it's an ANY macro</summary>
    public readonly IKeyBinding? Binding;

    /// <summary>Whether it still runs while the player types in an INPUT control, see <see cref="ParsedKeybind.Types"/></summary>
    public readonly bool WorksWhileTyping;

    /// <inheritdoc cref="ParsedKeybind.KeepsTypingFromInput"/>
    public readonly bool KeepsTypingFromInput;

    /// <summary>Whether it's a +UP macro</summary>
    public bool IsRelease => _isRelease;

    /// <summary>
    /// Whether its key doesn't type a character in an INPUT control where this macro runs. CENTER is on the numpad's 5, but
    /// in BYOND it's what that key sends with NumLock off, and the one that types a 5 leaves it alone.
    /// </summary>
    internal bool RunsInsteadOfTyping => !_isRelease && !_isCenter && Binding is { } binding &&
        (ParsedKeybind.IsNumpadCharacter(binding.BaseKey) || (binding.BaseKey == Key.Space && !WorksWhileTyping));

    private MacroDescriptor MacroDescriptor => (MacroDescriptor)ElementDescriptor;
    private readonly IUserInterfaceManager _uiManager;
    private readonly IInputCmdContext _inputContext;
    private readonly IInputManager _inputManager;
    private readonly KeyPresses _keyPresses;

    private readonly bool _isRepeating;
    private readonly bool _isRelease;
    private readonly bool _isAny;
    private readonly bool _isCenter;
    private bool _isWaitingForRelease; // See KeyPresses.IsStillHeld

    public InterfaceMacro(string contextName, MacroDescriptor descriptor, IInputManager inputManager, IInputCmdContext inputContext, IUserInterfaceManager uiManager) : base(descriptor) {
        _uiManager = uiManager;
        _inputContext = inputContext;
        _inputManager = inputManager;
        _keyPresses = IoCManager.Resolve<KeyPresses>();

        BoundKeyFunction function = new BoundKeyFunction($"{contextName}_{Id}");
        ParsedKeybind parsedKeybind;

        try {
            parsedKeybind = ParsedKeybind.Parse(descriptor.Name.AsRaw());
        } catch (Exception e) {
            Logger.GetSawmill("opendream.macro").Warning($"Invalid keybind for macro {Id}: {e.Message}");
            return;
        }

        _isRepeating = parsedKeybind.Rep;
        _isRelease = parsedKeybind.Up;
        _isAny = parsedKeybind.IsAny;
        _isCenter = parsedKeybind.IsCenter;
        KeepsTypingFromInput = parsedKeybind.KeepsTypingFromInput;

        if (_isAny) {
            inputManager.FirstChanceOnKeyEvent += FirstChanceKeyHandler;
            return;
        }

        KeyBindingRegistration? binding = CreateMacroBinding(function, parsedKeybind);

        if (binding == null)
            return;

        inputContext.AddFunction(function);
        Binding = inputManager.RegisterBinding(in binding);
        WorksWhileTyping = !parsedKeybind.TypesInInput;
        inputManager.FirstChanceOnKeyEvent += FinishRelease;
        inputManager.SetInputCommand(function, InputCmdHandler.FromDelegate(OnMacroPress, OnMacroRelease, outsidePrediction: false));
    }

    /// <summary>
    /// Whether it runs while an INPUT control has the focus. In BYOND macros on Space, Return, Backspace, Delete, Shift,
    /// Ctrl and Alt do while the control is empty, and with the map focused, which a waiting control stands for.
    /// </summary>
    internal bool WorksIn(InputLineEdit input) {
        return WorksWhileTyping || (Binding != null && IsFreeIn(input, Binding.BaseKey));
    }

    /// <summary>Whether a key has nothing to do in an INPUT control as long as that's empty or only waits for typing</summary>
    internal static bool IsFreeIn(InputLineEdit input, Key key) {
        return (input.IsWaiting || input.Text.Length == 0) && !ParsedKeybind.IsCharacter(key);
    }

    public override void Shutdown() {
        _inputManager.FirstChanceOnKeyEvent -= FirstChanceKeyHandler;
        _inputManager.FirstChanceOnKeyEvent -= FinishRelease;
    }

    private void FirstChanceKeyHandler(KeyEventArgs args, KeyEventType type) {
        if (!_isAny) // this is where we handle only the ANY macros
            return;

        if (type != (_isRelease ? KeyEventType.Up : KeyEventType.Down))
            return;

        // don't trigger  macros if we're typing somewhere
        // Ideally this would be way more robust and would instead go through the RT keybind pipeline, most importantly passing through control.KeyBindDown.
        // However, currently it all seems to be internal, protected or protected internal so no luck.
        // A release goes where its press went, as a prompt may open or close in between.
        bool worksWhileTyping = !ParsedKeybind.Types(args.Key, false, false);
        if (!(_isRelease ? _keyPresses.IsRelease(args.Key, worksWhileTyping) : _keyPresses.IsPress(args.Key, worksWhileTyping)))
            return;
        if (_inputManager.Contexts.ActiveContext != _inputContext) // don't trigger macro if we're not in the right context / macro set
            return;
        if (string.IsNullOrEmpty(Command))
            return;

        string? keyName = ParsedKeybind.KeyToKeyName(args.Key);
        if (keyName == null)
            return;

        // These aren't bound to anything, so the text box doesn't see that a macro runs instead of typing.
        if (!_isRelease && _uiManager.KeyboardFocused is InputLineEdit && (args.Key == Key.Space || ParsedKeybind.IsNumpadCharacter(args.Key)))
            _keyPresses.IgnoreText();

        InterfaceManager.RunCommand(FillInKeyName(Command, keyName));
        // args.Handle() omitted on purpose, in BYOND both the "specific" keybind and the ANY keybind are triggered
    }

    /// <summary>
    /// Puts the name of the key in place of each [[*]]. As in BYOND, and as with [[element.param]], that's text in quotes,
    /// unless it's all that is between two quotes already.
    /// </summary>
    internal static string FillInKeyName(string command, string keyName) {
        // These don't read quotes as verbs do
        if (command.StartsWith(".winset") || command.StartsWith(".output"))
            return command.Replace("[[*]]", keyName);

        var quoted = new DMFPropertyString(keyName).AsArg();
        return command.Replace("\"[[*]]\"", quoted).Replace("[[*]]", quoted);
    }

    /// <summary>
    /// RT lets go of a binding with the first of the two keys that have its name
    /// </summary>
    private void FinishRelease(KeyEventArgs args, KeyEventType type) {
        if (_isWaitingForRelease && type == KeyEventType.Up && args.Key == Binding?.BaseKey)
            OnMacroRelease(null);
    }

    private void OnMacroPress(ICommonSession? session) {
        if (_isWaitingForRelease) { // It was never let go of
            _isWaitingForRelease = false;
            return;
        }

        if (string.IsNullOrEmpty(Command))
            return;
        if (_isRelease)
            return;
        InterfaceManager.RunCommand(Command, _isRepeating);
    }

    private void OnMacroRelease(ICommonSession? session) {
        if (string.IsNullOrEmpty(Command))
            return;

        _isWaitingForRelease = (_isRelease || _isRepeating) && _keyPresses.IsStillHeld(Binding!.BaseKey);
        if (_isWaitingForRelease)
            return;

        if (_isRepeating) {
            InterfaceManager.StopRepeatingCommand(Command);
        } else if (_isRelease && !_keyPresses.WasTyped(Binding!.BaseKey, WorksWhileTyping)) { // This runs also if the press was typed
            InterfaceManager.RunCommand(Command);
        }
    }

    private static KeyBindingRegistration? CreateMacroBinding(BoundKeyFunction function, ParsedKeybind keybind) {
        if (keybind.Key == null) {
            Logger.GetSawmill("opendream.macro").Warning($"Invalid keybind: {keybind}");
            return null;
        }

        return new KeyBindingRegistration() {
            BaseKey = keybind.Key.Value,
            Function = function,
            Mod1 = keybind.Shift ? Key.Shift : Key.Unknown,
            Mod2 = keybind.Ctrl ? Key.Control : Key.Unknown,
            Mod3 = keybind.Alt ? Key.Alt : Key.Unknown,
        };
    }
}
