namespace OpenDreamClient.Interface.Controls;

/// <summary>
/// Copies what a page's user copies through the game's own clipboard.
/// <br/>
/// On Linux, a program that copies has to hand out the text whenever another one pastes it. CEF doesn't hear of those
/// requests, as RT has it leave the system's events to the program (ExternalMessagePump), and doesn't see to them. So text
/// copied in a page could only be pasted in a page: prompts and other programs waited for an answer that never came.
/// Pasting in a page works without that, as CEF waits for the text itself.
/// </summary>
internal static class BrowserClipboard {
    /// <summary>Whether this is needed. Windows keeps the text itself.</summary>
    internal static readonly bool IsNeeded = Environment.NewLine != "\r\n"; // The sandbox allows no better way to tell

    /// <summary>The name of the call that the page makes, with the text as its "text"</summary>
    internal const string Call = "copy";

    /// <summary>
    /// Goes at the top of every page, before the page's own scripts. "{calls}" stands for the address of the page's calls.
    /// <br/>
    /// It keeps the browser's own copy event to itself and gives the page another, as CEF would still take the
    /// clipboard after hearing of this copy. Chromium leaves the clipboard alone when an event is prevented without any data.
    /// </summary>
    internal const string PageScript = """
        <script>(function () {
            function onCopy(e) {
                if (!e.isTrusted || (e.target instanceof HTMLInputElement && e.target.type === 'password')) return;
                e.stopImmediatePropagation(); e.preventDefault();

                var data = new DataTransfer();
                var isDefault = e.target.dispatchEvent(new ClipboardEvent(e.type, { clipboardData: data, bubbles: true, cancelable: true, composed: true }));
                var text = isDefault ? getSelection().toString().replace(/\u00a0/g, ' ') : data.getData('text/plain');
                if (text) fetch('{calls}copy?' + new URLSearchParams({ text: text })).catch(function () {});
                if (isDefault && e.type === 'cut') document.execCommand('delete');
            }

            window.addEventListener('copy', onCopy, true); window.addEventListener('cut', onCopy, true);
        })();</script>
        """;
}
