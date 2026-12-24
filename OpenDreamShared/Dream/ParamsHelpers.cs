using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Text;
using System.Web;
using OpenDreamShared.Interface.DMF;

namespace OpenDreamShared.Dream;

public static class ParamsHelpers {
    /// <summary>
    /// Enumerates every parameter of a winset() string. These are list2params() strings, except that a value in
    /// double quotes may contain ';', '&amp;' and '=', and is kept exactly as written (quotes included).
    /// Like BYOND, spaces around a key or value are ignored, so "background-color = #fff" works. A space or a line
    /// break after a value ends it, and another parameter can follow without a ';', as in "mainwindow.macro=macro input.focus=true".
    /// The values are for the DMF parser to read, so one that has been decoded is in quotes.
    /// A repeated parameter is given every time: a winset may run several commands.
    /// </summary>
    public static List<KeyValuePair<string, string>> EnumerateWinsetParams(string winsetParams) {
        var result = new List<KeyValuePair<string, string>>();

        foreach (var rawSegment in SplitOutsideQuotes(winsetParams, ';', '&')) {
            // Trimmed before decoding, so an encoded space (%20) is kept
            var remaining = rawSegment.Trim();
            if (remaining.Length == 0)
                continue;

            if (IndexOfOutsideQuotes(remaining, '=') == -1) { // "a;b" sets a and b to ""
                Add(remaining, string.Empty);
                continue;
            }

            // What's left without a '=', such as the second word of an unquoted value, means nothing
            while (IndexOfOutsideQuotes(remaining, '=') is var equalsPos and not -1) {
                var valueStart = remaining.Substring(equalsPos + 1).TrimStart();

                int valueLength;
                if (IndexOfOutsideQuotes(valueStart, '?') != -1) // A conditional, "a=b ? c=d e=f", is read whole by the DMF parser
                    valueLength = -1;
                else if (valueStart.StartsWith('\'') && valueStart.IndexOf('\'', 1) is var closingQuote and not -1) // A file name
                    valueLength = closingQuote + 1;
                else
                    valueLength = IndexOfOutsideQuotes(valueStart, ' ', '\t', '\r', '\n');

                if (valueLength == -1)
                    valueLength = valueStart.Length;

                Add(remaining.Substring(0, equalsPos).TrimEnd(), valueStart.Substring(0, valueLength));
                remaining = valueStart.Substring(valueLength).TrimStart();
            }
        }

        return result;

        void Add(string rawKey, string rawValue) {
            var key = DecodeOutsideQuotes(rawKey);
            // A conditional isn't one value, so it can't be put in quotes
            var value = IndexOfOutsideQuotes(rawValue, '?') == -1 ? DecodeValue(rawValue) : DecodeOutsideQuotes(rawValue);

            result.Add(new(key, value));
        }
    }

    /// <summary>
    /// Makes winset params of url-encoded names and values, with every value in quotes so that all of it is used,
    /// whatever is in it. They stay in order, with those that are repeated.
    /// </summary>
    /// <param name="urlEncoded">The names and values, separated by '&amp;'</param>
    /// <param name="except">The name of a parameter to leave out</param>
    public static string ToWinsetParams(string urlEncoded, string? except = null) {
        var result = new StringBuilder();

        foreach (var parameter in urlEncoded.Split('&')) {
            var equalsPos = parameter.IndexOf('=');
            if (equalsPos < 1)
                continue;

            var name = HttpUtility.UrlDecode(parameter.Substring(0, equalsPos));
            if (name == except)
                continue;

            if (result.Length > 0)
                result.Append(';');

            var value = HttpUtility.UrlDecode(parameter.Substring(equalsPos + 1));
            result.Append(name).Append('=').Append(new DMFPropertyString(value).AsArg());
        }

        return result.ToString();
    }

    private static IEnumerable<string> SplitOutsideQuotes(string text, params char[] separators) {
        var start = 0;
        var inQuotes = false;

        for (var i = 0; i < text.Length; i++) {
            var c = text[i];

            if (inQuotes && c == '\\') {
                i++; // Skip the escaped character
            } else if (c == '"') {
                inQuotes = !inQuotes;
            } else if (!inQuotes && Array.IndexOf(separators, c) != -1) {
                yield return text.Substring(start, i - start);
                start = i + 1;
            }
        }

        yield return text.Substring(start);
    }

    private static int IndexOfOutsideQuotes(string text, params char[] searchFor) {
        var inQuotes = false;

        for (var i = 0; i < text.Length; i++) {
            var c = text[i];

            if (inQuotes && c == '\\') {
                i++;
            } else if (c == '"') {
                inQuotes = !inQuotes;
            } else if (!inQuotes && Array.IndexOf(searchFor, c) != -1) {
                return i;
            }
        }

        return -1;
    }

    /// <summary>
    /// Url-decodes a value, unless it's in quotes. What was decoded is put in quotes, because the DMF parser would take
    /// a space or a quote in it for syntax: "command=say+%22hi%22" only ran "say".
    /// </summary>
    private static string DecodeValue(string text) {
        if (text.StartsWith('"') || text.StartsWith('\''))
            return text;

        // As in BYOND, a ':' or a '=' that isn't encoded ends the value
        var end = IndexOfOutsideQuotes(text, ':', '=');
        if (end != -1)
            text = text.Substring(0, end);

        var decoded = HttpUtility.UrlDecode(text);
        return decoded == text ? text : new DMFPropertyString(decoded).AsArg();
    }

    /// <summary>
    /// URL-decodes the parts of the text that aren't in double quotes
    /// </summary>
    private static string DecodeOutsideQuotes(string text) {
        if (!text.Contains('"'))
            return HttpUtility.UrlDecode(text);

        var builder = new StringBuilder(text.Length);
        var unquotedStart = 0;
        var inQuotes = false;
        var quoteStart = 0;

        for (var i = 0; i < text.Length; i++) {
            var c = text[i];

            if (inQuotes && c == '\\') {
                i++;
            } else if (c == '"') {
                if (inQuotes) {
                    builder.Append(text, quoteStart, i - quoteStart + 1);
                    unquotedStart = i + 1;
                } else {
                    builder.Append(HttpUtility.UrlDecode(text.Substring(unquotedStart, i - unquotedStart)));
                    quoteStart = i;
                }

                inQuotes = !inQuotes;
            }
        }

        if (inQuotes) // Unterminated quote, keep the rest as it is
            builder.Append(text, quoteStart, text.Length - quoteStart);
        else
            builder.Append(HttpUtility.UrlDecode(text.Substring(unquotedStart)));

        return builder.ToString();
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
