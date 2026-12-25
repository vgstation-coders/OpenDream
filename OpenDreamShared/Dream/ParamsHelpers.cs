using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Text;
using System.Web;
using OpenDreamShared.Interface.DMF;

namespace OpenDreamShared.Dream;

/// <summary>
/// A parameter of a winset(). Its value is for the DMF parser to read.
/// </summary>
public readonly record struct WinsetParam(string Key, string Value) {
    /// <summary>
    /// Whether it's written "key!=value", which as a condition is true if the value is another one
    /// </summary>
    public bool IsNot { get; init; }

    /// <summary>
    /// Whether there's a '=' after its name. There isn't after the "b" of "text=a b", which may not be a setting at all.
    /// </summary>
    public bool HasEquals { get; init; }

    /// <summary>
    /// What's between this parameter and the next one: '?' if this is a condition, ':' before what applies if one is
    /// false, ' ' if nothing separates them, and otherwise ';'
    /// </summary>
    public char Separator { get; init; }

    /// <summary>
    /// Whether this is the "a=b" of "a=b ? c=d : e=f"
    /// </summary>
    public bool IsCondition => Separator == '?';
}

public static class ParamsHelpers {
    /// <summary>
    /// Enumerates every parameter of a winset() string. These are list2params() strings, except that a value in
    /// quotes may contain a space or any separator, and is kept exactly as written (quotes included).
    /// Like BYOND, spaces around a key or value are ignored, so "background-color = #fff" works. A space or a line
    /// break after a value ends it, and another parameter can follow without a ';', as in "mainwindow.macro=macro input.focus=true".
    /// The values are for the DMF parser to read, so one that has been decoded is in quotes.
    /// A repeated parameter is given every time: a winset may run several commands.
    /// <see cref="FollowWinsetConditions"/> gives the ones that apply when some are conditions.
    /// </summary>
    /// <param name="expandValue">
    /// Fills in the [[element.param]]s of a value. What's put in stays part of that value, whatever is in it, so another
    /// player's text can't set anything else or run a command. Those in a command, also one that's only set as an
    /// element's, are left for when it runs.
    /// </param>
    public static List<WinsetParam> EnumerateWinsetParams(string winsetParams, Func<string, string>? expandValue = null) {
        const string separators = ";&?:";
        var result = new List<WinsetParam>();
        var lookupsEnd = expandValue == null ? -1 : winsetParams.LastIndexOf("]]", StringComparison.Ordinal);
        var index = 0;

        Skip(";&");
        while (index < winsetParams.Length) {
            var keyStart = index;
            if (winsetParams[index] == ':') // As in ":map.icon-size=32"
                index++;

            ReadWord("!=" + separators);
            var key = HttpUtility.UrlDecode(winsetParams.Substring(keyStart, index - keyStart));
            var isNot = Skip("!");
            var hasEquals = Skip("="); // A '!' after it is part of the value, as url_encode() and list2params() leave it as it is
            var value = ReadWord("=" + separators); // Nothing in "a;b", which sets a and b to ""
            var hasValue = value.Length > 0;

            // What was decoded or filled in is put in quotes, because the DMF parser would take a space or a quote in it
            // for syntax: "command=say+%22hi%22" only ran "say"
            var expand = IsCommandSetting(key) ? null : expandValue;
            if (!value.StartsWith('"') && !value.StartsWith('\'')) {
                // An encoded [[element.param]] is text, and what's filled in isn't decoded
                var decoded = expand == null
                    ? HttpUtility.UrlDecode(value)
                    : ReplaceLookups(value, (lookup, _) => expand(lookup), HttpUtility.UrlDecode);
                if (decoded != value)
                    value = new DMFPropertyString(decoded).AsArg();
            } else if (expand != null && value.Contains("[[")) {
                value = new DMFPropertyString(expand(DMFParser.ElementWinSetValue(value))).AsArg();
            }

            Skip("");
            if (index < winsetParams.Length && winsetParams[index] == '=') { // The rest of "a=b=c" means nothing
                SkipUntil(separators);
                hasValue = false;
            }

            // A '?' or ':' only makes a condition with a value before it and something after it. "a=Really?" sets a.
            var separator = index < winsetParams.Length && winsetParams[index] is '?' or ':' ? winsetParams[index++] : ' ';
            if (Skip(";&") || (separator != ' ' && (!hasValue || index == winsetParams.Length)))
                separator = ';';

            if (key.Length > 0)
                result.Add(new(key, value) { IsNot = isNot, HasEquals = hasEquals, Separator = separator });
        }

        return result;

        // Skips spaces and the given characters, and returns whether there were any of the characters
        bool Skip(string characters) {
            var skipped = false;

            for (; index < winsetParams.Length; index++) {
                if (characters.Contains(winsetParams[index]))
                    skipped = true;
                else if (!char.IsWhiteSpace(winsetParams[index]))
                    break;
            }

            return skipped;
        }

        void SkipUntil(string ends) {
            while (index < winsetParams.Length && !ends.Contains(winsetParams[index])) {
                // All of "[[element.param as format]]" is one word where it's filled in
                var lookup = index < lookupsEnd ? DMFLexer.GetLookup(winsetParams, index) : null;
                index += lookup?.Length ?? 1;
            }
        }

        // Reads text up to a space or one of the characters. If it starts with quotes, that's what is in them.
        string ReadWord(string ends) {
            var start = index;
            var quote = index < winsetParams.Length ? winsetParams[index] : '\0';
            if (quote is not ('"' or '\'')) {
                SkipUntil(ends + " \t\r\n");
                return winsetParams.Substring(start, index - start);
            }

            for (index++; index < winsetParams.Length && winsetParams[index] != quote; index++) {
                if (winsetParams[index] == '\\')
                    index++; // Skip the escaped character
            }

            // Quotes left open run to the end of the text
            index = Math.Min(index + 1, winsetParams.Length);
            var quoted = winsetParams.Substring(start, index - start);
            SkipUntil(ends + " \t\r\n");
            return quoted;
        }
    }

    /// <summary>
    /// Whether a winset's parameter is a command: "command", or one that an element runs later, such as "button.command"
    /// or "window.on-close"
    /// </summary>
    private static bool IsCommandSetting(string key) {
        var setting = key.AsSpan(key.LastIndexOf('.') + 1).Trim();

        return setting.Equals("command", StringComparison.OrdinalIgnoreCase) || setting.StartsWith("on-", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Whether a parameter's name can be written in a winset without being read as anything else
    /// </summary>
    private static bool IsPlainName(string name) {
        for (var i = 0; i < name.Length; i++) {
            if (char.IsWhiteSpace(name[i]) || char.IsControl(name[i]) || "\"';&?=!\\%+".Contains(name[i]) || (name[i] == ':' && i != 0))
                return false;
        }

        return name.Length > 0;
    }

    /// <summary>
    /// Replaces every [[element.param]], given with its index, and the text between them
    /// </summary>
    private static string ReplaceLookups(string text, Func<string, int, string> replaceLookup, Func<string, string> replaceText) {
        var result = new StringBuilder();
        var lookupsEnd = text.LastIndexOf("]]", StringComparison.Ordinal); // Looking for the end of every "[[" after it is slow
        var start = 0; // Of the text after the last lookup

        for (var index = 0; index < lookupsEnd; index++) {
            if (DMFLexer.GetLookup(text, index) is not { } lookup)
                continue;

            result.Append(replaceText(text.Substring(start, index - start))).Append(replaceLookup(lookup, index));
            start = index + lookup.Length;
            index = start - 1;
        }

        return result.Append(replaceText(text.Substring(start))).ToString();
    }

    /// <summary>
    /// Gives the parameters of a winset that apply, for a condition such as "a=b ? c=d e=f : g=h", as BYOND reads them:
    /// a ';' ends a condition, a condition in the part that applies is read as usual, and in the part that doesn't,
    /// the next one's '?' ends that part, whatever the condition is.
    /// </summary>
    /// <param name="parameters">The parameters, from <see cref="EnumerateWinsetParams"/></param>
    /// <param name="isTrue">Whether a condition is true. It's asked for after what comes before the condition was given.</param>
    public static IEnumerable<WinsetParam> FollowWinsetConditions(IEnumerable<WinsetParam> parameters, Func<WinsetParam, bool> isTrue) {
        var inCondition = false; // Whether a ':' starts what applies if the condition is false
        var skipping = false;

        foreach (var parameter in parameters) {
            if (!skipping && !parameter.IsCondition)
                yield return parameter;

            switch (parameter.Separator) {
                case '?':
                    inCondition = !skipping;
                    skipping = inCondition && !isTrue(parameter);
                    break;
                case ':':
                    skipping = inCondition && !skipping;
                    inCondition = false;
                    break;
                case ';':
                    inCondition = false;
                    skipping = false;
                    break;
            }
        }
    }

    /// <summary>
    /// Puts the values of any [[element.param]] into a command's arguments or a page's link: text in quotes, and sizes
    /// as two numbers. As in BYOND, that's not done in the value of a winset(), nor in what was put in.
    /// </summary>
    /// <param name="raw">Whether to put values in as they are, for a command that doesn't take quotes</param>
    /// <param name="winget">Gives an element's parameter, from the element's id and "param" or "param as format"</param>
    public static string ExpandEmbeddedWingets(string text, bool raw, Func<string, string, string> winget) {
        return ReplaceLookups(text, (lookup, index) => {
            var query = lookup.Substring(2, lookup.Length - 4);
            if (query == "" || query.Contains('\n'))
                return lookup;

            var elementEnd = query.LastIndexOf('.');
            if (elementEnd == -1)
                return string.Empty;

            var parameter = query.Substring(elementEnd + 1);
            if (!raw && !parameter.Contains(" as ")) {
                var end = index + lookup.Length;
                var isQuoted = index > 0 && text[index - 1] == '"' && end < text.Length && text[end] == '"';

                parameter += isQuoted ? " as escaped" : " as arg";
            }

            return winget(query.Substring(0, elementEnd), parameter);
        }, between => between);
    }

    /// <summary>
    /// Makes winset params of url-encoded names and values, with every value in quotes so that all of it is used,
    /// whatever is in it. They stay in order, with those that are repeated. One whose name would be read as more than a
    /// name is left out.
    /// </summary>
    /// <param name="urlEncoded">The names and values, separated by '&amp;'</param>
    /// <param name="except">The name of a parameter to leave out</param>
    /// <param name="expandValue">Fills in what's in a value. A command does that itself, when it runs.</param>
    public static string ToWinsetParams(string urlEncoded, string? except = null, Func<string, string>? expandValue = null) {
        var result = new StringBuilder();

        foreach (var parameter in urlEncoded.Split('&')) {
            var equalsPos = parameter.IndexOf('=');
            if (equalsPos < 1)
                continue;

            var name = HttpUtility.UrlDecode(parameter.Substring(0, equalsPos)).Trim();
            if (name == except || !IsPlainName(name))
                continue;

            if (result.Length > 0)
                result.Append(';');

            var value = HttpUtility.UrlDecode(parameter.Substring(equalsPos + 1));
            if (expandValue != null && !IsCommandSetting(name))
                value = expandValue(value);

            result.Append(name).Append('=').Append(new DMFPropertyString(value).AsArg());
        }

        return result.ToString();
    }

    /// <summary>
    /// Enumerates every key and value in a list2params string
    /// </summary>
    /// <returns>Each key in the list, and a <see cref="string"/> for a single value or <see cref="IEnumerable{string}"/> for multiple values</returns>
    public static IEnumerable<KeyValuePair<string, object>> EnumerateParams2List(string queryString) {
        queryString = queryString.Replace(";", "&");
        NameValueCollection query = HttpUtility.ParseQueryString(queryString);

        foreach (string? queryKey in query.AllKeys) {
            string[]? queryValues = query.GetValues(queryKey);

            if (queryValues == null)
                continue;

            if (queryKey == null) { // queryValues contains every value without a key
                foreach (string value in queryValues.Distinct()) {
                    int count = queryValues.Count(item => item == value);

                    if (count > 1) { // "a;a;a" creates list(a=list("","",""))
                        yield return new(value, Enumerable.Repeat(string.Empty, count));
                    } else {
                        yield return new(value, string.Empty);
                    }
                }
            } else {
                yield return new(queryKey, queryValues.Length > 1 ? queryValues : queryValues[0]);
            }
        }
    }
}
