using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Web;
using OpenDreamShared.Dream;
using OpenDreamShared.Interface.Descriptors;
using OpenDreamShared.Interface.DMF;
using OpenDreamClient.Resources;
using OpenDreamShared.Network.Messages;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.WebView;
using Robust.Shared.Asynchronous;
using Robust.Shared.Console;
using Robust.Shared.ContentPack;
using Robust.Shared.Network;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace OpenDreamClient.Interface.Controls;

internal sealed partial class ControlBrowser : InterfaceControl {
    private static readonly Dictionary<string, string> FileExtensionMimeTypes = new() {
        { "css", "text/css" },
        { "html", "text/html" },
        { "htm", "text/html" },
        { "png", "image/png" },
        { "svg", "image/svg+xml" },
        { "jpeg", "image/jpeg" },
        { "jpg", "image/jpeg" },
        { "js", "application/javascript" },
        { "json", "application/json" },
        { "ttf", "font/ttf" },
        { "txt", "text/plain" }
    };

    [Dependency] private IResourceManager _resourceManager = default!;
    [Dependency] private IInputManager _inputManager = default!;
    [Dependency] private IUserInterfaceManager _userInterfaceManager = default!;
    [Dependency] private IClientNetManager _netManager = default!;
    [Dependency] private IDreamResourceManager _dreamResource = default!;
    [Dependency] private IClyde _clyde = default!;
    [Dependency] private ITaskManager _taskManager = default!;
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private MainWindowFocus _mainWindowFocus = default!;

    private readonly ISawmill _sawmill = Logger.GetSawmill("opendream.browser");

    private PanelContainer _panel = default!;
    private WebViewControl _webView = default!;

    /// <summary>
    /// The <see cref="IGameTiming.RealTime"/> when the game or the page itself put this on screen.
    /// Null while it's hidden, and for a browser that the skin has on screen from the start.
    /// </summary>
    public TimeSpan? ShownAt { get; private set; }

    public ControlBrowser(ControlDescriptor controlDescriptor, ControlWindow window)
        : base(controlDescriptor, window) {
        IoCManager.InjectDependencies(this);
        _mainWindowFocus.WindowFocused += OnWindowFocused;
    }

    protected override Control CreateUIElement() {
        _panel = new BrowserPanel(this) {
            Children = {
                (_webView = new WebViewControl {AlwaysActive = true})
            }
        };

        _webView.AddResourceRequestHandler(RequestHandler);
        _webView.AddBeforeBrowseHandler(BeforeBrowseHandler);
        _panel.OnVisibilityChanged += _ => ShownAt = _panel.VisibleInTree ? ShownAt ?? _gameTiming.RealTime : null;

        return _panel;
    }

    protected override void UpdateElementDescriptor() {
        base.UpdateElementDescriptor();

        _panel.PanelOverride = new StyleBoxFlat(Color.White); // Always white background

        // Disabled, it leaves the mouse to what's under it. vgstation13's tooltips can cover the button they're about.
        _webView.MouseFilter = ControlDescriptor.IsDisabled.Value ? Control.MouseFilterMode.Ignore : Control.MouseFilterMode.Stop;
    }

    /// <summary>
    /// Closes the page and frees its browser. The control can't show anything afterwards.
    /// </summary>
    public override void Shutdown() {
        if (_isShutDown)
            return;

        _isShutDown = true;
        _mainWindowFocus.WindowFocused -= OnWindowFocused;
        _webView.Url = "about:blank"; // Stops the page's scripts even if the browser outlives this call
        _webView.AlwaysActive = false; // Closes the browser, now that its window took it out of the UI tree
    }

    private bool _isShutDown;
    private bool _wasFocused;

    /// <summary>
    /// Whether the page lost the focus to nothing else in its window, and gets it back when the window does
    /// </summary>
    private bool _refocusOnReturn;

    /// <summary>
    /// Takes the focus from what has it in the page, as a browser does when it loses the focus. Text fields act on
    /// losing it: tgui's renaming fields keep the new name then.
    /// </summary>
    private const string UnfocusScript = "(function () { var el = document.activeElement;" +
        "window.opendreamFocused = el && el !== document.body ? el : null;" +
        "if (window.opendreamFocused) el.blur(); })()";

    /// <summary>
    /// Gives the focus back to what <see cref="UnfocusScript"/> took it from, unless the page gave it to something else
    /// </summary>
    private const string RefocusScript = "(function () { var el = window.opendreamFocused; window.opendreamFocused = null;" +
        "if (el && el.isConnected && document.activeElement === document.body) el.focus(); })()";

    /// <summary>
    /// RT doesn't tell CEF when the player turns to another control or window, which would close an open drop-down list
    /// and take the focus from the page's text fields
    /// </summary>
    private void CheckFocus() {
        var windowFocused = _webView.Root?.Window?.IsFocused != false;
        var isFocused = windowFocused && _webView.HasKeyboardFocus();
        if (_wasFocused && !isFocused && !_isShutDown) {
            _webView.ExecuteJavaScript(BrowserDropDowns.CloseScript + ";" + UnfocusScript);
            // A prompt has the keyboard before the window below hears that it lost the focus, and the map's focus=true
            // only takes it from the page
            _refocusOnReturn = !windowFocused || _userInterfaceManager.KeyboardFocused?.Root != _webView.Root;
            StopTextInput();
        }

        _wasFocused = isFocused;
    }

    /// <summary>
    /// Gives the page its focus back with its window's, see <see cref="CheckFocus"/>. RT takes the keyboard focus from
    /// a window that loses the focus, and has given it back by the time this hears of the window's return. A frame can't
    /// tell, as the window's own focus changes on another thread first.
    /// </summary>
    private void OnWindowFocused(IClydeWindow window, bool mapFocused) {
        if (_isShutDown || window != _webView.Root?.Window || !window.IsVisible)
            return;

        // As in BYOND, the page in front gets every key without being clicked first, even if it has no use for them.
        // One in the main window leaves them to the map until then. Nor does one take them from a text box beside it.
        // But a control in the main window can still have the keyboard: the engine doesn't hear that window lose the focus
        // if it had it from the start.
        var focused = _userInterfaceManager.KeyboardFocused;
        if (!mapFocused && window != _clyde.MainWindow && focused?.Root != _webView.Root && _webView.VisibleInTree)
            _webView.GrabKeyboardFocus();

        if (_refocusOnReturn && _webView.HasKeyboardFocus())
            _webView.ExecuteJavaScript(RefocusScript);

        _refocusOnReturn = false;
        _wasFocused |= _webView.HasKeyboardFocus(); // So the page loses it again if the click that brought the window back went elsewhere
        AskForTextInput();
    }

    public override void SetProperty(string property, string value, bool manualWinset = false) {
        switch (property) {
            case "focus":
                if (!_isShutDown && new DMFPropertyBool(value).Value) {
                    _mainWindowFocus.GiveKeyboard(_webView, _webView);
                    AskForTextInput();
                }

                break;
            default:
                base.SetProperty(property, value, manualWinset);
                break;
        }
    }

    /// <summary>
    /// Has the page say again whether it has the focus on a text field, as it only does so when that changes
    /// </summary>
    private void AskForTextInput() => _webView.ExecuteJavaScript("window.opendreamTellTextInput && opendreamTellTextInput()");

    /// <summary>
    /// Whether this turned on the window's text input, without which a field gets key presses but no text. RT does so
    /// when CEF asks for an on-screen keyboard, which it doesn't for a field that got the focus without a click.
    /// </summary>
    private bool _startedTextInput;

    /// <summary>
    /// Called when <see cref="FocusEventsScript"/> says whether the page has the focus on a text field
    /// </summary>
    internal void OnPageTextInput(bool takesText) {
        if (!takesText) {
            StopTextInput();
        } else if (!_isShutDown && _webView.HasKeyboardFocus()) {
            _webView.Root?.Window?.TextInputStart();
            _startedTextInput = true;
        }
    }

    private void StopTextInput() {
        // If another control has the keyboard by now, it's up to that one
        if (_startedTextInput && (_userInterfaceManager.KeyboardFocused == null || _webView.HasKeyboardFocus()))
            _webView.Root?.Window?.TextInputStop();

        _startedTextInput = false;
    }

    private sealed class BrowserPanel(ControlBrowser browser) : PanelContainer {
        protected override void FrameUpdate(FrameEventArgs args) {
            base.FrameUpdate(args);
            browser.CheckFocus();
        }
    }

    public override void Output(string value, string? jsFunction) {
        if (jsFunction == null || _isShutDown) return;

        // Prepare the argument to be used in JS
        //output is formatted by list2params sometimes, which means raw strings are url encoded, but the message contains & chars which are not encoded that are the params
        //so we split on &, url decode the parts, and then join them back together with , as the separator for the JS params
        var parts = value.Split('&');
        for (var i = 0; i < parts.Length; i++) {
            parts[i] = "\""+HttpUtility.JavaScriptStringEncode(HttpUtility.UrlDecode(parts[i]))+"\""; //wrap in quotes and encode for JS
        }

        // Insert the values directly into JS and execute it (what could go wrong??)
        var script = $"{jsFunction}({string.Join(",", parts)})";
        if (_waitingForPage != null)
            _waitingForPage.Add(script);
        else
            _webView.ExecuteJavaScript(script);
    }

    /// <summary>
    /// What output() sent since the last browse(), until that page has loaded. Null once it has.
    /// A page that is still on its way can't run anything. BYOND gives an open browser's new page what came after browse() too.
    /// </summary>
    private List<string>? _waitingForPage;

    /// <summary>
    /// The page on its way to this browser. Null once a script from here has reached it.
    /// </summary>
    private string? _loadingPage;

    /// <summary>
    /// The pages that browse() replaced while they were on their way. They can still report in for a moment.
    /// </summary>
    private readonly HashSet<string> _replacedPages = new();

    /// <param name="canRunScripts">Whether a script from here has reached the page, see <see cref="PageLoadedScript"/></param>
    private void OnPageLoaded(string page, bool canRunScripts) {
        if (_isShutDown || _replacedPages.Contains(page))
            return;

        if (!canRunScripts) {
            _loadingPage = page; // Not always the one browse() sent: that one may have moved on to another
            _webView.ExecuteJavaScript("window.opendreamPageReached && opendreamPageReached()");
            return;
        }

        _loadingPage = null;
        _replacedPages.Clear();
        if (_waitingForPage == null)
            return;

        var scripts = _waitingForPage;
        _waitingForPage = null;
        foreach (var script in scripts)
            _webView.ExecuteJavaScript(script);
    }

    private const string PageLoadedRequestPath = "/opendream-page-loaded/";

    /// <summary>
    /// Says when a page's own scripts have run, so it can take output(), see <see cref="OnPageLoaded"/>.
    /// For a moment after that CEF still gives scripts to the page before it. So the page says it again until one
    /// reaches it, and then says that.
    /// <br/>
    /// Following any link but a byond:// one while the page loads ends its loading there, without DOMContentLoaded. A page
    /// that did so to call Topic(), by a link to itself, stays open and takes output(). One on its way to another page
    /// leaves it to that page. A link can also turn out to be a download: a page still open after 5 seconds wasn't on its way.
    /// </summary>
    private const string PageLoadedScript = "<script>if (window === top) (function () {" +
        "var url = '" + PageLoadedRequestPath + "' + location.pathname.slice(1), tries = 0, loaded = false, leavingUntil = 0;" +
        "function isLeaving() { return performance.now() < leavingUntil; }" +
        "function say() {" +
            "if (isLeaving() || (!loaded && document.readyState !== 'complete')) return;" +
            "if (++tries > 200) clearInterval(timer); else fetch(url);" +
        "}" +
        "var timer = setInterval(say, 25);" +
        "window.opendreamPageReached = function () {" +
            "if (isLeaving()) return;" +
            "clearInterval(timer); delete window.opendreamPageReached; fetch(url + '?reached');" +
        "};" +
        "document.addEventListener('DOMContentLoaded', function () { loaded = true; say(); });" +
        // Which links leave the page is up to BrowserLinks.GetAction(), this has to agree with it
        "navigation.addEventListener('navigate', function (e) {" +
            "var to = new URL(e.destination.url);" +
            "if (to.protocol === 'byond:') return;" + // Fetched instead, so the page still goes where it was going
            "var stays = e.destination.sameDocument || !/^https?:$/.test(to.protocol) ||" +
                "(to.search && to.origin === location.origin && to.pathname === location.pathname);" +
            "leavingUntil = stays ? 0 : performance.now() + 5000;" +
        "});" +
        "})();</script>";

    public void SetFileSource(ResPath? filepath) {
        if (_loadingPage != null)
            _replacedPages.Add(_loadingPage);
        _loadingPage = filepath?.CanonPath.TrimStart('/');
        _waitingForPage = (filepath != null) ? new() : null;

        if (filepath != null) {
            Window?.EnsureOSWindow();
            UpdateScreenScript();

            // hostname must be the localhost IP for TGUI to work properly
            _webView.Url = "http://127.0.0.1/" + filepath;
        } else {
            _webView.Url = "about:blank";
        }
    }

    private void BeforeBrowseHandler(IBeforeBrowseContext context) {
        // An exception in here will freeze up / crash CEF, so catch any
        try {
            if (string.IsNullOrEmpty(_webView.Url))
                return;

            Uri oldUri = new Uri(_webView.Url);
            Uri newUri = new Uri(context.Url);

            var action = BrowserLinks.GetAction(oldUri, newUri, context.IsRedirect);
            if (action != BrowserLinks.Action.Load)
                context.DoCancel();

            if (action == BrowserLinks.Action.CallGame)
                CallGame(newUri);
        } catch (Exception e) {
            _sawmill.Error($"Exception in BeforeBrowseHandler: {e}");
        }
    }

    /// <summary>
    /// Does what a page's link to the game asks for: an embedded winset or winget, or Topic()
    /// </summary>
    private void CallGame(Uri link) {
        switch (link.Host) {
            case "winset":
                HandleEmbeddedWinset(link.Query);
                break;
            case "winget":
                HandleEmbeddedWinget(link.Query);
                break;
            default:
                _netManager.ClientSendMessage(new MsgTopic { Query = link.Query });
                break;
        }
    }

    private void RequestHandler(IRequestHandlerContext context) {
        // An exception in here will crash RT (and not log it because it's uncaught)
        try {
            Uri newUri = new Uri(context.Url);

            if (newUri is {Scheme: "http", Host: "127.0.0.1"}) {
                if (newUri.AbsolutePath == AutoplayRequestPath) {
                    _taskManager.RunOnMainThread(PressKeyForAutoplay);
                    context.DoRespondStream(Stream.Null, "text/plain");
                    return;
                }

                if (newUri.AbsolutePath == TextInputRequestPath) {
                    var takesText = newUri.Query == "?on";

                    _taskManager.RunOnMainThread(() => OnPageTextInput(takesText));
                    context.DoRespondStream(Stream.Null, "text/plain");
                    return;
                }

                Stream stream;
                HttpStatusCode status;

                if (newUri.AbsolutePath.StartsWith(PageLoadedRequestPath)) {
                    var page = Uri.UnescapeDataString(newUri.AbsolutePath[PageLoadedRequestPath.Length..]);
                    var canRunScripts = newUri.Query == "?reached";

                    _taskManager.RunOnMainThread(() => OnPageLoaded(page, canRunScripts));
                    context.DoRespondStream(Stream.Null, "text/plain");
                    return;
                }

                var resource = new ResPath(newUri.AbsolutePath);
                var path = HttpUtility.UrlDecode(resource.CanonPath); // files are saved in decoded form

                if (path.StartsWith(ByondObjectPath)) {
                    var key = $"{ByondObjectPath}{_byondObjectKey}/";

                    if (path.StartsWith(key)) {
                        var call = path[key.Length..];
                        _taskManager.RunOnMainThread(() => HandleByondObjectCall(call, newUri.Query));
                    } else {
                        _sawmill.Warning($"Ignoring a call to the BYOND object that isn't from its script: {newUri.AbsolutePath}");
                    }

                    context.DoRespondStream(Stream.Null, "text/plain");
                    return;
                }

                // The browser asks for a favicon on its own; a page without one isn't an error
                var isUnrequestedFavicon = path == "/favicon.ico" &&
                                           !_resourceManager.UserData.Exists(_dreamResource.GetCacheFilePath(path));

                if (isUnrequestedFavicon || !_dreamResource.EnsureCacheFile(path)) {
                    stream = Stream.Null;
                    status = HttpStatusCode.NotFound;
                } else {
                    try {
                        stream = _resourceManager.UserData.OpenRead(
                            _dreamResource.GetCacheFilePath(path));
                        status = HttpStatusCode.OK;

                        if (resource.Extension is "html" or "htm")
                            stream = AddScreenScript(stream);
                    } catch (FileNotFoundException) {
                        stream = Stream.Null;
                        status = HttpStatusCode.NotFound;
                    } catch (Exception e) {
                        _sawmill.Error($"Exception while loading file from {path}:\n{e}");
                        stream = Stream.Null;
                        status = HttpStatusCode.InternalServerError;
                    }
                }

                var mimeType = FileExtensionMimeTypes.GetValueOrDefault(resource.Extension, "application/octet-stream");
                context.DoRespondStream(stream, mimeType, status);
            }
        } catch (Exception e) {
            _sawmill.Error($"Exception in RequestHandler: {e}");
            context.DoCancel();
        }
    }

    /// <summary>
    /// The script that tells a page the size of the screen, see <see cref="AddScreenScript"/>, and <see cref="ByondObjectScript"/>.
    /// Read on CEF's IO thread, so it's worked out ahead of time on the game thread.
    /// Guarded by a lock, as the sandbox doesn't allow volatile fields.
    /// </summary>
    private string _screenScript = string.Empty;
    private readonly object _screenScriptLock = new();

    // Where the script goes, best first: after <head>, <html> or the doctype, so the page stays in standards mode
    private static readonly Regex[] ScreenScriptPlaces = [
        new(@"<head(\s[^>]*)?>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant),
        new(@"<html(\s[^>]*)?>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant),
        new(@"<!doctype[^>]*>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
    ];

    private void UpdateScreenScript() {
        // The biggest monitor; RT doesn't say which one the game's window is on
        var screenSize = new Vector2i(1920, 1080);
        var biggestArea = 0;
        foreach (var monitor in _clyde.EnumerateMonitors()) {
            var area = monitor.Size.X * monitor.Size.Y;
            if (area <= biggestArea)
                continue;

            biggestArea = area;
            screenSize = monitor.Size;
        }

        // Sizes in CSS pixels, like a browser gives them
        var script = "<script>(function () {" +
                     $"var w = {screenSize.X}, h = {screenSize.Y};" +
                     "function css(px) { return function () { return Math.round(px / (window.devicePixelRatio || 1)); }; }" +
                     "var sizes = { width: css(w), height: css(h), availWidth: css(w), availHeight: css(h) };" +
                     "for (var key in sizes) Object.defineProperty(Screen.prototype, key, { get: sizes[key], configurable: true });" +
                     "})();</script>";

        lock (_screenScriptLock) {
            _screenScript = script + ByondObjectScript.Replace("{key}", _byondObjectKey);
        }
    }

    /// <summary>
    /// Makes a page's mouse clicks say which of Shift, Ctrl and Alt are held, see <see cref="AddScreenScript"/>.
    /// RT sends clicks to CEF without them, so a shift-click read as a plain click. Mouse moves, wheel turns
    /// and key presses do carry them, so the page keeps track of them from those and gives them to its clicks.
    /// </summary>
    private const string ModifierKeysScript = "<script>(function () {" +
        "var clicks = { mousedown: 1, mouseup: 1, click: 1, dblclick: 1, auxclick: 1, contextmenu: 1, pointerdown: 1, pointerup: 1 };" +
        "var names = { shiftKey: 'Shift', ctrlKey: 'Control', altKey: 'Alt' }, held = {}, getters = {};" +
        "Object.keys(names).forEach(function (flag) {" +
            "var desc = Object.getOwnPropertyDescriptor(MouseEvent.prototype, flag);" +
            "if (!desc || !desc.get) return;" +
            "getters[flag] = desc.get; held[flag] = false;" +
            "Object.defineProperty(MouseEvent.prototype, flag, { configurable: true, enumerable: desc.enumerable, get: function () {" +
                "return desc.get.call(this) || (this.isTrusted && clicks[this.type] === 1 && held[flag]);" +
            "} });" +
        "});" +
        "function fromKey(e) { for (var flag in getters) held[flag] = e.key === names[flag] ? e.type === 'keydown' : e[flag]; }" +
        "function fromMouse(e) { if (clicks[e.type] === 1) return; for (var flag in getters) held[flag] = getters[flag].call(e); }" +
        "window.addEventListener('keydown', fromKey, true); window.addEventListener('keyup', fromKey, true);" +
        "window.addEventListener('mousemove', fromMouse, true); window.addEventListener('wheel', fromMouse, true);" +
        "window.addEventListener('blur', function () { for (var flag in held) held[flag] = false; }, true);" +
        "})();</script>";

    /// <summary>
    /// Does what a browser does with the Enter key, see <see cref="AddScripts"/>. RT gives a page Enter's key press but
    /// not the character it types, and browsers act on that character: Enter didn't send forms, press buttons or start
    /// new lines, and pages never heard its keypress. Once the key is released without that character arriving, this
    /// sends the keypress and then does the rest, unless the page prevented it. A release that went elsewhere
    /// (the player turned to another control first) never arrives, so turning away forgets the press.
    /// </summary>
    private const string EnterKeyScript = "<script>(function () {" +
        "var down = null;" +
        "function act(e) {" +
            "if (e.defaultPrevented || e.isComposing || e.ctrlKey || e.altKey || e.metaKey) return;" +
            "var el = document.activeElement || document.body;" +
            "if (!el.dispatchEvent(new KeyboardEvent('keypress', { key: 'Enter', code: e.code, keyCode: 13, charCode: 13, which: 13," +
                "shiftKey: e.shiftKey, bubbles: true, cancelable: true, composed: true, view: window }))) return;" +
            "if (el instanceof HTMLTextAreaElement || el.isContentEditable) {" +
                "if (!el.readOnly && !el.disabled) document.execCommand(el.isContentEditable && !e.shiftKey ? 'insertParagraph' : 'insertLineBreak');" +
                "return;" +
            "}" +
            "if (el instanceof HTMLButtonElement || (el instanceof HTMLInputElement && /^(submit|reset|button|image)$/.test(el.type))) { el.click(); return; }" +
            "if (!(el instanceof HTMLInputElement) || !el.form || /^(hidden|file|range|color)$/.test(el.type)) return;" +
            // A form sends itself when Enter is pressed in one of its fields: by its first submit button, or without
            // one if it has only one field to type in
            "var fields = 0, all = el.form.elements;" +
            "for (var i = 0; i < all.length; i++) {" +
                "if ((all[i] instanceof HTMLButtonElement || all[i] instanceof HTMLInputElement) && /^(submit|image)$/.test(all[i].type)) {" +
                    "if (!all[i].disabled) all[i].click();" +
                    "return;" +
                "}" +
                "if (all[i] instanceof HTMLInputElement && /^(text|search|url|tel|email|password|number|date|month|week|time|datetime-local)$/.test(all[i].type)) fields++;" +
            "}" +
            "if (fields <= 1) el.form.requestSubmit();" +
        "}" +
        "window.addEventListener('keydown', function (e) { if (down) act(down); down = e.isTrusted && e.key === 'Enter' ? e : null; }, true);" +
        "window.addEventListener('keypress', function (e) { if (e.isTrusted && e.key === 'Enter') down = null; }, true);" +
        "window.addEventListener('keyup', function (e) { if (e.key !== 'Enter' || !down) return; var d = down; down = null; act(d); }, true);" +
        "window.addEventListener('opendream-unfocus', function () { down = null; });" +
        "})();</script>";

    /// <summary>
    /// Tells a page's elements when the focus comes to them or leaves them, see <see cref="AddScripts"/>. RT never gives
    /// a page the browser's focus, so Chromium moves the focus between elements without a word. Pages that act when a
    /// field loses it never did: tgui's renaming fields kept their old names even after Enter, which they answer
    /// by dropping the focus. A page that has the focus, as with a debugger attached, hears it from the browser itself.
    /// <br/>
    /// Also tells the game whether the focus is on a text field, see <see cref="OnPageTextInput"/>.
    /// </summary>
    private const string FocusEventsScript = "<script>(function () {" +
        "var last = document.activeElement, telling = false;" +
        "function takesText(el) {" +
            // A frame's own fields can't always be seen from here
            "return el && (el.isContentEditable || el instanceof HTMLTextAreaElement || el instanceof HTMLIFrameElement ||" +
                "(el instanceof HTMLInputElement && !/^(button|submit|reset|image|checkbox|radio|range|color|file)$/.test(el.type)));" +
        "}" +
        "function tell() {" +
            "telling = false;" +
            "fetch('" + TextInputRequestPath + "?' + (takesText(document.activeElement) ? 'on' : 'off')).catch(function () {});" +
        "}" +
        // Once what the page is doing is done, as it may take the focus from one element to give it to the next
        "function tellSoon() { if (window !== top || telling) return; telling = true; setTimeout(tell, 0); }" +
        "function fire(el, type, other) {" +
            "el.dispatchEvent(new FocusEvent(type, { bubbles: /^focus(in|out)$/.test(type), composed: true, relatedTarget: other || null })); }" +
        "function check() {" +
            "var now = document.activeElement, old = last;" +
            "if (now === old) return;" +
            "last = now;" +
            "tellSoon();" +
            "if (document.hasFocus()) return;" +
            // Chromium still sends a changed field's change event
            "if (old && old !== document.body && old.isConnected) { fire(old, 'blur', now); fire(old, 'focusout', now); }" +
            "if (now && now !== document.body) { fire(now, 'focus', old); fire(now, 'focusin', old); }" +
        "}" +
        "['focus', 'blur'].forEach(function (name) {" +
            "var own = HTMLElement.prototype[name];" +
            "HTMLElement.prototype[name] = function () { var result = own.apply(this, arguments); check(); return result; };" +
        "});" +
        // Clicks and Tab move the focus once their events are over
        "function later() { setTimeout(check, 0); }" +
        "window.addEventListener('mousedown', later, true); window.addEventListener('keydown', later, true);" +
        // Nothing says so when the autofocus attribute gives the focus to an element, or when the one that has it is removed
        "setInterval(check, 200);" +
        "if (window !== top) return;" +
        "window.opendreamTellTextInput = tellSoon;" +
        "document.addEventListener('DOMContentLoaded', tellSoon);" +
        "})();</script>";

    private const string TextInputRequestPath = "/opendream-text-input";

    private const string AutoplayRequestPath = "/opendream-autoplay";

    /// <summary>
    /// Lets a page play sound and video without being clicked first, as BYOND does, see <see cref="AddScreenScript"/>.
    /// CEF refuses play() until the user has clicked or pressed a key in the page, which never happens in a hidden
    /// music player. A page that gets refused asks for a key press (<see cref="PressKeyForAutoplay"/>), then tries again.
    /// </summary>
    private const string AutoplayScript = "<script>(function () {" +
        "var play = HTMLMediaElement.prototype.play, allowed = null;" +
        "function askForKey() {" +
            "return allowed = allowed || new Promise(function (resolve, reject) {" +
                "function stop() { clearInterval(timer); window.removeEventListener('keydown', onKey, true); }" +
                "function onKey(e) { stop(); if (e.key === 'F15') e.stopImmediatePropagation(); resolve(); }" +
                "window.addEventListener('keydown', onKey, true);" +
                // CEF drops key presses until it has drawn the page once, so ask again until one arrives.
                // A frame never sees the key: it goes to the page around it, and that allows the frame too.
                "var tries = 0, ask = function () {" +
                    "if (navigator.userActivation.hasBeenActive) { stop(); resolve(); }" +
                    "else if (++tries > 40) { stop(); allowed = null; reject(new DOMException('', 'NotAllowedError')); }" +
                    "else fetch('" + AutoplayRequestPath + "');" +
                "}, timer = setInterval(ask, 250);" +
                "ask();" +
            "});" +
        "}" +
        "HTMLMediaElement.prototype.play = function () {" +
            "var media = this;" +
            "return play.call(media).catch(function (error) {" +
                "if (error.name !== 'NotAllowedError' || navigator.userActivation.hasBeenActive) throw error;" +
                "return askForKey().then(function () { return play.call(media); });" +
            "});" +
        "};" +
        // Media with the autoplay attribute doesn't go through play()
        "window.addEventListener('canplay', function (e) {" +
            "if (e.target.autoplay && e.target.paused && !navigator.userActivation.hasBeenActive) e.target.play().catch(function () {});" +
        "}, true);" +
        "})();</script>";

    /// <summary>
    /// Presses and releases a key that does nothing in this browser, so CEF takes the page for one the user has used.
    /// Browsers only take keys while they have the keyboard focus, so this borrows it for the key press.
    /// </summary>
    private void PressKeyForAutoplay() {
        if (_isShutDown)
            return;

        var focused = _userInterfaceManager.KeyboardFocused;
        _webView.GrabKeyboardFocus();

        var key = new KeyEventArgs(Keyboard.Key.F15, false, false, false, false, false, 0);
        _inputManager.KeyDown(key);
        _inputManager.KeyUp(key);

        if (focused != null)
            focused.GrabKeyboardFocus();
        else
            _webView.ReleaseKeyboardFocus();
    }

    /// <summary>
    /// Puts <see cref="_screenScript"/>, <see cref="ModifierKeysScript"/>, <see cref="FocusEventsScript"/>, <see cref="EnterKeyScript"/>, <see cref="BrowserDropDowns"/> and <see cref="PageLoadedScript"/> at the top of a page.
    /// CEF draws pages off-screen and only knows the size of this control, so without it a page takes that
    /// for the whole screen. tgui keeps its windows inside the screen, so every tgui window stayed as small
    /// as the window browse() first opened.
    /// </summary>
    private Stream AddScreenScript(Stream htmlStream) {
        string script;
        lock (_screenScriptLock) {
            script = _screenScript;
        }

        if (script.Length == 0)
            return htmlStream;

        script += AutoplayScript;

        string html;
        using (var reader = new StreamReader(htmlStream, Encoding.UTF8))
            html = reader.ReadToEnd();

        return new MemoryStream(Encoding.UTF8.GetBytes(AddScripts(html, script)));
    }

    /// <param name="html">The page as the game sent it</param>
    /// <param name="script">The scripts that differ between clients, to go before the ones every page gets</param>
    internal static string AddScripts(string html, string script) {
        var insertAt = 0;
        foreach (var place in ScreenScriptPlaces) {
            var match = place.Match(html);
            if (!match.Success)
                continue;

            insertAt = match.Index + match.Length;
            break;
        }

        return html.Insert(insertAt, script + ModifierKeysScript + FocusEventsScript + EnterKeyScript + BrowserDropDowns.PageScript + PageLoadedScript);
    }

    /// <summary>
    /// Handles an embedded winset
    /// <code>byond://winset?command=.quit</code>
    /// </summary>
    /// <param name="query">The query portion of the embedded winset</param>
    private void HandleEmbeddedWinset(string query) {
        // Strip the question mark out before parsing
        // Also replace ';' with '&' because they're both usable here
        query = query.Substring(1).Replace(';', '&');

        // We need to extract the control element (if one was included)
        string? element = HttpUtility.ParseQueryString(query).Get("element");

        // We can finally call winset
        InterfaceManager.WinSet(element, ParamsHelpers.ToWinsetParams(query, except: "element", value => InterfaceManager.ExpandEmbeddedWingets(value)));
    }

    /// <summary>
    /// Handles an embedded winget
    /// </summary>
    /// <param name="query">The query portion of the embedded winget</param>
    // Example: byond://winget?id=browseroutput&property=size&callback=JSFunction
    // (Not in the XML comment because '&' breaks that apparently)
    private void HandleEmbeddedWinget(string query) {
        // Strip the question mark out before parsing
        // Also replace ';' with '&' because they're both usable here
        var queryParams = HttpUtility.ParseQueryString(query.Substring(1).Replace(';', '&'));

        var elementId = queryParams.Get("id");
        var property = queryParams.Get("property");
        var callback = queryParams.Get("callback");
        if (elementId == null || property == null || callback == null) {
            _sawmill.Error($"Required arg 'id', 'property', or 'callback' not provided in embedded winget ({query})");
            return;
        }

        // TG uses property=* but really just wants size
        // TODO: Actual winget * support
        bool forceJson = true;
        if (property == "*") {
            property = "size";
            forceJson = false; // property=* does not return "as json" values (why?!)
        }

        // Multiple properties can be queried in a single winget with "&property=size,view-size"
        var properties = property.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var jsonBuilder = new StringBuilder(); // Build the JSON object that the callback receives

        jsonBuilder.Append("{ ");

        // With several elements (id=a;b or id=window.*), the callback's keys are "element.property"
        if (elementId.Contains(';') || elementId.Contains(".*")) {
            foreach (var id in InterfaceManager.ExpandElementIds(elementId)) {
                foreach (var wingetting in properties) {
                    if (jsonBuilder.Length > 2)
                        jsonBuilder.Append(", ");

                    jsonBuilder.Append('"');
                    jsonBuilder.Append(HttpUtility.JavaScriptStringEncode($"{id}.{wingetting}"));
                    jsonBuilder.Append("\": ");

                    var result = InterfaceManager.WinGet(id, wingetting, forceJson: forceJson);
                    if (forceJson) {
                        jsonBuilder.Append(result);
                    } else {
                        jsonBuilder.Append('"');
                        jsonBuilder.Append(HttpUtility.JavaScriptStringEncode(result));
                        jsonBuilder.Append('"');
                    }
                }
            }

            jsonBuilder.Append(" }");
            _webView.ExecuteJavaScript($"{callback}({jsonBuilder})");
            return;
        }

        foreach (var wingetting in properties) {
            if (jsonBuilder.Length > 2)
                jsonBuilder.Append(", ");

            jsonBuilder.Append('"');
            jsonBuilder.Append(HttpUtility.JavaScriptStringEncode(wingetting));
            jsonBuilder.Append("\": ");

            var result = InterfaceManager.WinGet(elementId, wingetting, forceJson: forceJson);
            if (forceJson) {
                jsonBuilder.Append(result);
            } else {
                jsonBuilder.Append('"');
                jsonBuilder.Append(HttpUtility.JavaScriptStringEncode(result));
                jsonBuilder.Append('"');
            }
        }

        jsonBuilder.Append(" }");

        // Execute the callback
        var json = jsonBuilder.ToString();
        _webView.ExecuteJavaScript($"{callback}({json})");
    }

    private const string ByondObjectPath = "/opendream-byond/";

    /// <summary>
    /// Only the script with the BYOND object knows this, and only the game's own pages get that script. Without it any
    /// image could make a call: a player can put one with any address on a piece of paper, for an admin to read.
    /// </summary>
    private readonly string _byondObjectKey = Guid.NewGuid().ToString("N");

    /// <summary>
    /// The BYOND object that BYOND's own browser gives to pages: winset(), winget(), command() and topic().
    /// Its calls are fetched rather than followed as byond:// links, as a second link in a row cancels the first.
    /// The page's own byond:// links are fetched too: RT's browser refuses them since v299.2.4, before we hear of them.
    /// "{key}" stands for <see cref="_byondObjectKey"/>.
    /// </summary>
    private const string ByondObjectScript = "<script>(function () {" +
        "var waiting = {}, last = 0;" +
        "function hyphenate(name) { return name.replace(/([a-z])([A-Z])/g, function (_, a, b) { return a + '-' + b.toLowerCase(); }); }" +
        "function call(name, params) { fetch('http://127.0.0.1" + ByondObjectPath + "{key}/' + name + '?' + params.toString()).catch(function () {}); }" +
        "function fields(params, rename) {" +
            "var result = new URLSearchParams();" +
            "for (var name in params) {" +
                "var value = params[name];" +
                "result.append(rename ? rename(name) : name, value === null || value === undefined ? '' : value);" +
            "}" +
            "return result;" +
        "}" +
        "window.BYOND = {" +
            "winset: function (id, params) {" +
                "call('winset', new URLSearchParams({ id: id || '', params: fields(params, hyphenate).toString() }));" +
            "}," +
            "winget: function (id, props) {" +
                "return new Promise(function (resolve) {" +
                    "waiting[++last] = resolve;" +
                    "var names = (Array.isArray(props) ? props : String(props).split(',')).map(hyphenate).join(',');" +
                    "call('winget', new URLSearchParams({ id: id || '', property: names, callback: 'BYOND.opendreamAnswer.bind(null,' + last + ')' }));" +
                "});" +
            "}," +
            "command: function (command) { this.winset(null, { command: command }); }," +
            "topic: function (params) { call('topic', fields(params)); }," +
            "opendreamAnswer: function (id, result) { var resolve = waiting[id]; delete waiting[id]; if (resolve) resolve(result); }" +
        "};" +
        "function callByLink(e, url) { e.preventDefault(); call('link', new URLSearchParams({ url: url })); }" +
        // Links, forms and location.href alike
        "navigation.addEventListener('navigate', function (e) { if (/^byond:/.test(e.destination.url)) callByLink(e, e.destination.url); });" +
        // A link clicked with Ctrl, Shift or the middle button, or with a target, goes to a new window, which this page's
        // navigation doesn't hear of. So does a form sent with a key held, but not when it's sent again after the click.
        "function onClick(e) {" +
            "if (e.defaultPrevented || e.button > 1) return;" +
            "var path = e.composedPath();" +
            "var link = path.find(function (el) { return el instanceof HTMLAnchorElement || el instanceof HTMLAreaElement; });" +
            "if (link && link.protocol === 'byond:' && !link.isContentEditable) callByLink(e, link.href);" +
            "if (e.button !== 0 || !(e.ctrlKey || e.shiftKey || e.altKey || e.metaKey)) return;" +
            "var button = path.find(function (el) {" +
                "return (el instanceof HTMLButtonElement || el instanceof HTMLInputElement) && /^(submit|image)$/.test(el.type); });" +
            "if (!button || !button.form || !/^\\s*byond:/i.test(button.getAttribute('formaction') || button.form.getAttribute('action'))) return;" +
            "e.preventDefault(); setTimeout(function () { button.form.requestSubmit(button); }, 0);" +
        "}" +
        "window.addEventListener('click', onClick); window.addEventListener('auxclick', onClick);" +
        "document.addEventListener('DOMContentLoaded', function () {" +
            "document.dispatchEvent(new Event('byond-ready')); window.dispatchEvent(new Event('byond-ready'));" +
        "});" +
        "})();</script>";

    /// <summary>
    /// Does what a page asked for through its BYOND object or a byond:// link, see <see cref="ByondObjectScript"/>
    /// </summary>
    private void HandleByondObjectCall(string call, string query) {
        if (_isShutDown)
            return;

        try {
            switch (call) {
                case "winset": {
                    var parameters = HttpUtility.ParseQueryString(query);

                    InterfaceManager.WinSet(parameters["id"], ParamsHelpers.ToWinsetParams(parameters["params"] ?? string.Empty, expandValue: value => InterfaceManager.ExpandEmbeddedWingets(value)));
                    break;
                }
                case "winget":
                    HandleEmbeddedWinget(query);
                    break;
                case "topic":
                    _netManager.ClientSendMessage(new MsgTopic { Query = query });
                    break;
                case "link":
                    CallGame(new Uri(HttpUtility.ParseQueryString(query)["url"] ?? string.Empty));
                    break;
            }
        } catch (Exception e) {
            _sawmill.Error($"Exception in a page's BYOND.{call}(): {e}");
        }
    }

    /// <summary>
    /// Whether the game is currently showing this browser, i.e. browse() last sent it content rather than null
    /// </summary>
    private bool _shownByGame;

    /// <summary>
    /// Called when browse() sends content to (or clears) this browser.
    /// Like BYOND, on-show and on-hide run only when the game shows or hides the browser this way,
    /// not when the control is created, so a skin can use them to swap the browser's pane in and out.
    /// </summary>
    public void SetShownByGame(bool shown) {
        if (_shownByGame == shown)
            return;

        _shownByGame = shown;
        if (shown)
            OnShowEvent();
        else
            OnHideEvent();
    }

    private void OnShowEvent() {
        ControlDescriptorBrowser controlDescriptor = (ControlDescriptorBrowser)ControlDescriptor;
        if (!string.IsNullOrWhiteSpace(controlDescriptor.OnShowCommand.Value)) {
            InterfaceManager.RunCommand(controlDescriptor.OnShowCommand.AsRaw());
        }
    }

    private void OnHideEvent() {
        ControlDescriptorBrowser controlDescriptor = (ControlDescriptorBrowser)ControlDescriptor;
        if (!string.IsNullOrWhiteSpace(controlDescriptor.OnHideCommand.Value)) {
            InterfaceManager.RunCommand(controlDescriptor.OnHideCommand.AsRaw());
        }
    }
}

/// <summary>
/// What following a link in a browser control does
/// </summary>
public static class BrowserLinks {
    public enum Action {
        Load,
        CallGame, // Topic(), or an embedded winset or winget
        Ignore
    }

    /// <param name="page">The page that's open</param>
    /// <param name="link">Where it's going</param>
    /// <param name="isRedirect">Whether a server sent it there. Only a website's can: the game's pages come from the cache.</param>
    public static Action GetAction(Uri page, Uri link, bool isRedirect) {
        var isGamePage = IsFromGame(page) && !isRedirect;

        // Unlike in BYOND, a website can't use these: it could run any of the player's verbs
        if (link.Scheme == "byond")
            return isGamePage ? Action.CallGame : Action.Ignore;

        // A page the game sent calls Topic() by linking to itself with a query.
        // A page of a website that does so wants the page the link is to.
        if (IsFromGame(link) && link.Query != string.Empty) {
            if (!isGamePage)
                return Action.Ignore;
            if (link.AbsolutePath == page.AbsolutePath)
                return Action.CallGame;
        }

        return Action.Load;
    }

    private static bool IsFromGame(Uri uri) {
        return uri is {Scheme: "http", Host: "127.0.0.1"};
    }
}

public sealed class BrowseWinCommand : IConsoleCommand {
    public string Command => "browsewin";
    public string Description => "";
    public string Help => "";

    public void Execute(IConsoleShell shell, string argStr, string[] args) {
        if (args.Length != 1) {
            shell.WriteError("Incorrect amount of arguments! Must be a single one.");
            return;
        }

        var parameters = new BrowserWindowCreateParameters(1280, 720) {Url = args[0]};

        var cef = IoCManager.Resolve<IWebViewManager>();
        cef.CreateBrowserWindow(parameters);
    }
}
