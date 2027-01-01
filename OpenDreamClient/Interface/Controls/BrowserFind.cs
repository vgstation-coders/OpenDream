namespace OpenDreamClient.Interface.Controls;

/// <summary>
/// Searches a page's text and marks what it finds, for the <see cref="UI.BrowserFindBar"/>.
/// <br/>
/// CEF can search by itself, but RT doesn't pass that on. So the page does it, without changing any of its elements:
/// its own scripts can go on working with them. It can't look into what another website shows in a frame.
/// </summary>
internal static class BrowserFind {
    /// <summary>The name of the call that the page makes when Ctrl+F was pressed in it, and it has no use for that itself</summary>
    internal const string OpenCall = "find";

    /// <summary>The name of the call with which the page says how many matches there are, and which one is the current</summary>
    internal const string FoundCall = "found";

    /// <summary>Goes at the top of every page. "{calls}" stands for the address of the page's calls.</summary>
    internal const string PageScript = """
        <script>(function () {
            var query = null, matches = [], current = -1, sheet = null, observer = null, timer = 0, nextSearchAt = 0, barHeight = 0;

            function call(what) { fetch('{calls}' + what).catch(function () {}); }

            window.addEventListener('keydown', function (e) {
                if (!e.isTrusted || e.altKey || e.metaKey) return;
                var opens = e.keyCode === 70 && e.ctrlKey && !e.shiftKey, steps = e.keyCode === 114 && !e.ctrlKey && query;
                if (!opens && !steps) return;

                // The page may use the key itself, which is known once all of it has heard of the key
                setTimeout(function () {
                    if (e.defaultPrevented) return;
                    if (opens) call('find'); else if (query) step(e.shiftKey ? -1 : 1);
                }, 0);
            }, true);

            // The page's text, with a \0 between what isn't on one line, and where in it each text node starts
            function readPage() {
                var page = { text: '', nodes: [], starts: [] };
                function breakLine() { if (page.text && !page.text.endsWith('\0')) page.text += '\0'; }
                function read(element) {
                    if (/^(script|style|noscript|textarea|select|iframe)$/i.test(element.tagName)) return;
                    var style = getComputedStyle(element);
                    if (style.display === 'none') return;
                    var isInline = /^(inline|contents)$/.test(style.display) && element.tagName !== 'BR';
                    if (!isInline) breakLine();
                    for (var child = element.firstChild; child; child = child.nextSibling) {
                        if (child.nodeType === Node.ELEMENT_NODE) read(child);
                        if (child.nodeType !== Node.TEXT_NODE || style.visibility !== 'visible') continue;
                        page.nodes.push(child); page.starts.push(page.text.length);
                        page.text += child.data;
                    }
                    if (!isInline) breakLine();
                }
                if (document.body) read(document.body);
                return page;
            }

            function toRange(match) {
                var range = document.createRange();
                range.setStart(match.startContainer, match.startOffset); range.setEnd(match.endContainer, match.endOffset);
                return range;
            }

            // Finds all matches again. The current one stays, or else becomes the first one from there on.
            function search() {
                var startedAt = performance.now();
                var page = readPage(), last = matches[current], from = -1, at = 0, found;
                if (last) {
                    var lastNode = page.nodes.indexOf(last.startContainer);
                    if (lastNode >= 0) from = page.starts[lastNode] + last.startOffset;
                }

                function place(index) { // The matches are in order, so this only ever goes on from the last place
                    while (at + 1 < page.nodes.length && page.starts[at + 1] <= index) at++;
                    return index - page.starts[at];
                }

                var lastIndex = current;
                matches = []; current = -1; query.lastIndex = 0;
                while ((found = query.exec(page.text))) {
                    var match = {};
                    match.startOffset = place(found.index); match.startContainer = page.nodes[at];
                    match.endOffset = place(found.index + found[0].length - 1) + 1; match.endContainer = page.nodes[at];
                    if (current < 0 && from >= 0 && found.index >= from) current = matches.length;
                    matches.push(new StaticRange(match));
                }

                if (matches.length && current < 0) {
                    if (last) current = from >= 0 ? 0 : Math.min(lastIndex, matches.length - 1);
                    else current = Math.max(0, matches.findIndex(function (match) { return toRange(match).getBoundingClientRect().bottom > 0; }));
                }

                var all = new Highlight();
                matches.forEach(function (match) { all.add(match); });
                CSS.highlights.set('opendream-find', all);
                // So that a page with a lot of text isn't busy with this all the time
                nextSearchAt = performance.now() + Math.max(250, 5 * (performance.now() - startedAt));
            }

            function show() {
                if (!sheet) {
                    sheet = new CSSStyleSheet();
                    sheet.replaceSync('::highlight(opendream-find) { background-color: #ffff00; color: #000000; }' +
                        '::highlight(opendream-find-current) { background-color: #ff9632; color: #000000; }');
                    document.adoptedStyleSheets.push(sheet);
                }

                var one = new Highlight();
                one.priority = 1;
                if (matches[current]) one.add(matches[current]);
                CSS.highlights.set('opendream-find-current', one);
                call('found?' + new URLSearchParams({ index: current + 1, count: matches.length }));
            }

            function scrollToCurrent() {
                if (!matches[current]) return;
                var range = toRange(matches[current]);

                function scroll(element, box) {
                    var rect = range.getBoundingClientRect(), boxTop = Math.min(Math.max(box.top, barHeight), box.bottom); // Not under the bar
                    element.scrollBy({
                        left: rect.left < box.left || rect.right > box.right ? (rect.left + rect.right - box.left - box.right) / 2 : 0,
                        top: rect.top < boxTop || rect.bottom > box.bottom ? (rect.top + rect.bottom - boxTop - box.bottom) / 2 : 0,
                        behavior: 'instant'
                    });
                }

                for (var element = range.startContainer.parentElement; element; element = element.parentElement)
                    if (element !== document.scrollingElement) scroll(element, element.getBoundingClientRect());
                if (document.scrollingElement) scroll(document.scrollingElement, { left: 0, top: 0, right: innerWidth, bottom: innerHeight });
            }

            function step(by) {
                if (!by || timer) search(); // Or the matches are up to date
                if (matches.length) current = (current + by + matches.length) % matches.length;
                show(); scrollToCurrent();
            }

            function stop() {
                if (observer) observer.disconnect();
                clearTimeout(timer); timer = 0;
                query = null; matches = []; current = -1;
                CSS.highlights.delete('opendream-find'); CSS.highlights.delete('opendream-find-current');
            }

            // by: 1 for the next match, -1 for the one before, or 0 for new text. Without text, it's over.
            window.opendreamFind = function (text, by, height) {
                if (!text) { stop(); return; }

                barHeight = height;
                var words = text.split(/\s+/).map(function (word) { return word.replace(/[\\^$.*+?()[\]{}|\/]/g, '\\$&'); });
                query = new RegExp(words.join('\\s+'), 'giu');
                step(by);

                // The chat gets new lines, and windows new figures. At once if possible, as what's replaced loses its mark.
                function update() { timer = 0; search(); show(); }
                observer = observer || new MutationObserver(function () {
                    if (timer) return;
                    var wait = nextSearchAt - performance.now();
                    if (wait > 0) timer = setTimeout(update, wait); else update();
                });
                observer.observe(document.documentElement, { childList: true, characterData: true, subtree: true });
            };
        })();</script>
        """;
}
