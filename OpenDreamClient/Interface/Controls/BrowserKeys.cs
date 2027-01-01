using System.Linq;
using Robust.Client.Input;
using Robust.Client.UserInterface;
using Robust.Client.WebView;
using Key = Robust.Client.Input.Keyboard.Key;

namespace OpenDreamClient.Interface.Controls;

/// <summary>
/// Fills in what RT leaves out of a page's key events.
/// </summary>
/// <remarks>
/// RT gives CEF SDL's scan code where it looks for the system's, so an event's code was always empty and its location 0.
/// RT's keys are physical ones, as codes are, so for most of them the page can tell the code from the keyCode.
/// <br/>
/// For the others the client says which key comes next. A script can't, as the browser may run it after the key event. But
/// key events stay in order, so the client sends releases of keys that aren't down: one of <see cref="Escape"/>, which
/// pages get without a keyCode, and one of a key that stands for the name. The page's script keeps those to itself.
/// </remarks>
internal static class BrowserKeys {
    /// <summary>A key that nothing in the client listens to, and that RT has no keyCode for</summary>
    internal const Key Escape = Key.MouseButton9;

    /// <summary>
    /// Keys that the page can't tell from their keyCode. RT gives the first four the one of another key, and the rest none.
    /// </summary>
    /// <param name="Code">The key's code, and what the event's key is if RT has no keyCode for it</param>
    /// <param name="KeyCode">The keyCode in Chromium</param>
    /// <param name="Sign">The key that stands for this one, and its keyCode</param>
    /// <param name="HasKeyCode">Whether RT gives it that keyCode</param>
    /// <param name="KeyName">What the event's key is, if it's not what RT makes it either</param>
    internal readonly record struct Named(string Code, int KeyCode, (Key Key, int KeyCode) Sign, bool HasKeyCode = false, string KeyName = "");

    // The keys that stand for these are ones that hardly anyone holds down, or has
    private static readonly Named ShiftRight = new("ShiftRight", 16, (Key.F13, 124), true);
    private static readonly Named ControlRight = new("ControlRight", 17, (Key.F14, 125), true);
    private static readonly Named AltRight = new("AltRight", 18, (Key.F15, 126), true);
    private static readonly Named AltGraph = new("AltRight", 18, (Key.NumpadDivide, 111), true, "AltGraph");
    private static readonly Named NumpadEnter = new("NumpadEnter", 13, (Key.Pause, 19), true);

    internal static readonly Dictionary<Key, Named> WithoutKeyCode = new() {
        [Key.CapsLock] = new("CapsLock", 20, (Key.F10, 121)),
        [Key.ScrollLock] = new("ScrollLock", 145, (Key.F11, 122)),
        [Key.Menu] = new("ContextMenu", 93, (Key.F12, 123)),
        [Key.Help] = new("Help", 47, (Key.Insert, 45)),
        [Key.F16] = new("F16", 127, (Key.F1, 112)),
        [Key.F17] = new("F17", 128, (Key.F2, 113)),
        [Key.F18] = new("F18", 129, (Key.F3, 114)),
        [Key.F19] = new("F19", 130, (Key.F4, 115)),
        [Key.F20] = new("F20", 131, (Key.F5, 116)),
        [Key.F21] = new("F21", 132, (Key.F6, 117)),
        [Key.F22] = new("F22", 133, (Key.F7, 118)),
        [Key.F23] = new("F23", 134, (Key.F8, 119)),
        [Key.F24] = new("F24", 135, (Key.F9, 120))
    };

    internal static IEnumerable<Named> AllNamed => WithoutKeyCode.Values.Concat([ShiftRight, ControlRight, AltRight, AltGraph, NumpadEnter]);

    /// <summary>What a US keyboard has on the keys whose labels differ between layouts</summary>
    private static readonly (Key Key, string Label)[] UsLabels = [
        .. Enumerable.Range(0, 26).Select(i => ((Key)((int)Key.A + i), ((char)('A' + i)).ToString())),
        (Key.Minus, "-"), (Key.Equal, "="), (Key.LBracket, "["), (Key.RBracket, "]"), (Key.BackSlash, "\\"), (Key.SemiColon, ";"),
        (Key.Apostrophe, "'"), (Key.Tilde, "`"), (Key.Comma, ","), (Key.Period, "."), (Key.Slash, "/")
    ];

    /// <summary>
    /// Call this once the input manager is there
    /// </summary>
    public static void Initialize(IInputManager inputManager, IUserInterfaceManager uiManager) {
        inputManager.FirstChanceOnKeyEvent += (args, _) => {
            if (uiManager.KeyboardFocused is WebViewControl && NameOf(inputManager, args) is { } name)
                Tell(inputManager, args, name);
        };
    }

    // The scan codes are SDL's
    private static Named? NameOf(IInputManager inputManager, KeyEventArgs args) => (args.Key, args.ScanCode) switch {
        (Key.Shift, 229) => ShiftRight,
        (Key.Control, 228) => ControlRight,
        (Key.Alt, 230) => (args.AltGr && EngineKnowsAltGr) || HasAltGr(inputManager) ? AltGraph : AltRight,
        (Key.Return, 88) => NumpadEnter,
        _ => WithoutKeyCode.TryGetValue(args.Key, out var name) ? name : null
    };

    /// <summary>
    /// On Windows, RT looks for the left Ctrl that Windows adds to AltGr. SDL keeps that one to itself, so RT only ever finds
    /// one that's really held, along with a right Alt that may be an ordinary one.
    /// </summary>
    internal static bool EngineKnowsAltGr = Environment.NewLine != "\r\n"; // The sandbox allows no better way to tell

    /// <summary>
    /// Whether the right Alt is an AltGr, which types more characters and isn't an Alt to programs. Nearly every layout has
    /// one, except the US one and those that share its labels, as Asian ones do. So this is wrong about Dvorak and
    /// US-International.
    /// </summary>
    private static bool HasAltGr(IInputManager inputManager) =>
        UsLabels.Any(key => inputManager.GetKeyName(key.Key) is { Length: 1 } label && label != key.Label);

    private static void Tell(IInputManager inputManager, KeyEventArgs args, Named name) {
        // It would let go of a key that's held. The page then takes this one for the key it resembles, or doesn't get it.
        if (inputManager.IsKeyDown(Escape) || inputManager.IsKeyDown(name.Sign.Key))
            return;

        Release(Escape);
        Release(name.Sign.Key);

        void Release(Key key) {
            // A release goes to whoever got the press. So that the macros don't take this one for theirs, there's a press
            // too, which goes nowhere else.
            var press = Make(key);
            press.Handle();
            inputManager.KeyDown(press);
            inputManager.KeyUp(Make(key));
        }

        KeyEventArgs Make(Key key) => new(key, false, args.Alt, args.Control, args.Shift, args.System, 0, altGr: args.AltGr);
    }

    /// <summary>
    /// Goes in every page, before other scripts that listen to keys
    /// </summary>
    public static readonly string PageScript = "<script>(function () {" +
        "var codes = { 8: 'Backspace', 9: 'Tab', 13: 'Enter', 16: 'ShiftLeft', 17: 'ControlLeft', 18: 'AltLeft', 19: 'Pause', 27: 'Escape'," +
            "32: 'Space', 33: 'PageUp', 34: 'PageDown', 35: 'End', 36: 'Home', 37: 'ArrowLeft', 38: 'ArrowUp', 39: 'ArrowRight', 40: 'ArrowDown'," +
            "45: 'Insert', 46: 'Delete', 91: 'MetaLeft', 92: 'MetaRight', 106: 'NumpadMultiply', 107: 'NumpadAdd', 109: 'NumpadSubtract'," +
            "110: 'NumpadDecimal', 111: 'NumpadDivide', 186: 'Semicolon', 187: 'Equal', 188: 'Comma', 189: 'Minus', 190: 'Period', 191: 'Slash'," +
            "192: 'Backquote', 219: 'BracketLeft', 220: 'Backslash', 221: 'BracketRight', 222: 'Quote' };" +
        "for (var i = 0; i < 26; i++) codes[65 + i] = 'Key' + String.fromCharCode(65 + i);" +
        "for (i = 0; i < 10; i++) { codes[48 + i] = 'Digit' + i; codes[96 + i] = 'Numpad' + i; }" +
        "for (i = 1; i <= 15; i++) codes[111 + i] = 'F' + i;" +
        // By the keyCode of the key that stands for it: the code, the keyCode, whether RT gives it that one, and the key
        "var signs = {" + string.Join(",", AllNamed.Select(name =>
            $"{name.Sign.KeyCode}:['{name.Code}',{name.KeyCode},{(name.HasKeyCode ? "true" : "false")},'{(name.KeyName != "" || name.HasKeyCode ? name.KeyName : name.Code)}']")) + "};" +
        "var named = new WeakMap(), next = null, nextAt = 0, escaped = null;" +
        // When the keys that are down were last pressed, by their codes, and the presses that are repeats
        "var held = {}, repeats = new WeakSet();" +
        // The events while AltGr is down, whether it and the left Alt are
        "var withAltGr = new WeakSet(), altGr = false, alt = false;" +
        "function get(name, proto, find) {" +
            "var own = Object.getOwnPropertyDescriptor(proto, name);" +
            "Object.defineProperty(proto, name, { configurable: true, enumerable: own.enumerable, get: function () {" +
                "var value = own.get.call(this);" +
                "return this instanceof KeyboardEvent && this.isTrusted && this.type !== 'keypress' ? find(value, named.get(this), this) : value;" + // A keypress has a character there
            "} });" +
            "return own.get;" +
        "}" +
        "var keyCode = get('keyCode', KeyboardEvent.prototype, function (value, name) { return value || (name ? name[1] : 0); });" +
        "get('which', UIEvent.prototype, function (value, name) { return value || (name ? name[1] : 0); });" +
        "get('key', KeyboardEvent.prototype, function (value, name) { return name && name[3] || value; });" +
        "var altKey = get('altKey', KeyboardEvent.prototype, function (value, name, e) { return value && !withAltGr.has(e); });" +
        "var getState = KeyboardEvent.prototype.getModifierState;" +
        "KeyboardEvent.prototype.getModifierState = function (key) {" +
            "return key === 'AltGraph' && withAltGr.has(this) || (key === 'Alt' && withAltGr.has(this) ? this.altKey : getState.call(this, key));" +
        "};" +
        "function mark(e) {" +
            "if (!e.isTrusted) return;" +
            // A keydown or keyup can tell us Alt was released elsewhere. RT sends typed characters without modifiers.
            "if (e.type !== 'keypress' && !altKey.call(e)) altGr = alt = false;" +
            "if (altGr && !alt) withAltGr.add(e);" +
        "}" +
        "function codeOf(name, e) { return name ? name[0] : codes[keyCode.call(e)] || ''; }" +
        "get('repeat', KeyboardEvent.prototype, function (value, name, e) { return value || repeats.has(e); });" +
        "get('code', KeyboardEvent.prototype, function (value, name, e) { return value || codeOf(name, e); });" +
        "get('location', KeyboardEvent.prototype, function (value, name, e) {" +
            "var code = codeOf(name, e);" +
            "return value || (/^Numpad/.test(code) ? 3 : /^(Shift|Control|Alt|Meta)Left$/.test(code) ? 1 : /^(Shift|Control|Alt|Meta)Right$/.test(code) ? 2 : 0);" +
        "});" +
        "function listen(e) {" +
            "if (!e.isTrusted) return;" +
            "var code = keyCode.call(e), name = e.timeStamp - nextAt < 50 ? next : null, sign = signs[code];" +
            // A mouse button or Numpad Enter can also send a nameless release just before a real one.
            // Tell never uses a key that's down, so a release matching a press belongs to the page.
            "var isSign = sign && !held[codes[code]] && e.type === 'keyup' && escaped !== null && e.timeStamp - escaped < 50;" +
            "next = escaped = null;" +
            "if (name && code !== (name[2] ? name[1] : 0)) name = null;" +
            "if (name) named.set(e, name);" +
            "if (code === 18 && name && name[3]) altGr = e.type === 'keydown';" +
            "else if (code === 18 && !name) alt = e.type === 'keydown';" +
            "mark(e);" +
            "if (name || (code && !isSign)) {" +
                "var id = codeOf(name, e) || code;" +
                // RT sends a held key's repeats as more presses. They're at most a second apart, so after a longer time the
                // page missed the release: it doesn't always hear that the keys went elsewhere.
                "if (e.type === 'keydown' && e.timeStamp - held[id] < 1500) repeats.add(e);" +
                "held[id] = e.type === 'keydown' ? e.timeStamp : undefined;" +
                "return;" +
            "}" +
            // Without a name, it's from a mouse button, a key that browsers don't know, or the numpad's Enter that a page also
            // gets as the main one
            "if (isSign) { next = sign; nextAt = e.timeStamp; }" +
            "else if (e.type === 'keyup') escaped = e.timeStamp;" +
            "e.preventDefault(); e.stopImmediatePropagation();" +
        "}" +
        "window.addEventListener('opendream-unfocus', function () {" +
            "held = {};" + // Their releases go elsewhere
            "next = escaped = null;" +
            "altGr = alt = false;" +
        "});" +
        "window.addEventListener('keydown', listen, true); window.addEventListener('keyup', listen, true);" +
        "window.addEventListener('keypress', mark, true);" +
        "})();</script>";
}
