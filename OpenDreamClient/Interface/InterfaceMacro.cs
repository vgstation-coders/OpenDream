using System.Linq;
using OpenDreamClient.Interface.Controls;
using OpenDreamClient.Interface.PlayerMacros;
using OpenDreamShared.Interface.Descriptors;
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

    // The player's own, which aren't part of the skin: winget() doesn't see them
    private readonly List<InterfaceMacro> _playerMacros = new();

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

        var macro = new InterfaceMacro(_inputContextName, macroDescriptor, _inputManager, _inputContext, _uiManager);

        Macros.Add(macroDescriptor.Id.AsRaw(), macro);
        foreach (var playerMacro in _playerMacros.Where(playerMacro => playerMacro.IsOnSameKey(macro.Keybind)).ToArray()) {
            _playerMacros.Remove(playerMacro);
            playerMacro.Unbind();
        }
    }

    public override void Shutdown() {
        foreach (var macro in Macros.Values.Concat(_playerMacros))
            macro.Shutdown();
    }

    /// <summary>
    /// Replaces the player's own macros. As in BYOND, one on a key that the game has a macro on doesn't work, and of two
    /// on the same key only the first does. What runs on a key's release goes by itself.
    /// </summary>
    public void SetPlayerMacros(IEnumerable<PlayerMacro> macros) {
        foreach (var macro in _playerMacros)
            macro.Unbind();

        _playerMacros.Clear();
        foreach (var macro in macros) {
            if (macro.Keybind is not { } keybind || string.IsNullOrWhiteSpace(macro.Command))
                continue;
            if (HasGameMacroOn(keybind) || _playerMacros.Any(other => other.IsOnSameKey(keybind)))
                continue;

            var descriptor = new MacroDescriptor($"player {_playerMacros.Count}", macro.Name, macro.Command);
            _playerMacros.Add(new InterfaceMacro(_inputContextName, descriptor, _inputManager, _inputContext, _uiManager));
        }
    }

    /// <summary>Whether the game has a macro on this key combination, so that the player's own on it doesn't work</summary>
    public bool HasGameMacroOn(ParsedKeybind keybind) {
        return Macros.Values.Any(macro => macro.IsOnSameKey(keybind));
    }

    /// <summary>Whether the player has a macro of their own on this key, without Ctrl, Shift or Alt</summary>
    public bool HasPlayerMacroOn(Key key) {
        return _playerMacros.Any(macro => macro.Keybind is { Shift: false, Ctrl: false, Alt: false } keybind && keybind.Key == key);
    }

    /// <summary>The macro that this function runs, if it's one of this set's</summary>
    internal InterfaceMacro? FindMacro(BoundKeyFunction function) {
        return Macros.Values.Concat(_playerMacros).FirstOrDefault(macro => macro.Binding?.Function == function);
    }

    /// <summary>
    /// Whether one of the macros that work while an INPUT control has the focus is on this key combination.
    /// +UP macros don't count, as they leave the press to the text box.
    /// </summary>
    internal bool HasMacroIn(InputLineEdit input, IKeyBinding binding) {
        return Macros.Values.Concat(_playerMacros).Any(macro => macro.WorksIn(input) && !macro.IsRelease && macro.Binding is { } macroBinding &&
                                          macroBinding.BaseKey == binding.BaseKey && macroBinding.Mod1 == binding.Mod1 &&
                                          macroBinding.Mod2 == binding.Mod2 && macroBinding.Mod3 == binding.Mod3);
    }

    /// <summary>Whether what the player types goes to the command bar without clicking it, see <see cref="ParsedKeybind.KeepsTypingFromInput"/></summary>
    public bool LeavesTypingToInput => !Macros.Values.Concat(_playerMacros).Any(macro => macro.KeepsTypingFromInput);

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

    /// <summary>Whether both are for the same press or release. A macro that repeats while the key is held is for its press.</summary>
    public bool IsSameKey(ParsedKeybind other) {
        return Key == other.Key && IsAny == other.IsAny && IsCenter == other.IsCenter && Up == other.Up &&
               Shift == other.Shift && Ctrl == other.Ctrl && Alt == other.Alt;
    }

    private static readonly Dictionary<string, Key> KeyNameToKey = new(StringComparer.InvariantCultureIgnoreCase) {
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
        //{"Apps", Keyboard.Key.Apps},
        {"Multiply", Keyboard.Key.NumpadMultiply},
        {"Add", Keyboard.Key.NumpadAdd},
        {"Subtract", Keyboard.Key.NumpadSubtract},
        {"Divide", Keyboard.Key.NumpadDivide},
        {"Decimal", Keyboard.Key.NumpadDecimal},
        {";", Keyboard.Key.SemiColon}, // undocumented but works in BYOND
        {"'", Keyboard.Key.Apostrophe},
        {",", Keyboard.Key.Comma},
        {".", Keyboard.Key.Period},
        {"`", Keyboard.Key.Tilde},
        {"[", Keyboard.Key.LBracket},
        {"]", Keyboard.Key.RBracket},
        {"\\", Keyboard.Key.BackSlash},
        {"/", Keyboard.Key.Slash},
        {"-", Keyboard.Key.Minus},
        {"=", Keyboard.Key.Equal},
        {"Shift", Keyboard.Key.Shift},
        {"Ctrl", Keyboard.Key.Control},
        {"Alt", Keyboard.Key.Alt},
        {"Scroll", Keyboard.Key.ScrollLock},
        {"Capslock", Keyboard.Key.CapsLock},
    };

    private static Dictionary<Key, string>? _keyToKeyName;

    public static Key GetKey(string keyName) {
        // BYOND's CENTER is numpad 5 with NumLock off, which we can't tell apart from NUMPAD5.
        // It's kept out of KeyNameToKey so that NumpadNum5 is still named Numpad5.
        if (keyName.Equals("CENTER", StringComparison.OrdinalIgnoreCase))
            return Keyboard.Key.NumpadNum5;

        return KeyNameToKey.GetValueOrDefault(keyName, Keyboard.Key.Unknown);
    }

    public static string? KeyToKeyName(Key key) {
        if (_keyToKeyName == null) {
            _keyToKeyName = new Dictionary<Key, string>();
            foreach (KeyValuePair<string, Key> entry in KeyNameToKey) {
                _keyToKeyName[entry.Value] = entry.Key;
            }

            _keyToKeyName[Keyboard.Key.NumpadEnter] = "Return"; // Byond maps both to just "Return"...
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
            Keyboard.Key.BackSpace or Keyboard.Key.Delete or Keyboard.Key.Return or Keyboard.Key.NumpadEnter => !up,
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
    /// Like <see cref="Parse"/>, but gives false for what can't be a macro's name
    /// </summary>
    public static bool TryParse(string keybind, out ParsedKeybind parsed) {
        parsed = default;

        try {
            parsed = Parse(keybind);
        } catch (Exception) {
            return false;
        }

        if (parsed is { Rep: true, Up: true })
            return false;

        return parsed.IsAny ? parsed is { Shift: false, Ctrl: false, Alt: false, Rep: false } : parsed.Key != null;
    }

    public static ParsedKeybind Parse(string keybind) {
        ParsedKeybind parsed = new ParsedKeybind();

        bool foundKey = false;
        string[] parts = keybind.ToUpperInvariant().Split('+');
        foreach (string part in parts) {
            switch (part.ToUpperInvariant()) {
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
                        parsed.Key = GetKey(part);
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
            string key = parts[0];

            switch (key.ToUpperInvariant()) {
                case "SHIFT":
                    parsed.Key = GetKey(key);
                    parsed.Shift = false;
                    break;
                case "CTRL":
                    parsed.Key = GetKey(key);
                    parsed.Ctrl = false;
                    break;
                case "ALT":
                    parsed.Key = GetKey(key);
                    parsed.Alt = false;
                    break;
            }
        }

        return parsed;
    }
}

public sealed class InterfaceMacro : InterfaceElement {
    public string Command => MacroDescriptor.Command.Value;

    /// <summary>The key it's on, unless that couldn't be read or it's an ANY macro</summary>
    public readonly IKeyBinding? Binding;

    /// <summary>What it's on, unless that couldn't be read</summary>
    public readonly ParsedKeybind? Keybind;

    /// <summary>Whether it still runs while the player types in an INPUT control, see <see cref="ParsedKeybind.Types"/></summary>
    public readonly bool WorksWhileTyping;

    /// <inheritdoc cref="ParsedKeybind.KeepsTypingFromInput"/>
    public readonly bool KeepsTypingFromInput;

    /// <summary>Whether it's a +UP macro</summary>
    public bool IsRelease => _isRelease;

    private MacroDescriptor MacroDescriptor => (MacroDescriptor)ElementDescriptor;
    private readonly IUserInterfaceManager _uiManager;
    private readonly IInputCmdContext _inputContext;
    private readonly IInputManager _inputManager;

    private readonly bool _isRepeating;
    private readonly bool _repeatsWithKey; // A +REP macro that runs again each time the held key repeats
    private readonly bool _isRelease;
    private readonly bool _isAny;

    private bool _isHeld; // Whether a +REP macro is running
    private bool _wasTyped; // Whether a text box got the last press of a +UP macro's key

    public InterfaceMacro(string contextName, MacroDescriptor descriptor, IInputManager inputManager, IInputCmdContext inputContext, IUserInterfaceManager uiManager) : base(descriptor) {
        _uiManager = uiManager;
        _inputContext = inputContext;
        _inputManager = inputManager;

        BoundKeyFunction function = new BoundKeyFunction($"{contextName}_{Id}");
        ParsedKeybind parsedKeybind;

        try {
            parsedKeybind = ParsedKeybind.Parse(descriptor.Name.AsRaw());
        } catch (Exception e) {
            Logger.GetSawmill("opendream.macro").Warning($"Invalid keybind for macro {Id}: {e.Message}");
            return;
        }

        Keybind = parsedKeybind;
        _isRepeating = parsedKeybind.Rep;
        _repeatsWithKey = _isRepeating && !IsSingleVerb(Command);
        _isRelease = parsedKeybind.Up;
        _isAny = parsedKeybind.IsAny;
        KeepsTypingFromInput = parsedKeybind.KeepsTypingFromInput;

        if (_isAny && (parsedKeybind.Shift || parsedKeybind.Ctrl || parsedKeybind.Alt || parsedKeybind.Rep))
            throw new Exception("ANY can only be combined with the +UP modifier");

        if (_isRepeating && _isRelease)
            throw new Exception("A macro cannot be both +REP and +UP");

        if (_isAny) {
            inputManager.FirstChanceOnKeyEvent += FirstChanceKeyHandler;
            return;
        }

        KeyBindingRegistration? binding = CreateMacroBinding(function, parsedKeybind, _repeatsWithKey);

        if (binding == null)
            return;

        inputContext.AddFunction(function);
        Binding = inputManager.RegisterBinding(in binding);
        WorksWhileTyping = !parsedKeybind.TypesInInput;
        if (_isRelease)
            inputManager.FirstChanceOnKeyEvent += RememberWhoGotPress;
        inputManager.SetInputCommand(function, InputCmdHandler.FromDelegate(OnMacroPress, OnMacroRelease, outsidePrediction: false));
    }

    /// <summary>
    /// Whether it runs while an INPUT control has the focus. In BYOND macros on Space, Return, Backspace, Delete, Shift,
    /// Ctrl and Alt do while the control is empty, and with the map focused, which a waiting control stands for.
    /// </summary>
    internal bool WorksIn(InputLineEdit input) {
        return WorksWhileTyping ||
               (Binding != null && (input.IsWaiting || input.Text.Length == 0) && !ParsedKeybind.IsCharacter(Binding.BaseKey));
    }

    public override void Shutdown() {
        _inputManager.FirstChanceOnKeyEvent -= FirstChanceKeyHandler;
        _inputManager.FirstChanceOnKeyEvent -= RememberWhoGotPress;
    }

    /// <summary>
    /// Takes it off its key, for a macro that goes while its macro set stays
    /// </summary>
    internal void Unbind() {
        if (_isHeld)
            OnMacroRelease(null);

        Shutdown();
        if (Binding == null)
            return;

        _inputManager.SetInputCommand(Binding.Function, null);
        _inputManager.RemoveBinding(Binding);
        _inputContext.RemoveFunction(Binding.Function);
    }

    internal bool IsOnSameKey(ParsedKeybind? keybind) {
        return Keybind is { } own && keybind is { } other && own.IsSameKey(other);
    }

    /// <summary>
    /// Runs the macro's command, or each of them if it has more than one line
    /// </summary>
    private void RunCommands(string commands) {
        foreach (var command in SplitCommands(commands))
            InterfaceManager.RunCommand(command, _isRepeating && !_repeatsWithKey);
    }

    /// <summary>
    /// Whether the server can repeat it by itself, every tick. It can't with arguments, or with more than one command.
    /// </summary>
    private static bool IsSingleVerb(string? commands) {
        return string.IsNullOrWhiteSpace(commands) || commands.Trim().IndexOfAny([' ', '\t', '\n']) == -1;
    }

    private static IEnumerable<string> SplitCommands(string commands) {
        return commands.Contains('\n')
            ? commands.Split('\n').Select(command => command.TrimEnd('\r')).Where(command => !string.IsNullOrWhiteSpace(command))
            : [commands];
    }

    private void FirstChanceKeyHandler(KeyEventArgs args, KeyEventType type) {
        if (_inputManager.Contexts.ActiveContext != _inputContext) // don't trigger macro if we're not in the right context / macro set
            return;
        if (!_isAny) // this is where we handle only the ANY macros
            return;
        if ((type != KeyEventType.Up && _isRelease) || (type != KeyEventType.Down && !_isRelease))
            return;
        if (string.IsNullOrEmpty(Command))
            return;
        if (GoesToTextBox(!ParsedKeybind.Types(args.Key, false, false))) {
            // don't trigger  macros if we're typing somewhere
            // Ideally this would be way more robust and would instead go through the RT keybind pipeline, most importantly passing through control.KeyBindDown.
            // However, currently it all seems to be internal, protected or protected internal so no luck.
            return;
        }

        string? keyName = ParsedKeybind.KeyToKeyName(args.Key);
        if (keyName == null)
            return;
        string command = Command.Replace("[[*]]", keyName);
        RunCommands(command);
        // args.Handle() omitted on purpose, in BYOND both the "specific" keybind and the ANY keybind are triggered
    }

    /// <summary>
    /// A release always reaches the macro, also when the press was typed in a text box. Whether it was has to be known
    /// before the key's other macros run, as those can move the focus.
    /// </summary>
    private void RememberWhoGotPress(KeyEventArgs args, KeyEventType type) {
        if (type == KeyEventType.Down && args.Key == Binding?.BaseKey)
            _wasTyped = GoesToTextBox(_uiManager.KeyboardFocused is InputLineEdit input && WorksIn(input));
    }

    private bool GoesToTextBox(bool worksWhileTyping) {
        return _uiManager.KeyboardFocused is { } focused && !(focused is InputLineEdit && worksWhileTyping);
    }

    private void OnMacroPress(ICommonSession? session) {
        if (string.IsNullOrEmpty(Command))
            return;
        if (_isRelease)
            return;

        if (_isHeld && _repeatsWithKey) {
            // Those with a dot are mostly the client's own, such as .screenshot, which once is enough for
            foreach (var command in SplitCommands(Command).Where(command => !command.StartsWith('.')))
                InterfaceManager.RunCommand(command);
            return;
        }

        _isHeld = _isRepeating;
        RunCommands(Command);
    }

    private void OnMacroRelease(ICommonSession? session) {
        if (string.IsNullOrEmpty(Command))
            return;

        if (_isRepeating) {
            _isHeld = false;
            if (_repeatsWithKey)
                return;

            foreach (var command in SplitCommands(Command))
                InterfaceManager.StopRepeatingCommand(command);
        } else if (_isRelease && !_wasTyped) {
            RunCommands(Command);
        }
    }

    private static KeyBindingRegistration? CreateMacroBinding(BoundKeyFunction function, ParsedKeybind keybind, bool canRepeat) {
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
            CanRepeat = canRepeat,
        };
    }
}
