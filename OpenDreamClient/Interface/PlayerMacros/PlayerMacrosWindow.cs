using System.Linq;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Input;
using Key = Robust.Client.Input.Keyboard.Key;

namespace OpenDreamClient.Interface.PlayerMacros;

/// <summary>
/// Where the player makes and changes macros of their own, as in the Macros window of BYOND's client
/// </summary>
internal sealed partial class PlayerMacrosWindow : OSWindow {
    private const int KeyWidth = 170;
    private const int TriggerWidth = 100;
    private const int GamesWidth = 120;
    private const int RemoveWidth = 30;
    private const int Spacing = 4;

    [Dependency] private IClyde _clyde = default!;
    [Dependency] private IDreamInterfaceManager _interfaceManager = default!;
    [Dependency] private IInputManager _inputManager = default!;
    [Dependency] private PlayerMacroManager _playerMacros = default!;
    [Dependency] private MainWindowFocus _mainWindowFocus = default!;

    private readonly BoxContainer _rows;
    private readonly ScrollContainer _scroll;

    private Row? _pickingKeyFor;
    private readonly List<Key> _heldModifiers = new(); // While picking a key. One can be a macro's key itself.

    public PlayerMacrosWindow(IClydeWindow owner, Action importMacros) {
        IoCManager.InjectDependencies(this);

        Title = "Macros";
        Owner = owner;
        StartupLocation = WindowStartupLocation.CenterOwner;
        SetSize = new Vector2(820, 420);

        var header = new BoxContainer {
            Orientation = BoxContainer.LayoutOrientation.Horizontal,
            SeparationOverride = Spacing,
            HorizontalAlignment = HAlignment.Left,
            Margin = new Thickness(0, 0, 0, Spacing),
            Children = {
                Heading("Key", "The key or combination that runs the macro.\nIt's red if the macro doesn't work.", KeyWidth),
                Heading("Command", "What the macro runs, written as in the command bar. For example:\nSay \"Hello\nPut \\n between commands to run several.", null),
                Heading("When", "Press: once, when the key goes down.\nHold: over and over while the key is held.\nRelease: once, when the key is let go of.", TriggerWidth),
                Heading("Games", "Whether the macro is there in every game, or only in this one.", GamesWidth),
                new Control { MinWidth = RemoveWidth }
            }
        };

        _rows = new BoxContainer {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            SeparationOverride = Spacing,
            HorizontalExpand = true
        };
        _rows.OnResized += () => header.SetWidth = _rows.Width; // Keeps them over the columns when a scroll bar takes some room

        _scroll = new ScrollContainer {
            HScrollEnabled = false,
            VerticalExpand = true,
            Children = { _rows }
        };

        var add = new Button { Text = "Add macro" };
        add.OnPressed += _ => AddMacro();

        var import = new Button { Text = "Import..." };
        import.TooltipSupplier = _ => Hint(ImportHint(_playerMacros.Hub));
        import.OnPressed += _ => {
            SaveCommands();
            importMacros();
        };

        AddChild(new BoxContainer {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            Margin = new Thickness(8),
            Children = {
                header,
                _scroll,
                new BoxContainer {
                    Orientation = BoxContainer.LayoutOrientation.Horizontal,
                    SeparationOverride = Spacing,
                    Margin = new Thickness(0, 8, 0, 0),
                    Children = { add, import }
                }
            }
        });

        _inputManager.FirstChanceOnKeyEvent += PickKey;
        _clyde.OnWindowFocused += OnWindowFocused;
        _playerMacros.Changed += Refresh;
        Closing += _ => SaveCommands();
        Closed += OnClosed;
        _mainWindowFocus.ReturnAfterClosing(this);

        Refresh();
    }

    /// <summary>
    /// Where the files to import are, for a game with this world.hub
    /// </summary>
    public static string ImportHint(string hub) {
        var hint = "Adds macros from BYOND, which keeps them in your Documents folder:\nBYOND\\cfg\\macros.dmf";
        var dot = hub.IndexOf('.');

        // BYOND names the folders after the author and the game in world.hub
        return (dot == -1)
            ? hint
            : $"{hint}\nBYOND\\Skins\\{hub[..dot].ToLowerInvariant()}\\{hub[(dot + 1)..].ToLowerInvariant()}\\macros.dmf (only this game's)";
    }

    /// <summary>
    /// Shows the macros there are now, and which of them don't work
    /// </summary>
    public void Refresh() {
        if (!_rows.Children.Cast<Row>().Select(row => row.Macro).SequenceEqual(_playerMacros.Macros)) {
            SaveCommands(); // Or one being typed is saved as its row goes, which gets here again halfway
            StopPicking();
            _rows.RemoveAllChildren();
            foreach (var macro in _playerMacros.Macros)
                _rows.AddChild(new Row(this, macro));
        }

        foreach (var row in _rows.Children.Cast<Row>())
            row.Refresh();
    }

    private void AddMacro() {
        SaveCommands();
        _playerMacros.Add(new PlayerMacro());

        var row = (Row)_rows.GetChild(_rows.ChildCount - 1);
        StartPicking(row);
        _scroll.VScrollTarget = float.MaxValue;
    }

    /// <summary>Saves the command that's being typed, which is otherwise saved once its text box loses the focus</summary>
    public void SaveCommands() {
        foreach (var row in _rows.Children.Cast<Row>().ToArray())
            row.SaveCommand();
    }

    private void OnClosed() {
        _inputManager.FirstChanceOnKeyEvent -= PickKey;
        _clyde.OnWindowFocused -= OnWindowFocused;
        _playerMacros.Changed -= Refresh;
    }

    private void OnWindowFocused(WindowFocusedEventArgs args) {
        if (!args.Focused && args.Window == ClydeWindow)
            StopPicking(); // The next key isn't for this window
    }

    private void StartPicking(Row row) {
        StopPicking();
        _pickingKeyFor = row;
        row.KeyButton.GrabKeyboardFocus(); // Keeps the key from ANY macros, also if they get it after this stopped
        row.Refresh();
    }

    private void StopPicking() {
        _heldModifiers.Clear();
        if (_pickingKeyFor is not { } row)
            return;

        _pickingKeyFor = null;
        row.Refresh();
    }

    private void PickKey(KeyEventArgs args, KeyEventType type) {
        if (_pickingKeyFor is not { } row)
            return;

        if (args.Key.IsMouseKey()) {
            if (type == KeyEventType.Down)
                StopPicking();
            return;
        }

        args.Handle();
        if (type == KeyEventType.Repeat)
            return;

        if (args.Key is Key.Shift or Key.Control or Key.Alt) {
            if (type == KeyEventType.Down)
                _heldModifiers.Add(args.Key);
            else if (_heldModifiers.Contains(args.Key)) // No other key came with it
                SetKey(row, string.Join('+', _heldModifiers.Select(ParsedKeybind.KeyToKeyName)));
        } else if (type == KeyEventType.Down) {
            if (args.Key == Key.Escape) {
                StopPicking();
            } else if (ParsedKeybind.KeyToKeyName(args.Key) is { } name) {
                SetKey(row, $"{(args.Control ? "CTRL+" : "")}{(args.Shift ? "SHIFT+" : "")}{(args.Alt ? "ALT+" : "")}{name}");
            }
        }
    }

    private void SetKey(Row row, string key) {
        StopPicking();
        row.Macro.Key = key;
        _playerMacros.SaveChanges();
    }

    /// <summary>
    /// Why the macro does nothing, or null if it works. Only red if it never will as it is, rather than being unfinished.
    /// </summary>
    private (string Reason, bool IsBlocked)? GetProblem(PlayerMacro macro) {
        if (macro.Key.Length == 0)
            return ("The macro has no key yet.", false);
        if (macro.Keybind is not { } keybind)
            return ("OpenDream doesn't know this key.", true);
        if (!_playerMacros.IsAllowed)
            return ("This game doesn't allow macros of your own.", true);

        var sets = _interfaceManager.MacroSets.Values;
        var current = sets.FirstOrDefault(set => set.IsActive) ?? _interfaceManager.DefaultWindow?.Macro;
        if (current?.HasGameMacroOn(keybind) == true)
            return ("The game uses this key itself.", true);

        // Of two on a key, only the first in the order they're used works
        var first = _playerMacros.Active.FirstOrDefault(other => !string.IsNullOrWhiteSpace(other.Command) && other.Keybind?.IsSameKey(keybind) == true);
        if (first != null && first != macro)
            return ("Another of your macros uses this key.", true);

        if (string.IsNullOrWhiteSpace(macro.Command))
            return ("The macro has no command yet.", false);

        return sets.Any(set => set.HasGameMacroOn(keybind))
            ? ("The macro works now.\nThe game also has another set of keys, which uses this key itself.", false)
            : null;
    }

    private string GetKeyText(PlayerMacro macro) {
        if (macro.Key.Length == 0)
            return "Set key";
        if (macro.Keybind is not { } keybind)
            return macro.Key;
        if (keybind.IsAny)
            return "Any key";

        // The labels on the player's own keyboard, where the engine knows them
        var key = keybind.IsCenter ? "Center" : _inputManager.GetKeyName(keybind.Key!.Value);
        if (string.IsNullOrEmpty(key))
            key = ParsedKeybind.KeyToKeyName(keybind.Key!.Value);

        return $"{(keybind.Ctrl ? "Ctrl+" : "")}{(keybind.Shift ? "Shift+" : "")}{(keybind.Alt ? "Alt+" : "")}{key}";
    }

    private static Label Heading(string text, string hint, int? width) {
        var label = new Label {
            Text = text,
            MouseFilter = MouseFilterMode.Pass, // Or it has no tooltip
            HorizontalExpand = width == null,
            TooltipSupplier = _ => Hint(hint)
        };

        if (width != null)
            label.SetWidth = width.Value;
        return label;
    }

    /// <summary>A tooltip in the skin's colors, as the stylesheets have no style for one</summary>
    private static PanelContainer Hint(string text) {
        var background = DreamStylesheet.DefaultBackgroundColor;

        return new PanelContainer {
            PanelOverride = new StyleBoxFlat(background) {
                BorderColor = DreamStylesheet.Shade(background, 0.5f), BorderThickness = new Thickness(1),
                ContentMarginLeftOverride = 6, ContentMarginRightOverride = 6,
                ContentMarginTopOverride = 3, ContentMarginBottomOverride = 3
            },
            Children = { new Label { Text = text, FontColorOverride = DreamStylesheet.DefaultTextColor } }
        };
    }

    private sealed class Row : BoxContainer {
        public readonly PlayerMacro Macro;
        public readonly Button KeyButton;

        private readonly PlayerMacrosWindow _window;
        private readonly LineEdit _command;
        private readonly OptionButton _trigger = new() { SetWidth = TriggerWidth };
        private readonly OptionButton _games = new() { SetWidth = GamesWidth };

        public Row(PlayerMacrosWindow window, PlayerMacro macro) {
            _window = window;
            Macro = macro;
            Orientation = LayoutOrientation.Horizontal;
            SeparationOverride = Spacing;

            KeyButton = new Button { SetWidth = KeyWidth, ClipText = true, CanKeyboardFocus = true };
            KeyButton.TooltipSupplier = _ => GetKeyHint() is { } hint ? Hint(hint) : null;
            KeyButton.OnPressed += _ => {
                if (_window._pickingKeyFor == this)
                    _window.StopPicking();
                else
                    _window.StartPicking(this);
            };

            _command = new LineEdit { HorizontalExpand = true, Text = ShowCommand(macro.Command) };
            _command.OnTextEntered += _ => SaveCommand();
            _command.OnFocusExit += _ => SaveCommand();

            _trigger.AddItem("Press", (int)MacroTrigger.Press);
            _trigger.AddItem("Hold", (int)MacroTrigger.Hold);
            _trigger.AddItem("Release", (int)MacroTrigger.Release);
            _trigger.OnItemSelected += args => {
                Macro.Trigger = (MacroTrigger)args.Id;
                _window._playerMacros.SaveChanges();
            };

            _games.AddItem("This game", 0);
            _games.AddItem("All games", 1);
            _games.OnItemSelected += args => {
                Macro.ForAllGames = args.Id == 1;
                _window._playerMacros.SaveChanges();
            };

            var remove = new Button { Text = "×", SetWidth = RemoveWidth, TextAlign = Label.AlignMode.Center };
            remove.TooltipSupplier = _ => Hint("Remove the macro");
            remove.OnPressed += _ => {
                _window.SaveCommands();
                _window._playerMacros.Remove(Macro);
            };

            AddChild(KeyButton);
            AddChild(_command);
            AddChild(_trigger);
            AddChild(_games);
            AddChild(remove);
        }

        public void Refresh() {
            var isPicking = _window._pickingKeyFor == this;

            KeyButton.Text = isPicking ? "..." : _window.GetKeyText(Macro);
            KeyButton.Label.FontColorOverride = !isPicking && _window.GetProblem(Macro) is { IsBlocked: true } ? BlockedColor : null;
            _trigger.SelectId((int)Macro.Trigger);
            _games.SelectId(Macro.ForAllGames ? 1 : 0);
        }

        public void SaveCommand() {
            if (_command.Text == ShowCommand(Macro.Command)) // An imported one can have a \n that isn't between commands
                return;

            Macro.Command = _command.Text.Replace("\\n", "\n");
            _window._playerMacros.SaveChanges();
        }

        private string? GetKeyHint() {
            return _window._pickingKeyFor == this
                ? "Press the key or combination to use. Escape cancels."
                : _window.GetProblem(Macro)?.Reason;
        }

        private static string ShowCommand(string command) {
            return command.Replace("\n", "\\n");
        }

        /// <summary>Red that can be read on the skin's background</summary>
        private static Color BlockedColor =>
            DreamStylesheet.ContrastingTextColor(DreamStylesheet.DefaultBackgroundColor) == Color.White
                ? Color.FromHex("#FF6B6B")
                : Color.FromHex("#A00000");
    }
}
