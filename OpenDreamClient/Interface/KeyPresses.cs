using System.Linq;
using OpenDreamClient.Interface.Controls;
using Robust.Client.Input;
using Robust.Client.UserInterface;
using Key = Robust.Client.Input.Keyboard.Key;

namespace OpenDreamClient.Interface;

/// <summary>
/// Remembers what each key did when it was pressed: what it does once it's let go of, and while it's held, goes by that.
/// </summary>
/// <remarks>
/// RT has one key for the left and the right Shift, Ctrl and Alt, and this client makes one of both Enters. They're told
/// apart by their scan codes here, as both can be held at once.
/// </remarks>
internal sealed partial class KeyPresses {
    [Dependency] private IInputManager _inputManager = default!;
    [Dependency] private IUserInterfaceManager _uiManager = default!;

    private enum Focus {
        /// <summary>The map, or anything else that doesn't take keys</summary>
        None,

        /// <summary>An INPUT control that has nothing to do with the key</summary>
        FreeInput,

        Input,
        Other
    }

    /// <summary>The keys with one name that are held, and where the focus was at each press since none was</summary>
    private sealed class KeyState {
        public readonly HashSet<int> Held = new();
        public readonly List<Focus> Presses = new();
        public bool IsLetGo; // By the last event
    }

    private readonly Dictionary<Key, KeyState> _keys = new();

    /// <summary>The keys that ran a macro instead of typing in the INPUT control that had the focus</summary>
    private readonly HashSet<(Key, int)> _ignoredKeys = new();

    private (Key, int) _lastKey; // The one whose text comes next, if it types any
    private string? _ignoredText;
    private Key _lastReleased;

    /// <summary>
    /// Call this before there are any macros. They can move the focus, so this has to hear of a key first.
    /// </summary>
    public void Initialize() {
        _inputManager.FirstChanceOnKeyEvent += OnKeyEvent;
    }

    /// <summary>
    /// Whether a text box or a page got a key's press, instead of the macros
    /// </summary>
    /// <param name="key">The key</param>
    /// <param name="worksWhileTyping">Whether the macro runs while the player types in an INPUT control</param>
    public bool WasTyped(Key key, bool worksWhileTyping) =>
        _keys.TryGetValue(key, out var state) && state.Presses.Count > 0 && state.Presses.All(press => IsTyped(press, worksWhileTyping));

    /// <summary>
    /// Whether ANY macros get this press. They don't if they already got one of the other key with this name, which is held.
    /// </summary>
    public bool IsPress(Key key, bool worksWhileTyping) =>
        _keys[key].Presses.FindIndex(press => !IsTyped(press, worksWhileTyping)) == _keys[key].Presses.Count - 1;

    /// <summary>
    /// Whether ANY+UP macros get this release
    /// </summary>
    public bool IsRelease(Key key, bool worksWhileTyping) => _keys[key].IsLetGo && !WasTyped(key, worksWhileTyping);

    /// <summary>
    /// Whether a Shift, Ctrl or Alt was just let go of while the other one is still held. It counts as held until then.
    /// </summary>
    public bool IsStillHeld(Key key) => key == _lastReleased && _keys.TryGetValue(key, out var state) && state.Held.Count > 0;

    private static bool IsTyped(Focus focus, bool worksWhileTyping) => focus == Focus.Other || (focus == Focus.Input && !worksWhileTyping);

    /// <summary>
    /// Call this when the key that was just pressed did something else than typing, so that it doesn't type as well, also
    /// not while it's held. With Alt held, Windows makes a character of the numpad's digits once Alt is let go.
    /// </summary>
    public void IgnoreText() {
        _ignoredKeys.Add(_lastKey);
    }

    /// <summary>
    /// Whether an INPUT control has to leave out this text
    /// </summary>
    public bool IgnoresText(string text) {
        if (!_ignoredKeys.Contains(_lastKey))
            return false;

        _ignoredText ??= text;
        return text == _ignoredText; // Other text comes from something else than the key
    }

    private void OnKeyEvent(KeyEventArgs args, KeyEventType type) {
        var physicalKey = (args.Key, args.ScanCode);

        if (type != KeyEventType.Up) {
            _lastKey = physicalKey;
            _ignoredText = null;
        }

        if (type == KeyEventType.Repeat)
            return;

        if (!_keys.TryGetValue(args.Key, out var state))
            _keys[args.Key] = state = new KeyState();

        var wasHeld = state.Held.Count > 0;
        state.Held.Remove(args.ScanCode);
        if (type == KeyEventType.Up) {
            // In BYOND Enter is let go of with the first of the two, and Shift and Ctrl with the last
            if (args.Key is not (Key.Shift or Key.Control or Key.Alt))
                state.Held.Clear();

            state.IsLetGo = wasHeld && state.Held.Count == 0;
            _lastReleased = args.Key;
            return;
        }

        _ignoredKeys.Remove(physicalKey);
        if (state.Held.Count == 0)
            state.Presses.Clear();

        state.Held.Add(args.ScanCode);
        state.Presses.Add(_uiManager.KeyboardFocused switch {
            null => Focus.None,
            InputLineEdit input => InterfaceMacro.IsFreeIn(input, args.Key) ? Focus.FreeInput : Focus.Input,
            _ => Focus.Other
        });
    }
}
