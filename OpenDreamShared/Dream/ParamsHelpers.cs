using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Text;
using System.Web;

namespace OpenDreamShared.Dream;

public static class ParamsHelpers {
    /// <summary>
    /// Enumerates every parameter of a winset() string. These are list2params() strings, except that a value in
    /// double quotes may contain ';', '&amp;' and '=', and is kept exactly as written (quotes included).
    /// Like BYOND, spaces around a key or value are ignored, so "background-color = #fff" works.
    /// A repeated parameter is only given once, with its last value.
    /// </summary>
    public static List<KeyValuePair<string, string>> EnumerateWinsetParams(string winsetParams) {
        var result = new List<KeyValuePair<string, string>>();
        var index = new Dictionary<string, int>();

        foreach (var rawSegment in SplitOutsideQuotes(winsetParams, ';', '&')) {
            // Trimmed before decoding, so an encoded space (%20) is kept
            var segment = rawSegment.Trim();
            if (segment.Length == 0)
                continue;

            string key, value;
            var equalsPos = IndexOfOutsideQuotes(segment, '=');
            if (equalsPos == -1) { // "a;b" sets a and b to ""
                key = DecodeOutsideQuotes(segment);
                value = string.Empty;
            } else {
                key = DecodeOutsideQuotes(segment.Substring(0, equalsPos).TrimEnd());
                value = DecodeOutsideQuotes(segment.Substring(equalsPos + 1).TrimStart());
            }

            if (index.TryGetValue(key, out var existing)) {
                result[existing] = new(key, value);
            } else {
                index[key] = result.Count;
                result.Add(new(key, value));
            }
        }

        return result;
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

    private static int IndexOfOutsideQuotes(string text, char searchFor) {
        var inQuotes = false;

        for (var i = 0; i < text.Length; i++) {
            var c = text[i];

            if (inQuotes && c == '\\') {
                i++;
            } else if (c == '"') {
                inQuotes = !inQuotes;
            } else if (!inQuotes && c == searchFor) {
                return i;
            }
        }

        return -1;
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
