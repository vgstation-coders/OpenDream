using System.Linq;
using System.Text.RegularExpressions;

namespace OpenDreamClient.Interface.Html;

/// <summary>
/// The CSS in a control's style parameter, which classes in its HTML refer to.
/// For example, a map with <c>style=".center { text-align: center; }"</c> centers maptext in <c>&lt;span class='center'&gt;</c>.
/// Only rules with plain class selectors (<c>.name</c>, or a comma-separated list of them) are read.
/// </summary>
public sealed class StyleSheet {
    private static readonly Regex CommentRegex = new(@"/\*.*?\*/", RegexOptions.Singleline);

    private readonly List<(string ClassName, List<(string Property, string Value)> Declarations)> _rules = new();

    public StyleSheet(string css) {
        css = CommentRegex.Replace(css, "");

        foreach (var rule in css.Split('}')) {
            var brace = rule.IndexOf('{');
            if (brace == -1)
                continue;

            var declarations = ParseDeclarations(rule[(brace + 1)..]);
            foreach (var selector in rule[..brace].Split(',')) {
                var trimmed = selector.Trim();
                if (trimmed.Length < 2 || trimmed[0] != '.' || trimmed.AsSpan(1).IndexOfAny(" .#:>+~[*") != -1)
                    continue;

                _rules.Add((trimmed[1..], declarations));
            }
        }
    }

    /// <summary>
    /// Sets the properties of every rule matching one of the space-separated class names.
    /// Rules apply in stylesheet order, so a later rule wins, as in CSS.
    /// </summary>
    public void Apply(string classNames, Dictionary<string, string> style) {
        var classes = classNames.Split(' ', StringSplitOptions.RemoveEmptyEntries);

        foreach (var (className, declarations) in _rules) {
            if (!classes.Contains(className))
                continue;

            foreach (var (property, value) in declarations)
                SetDeclaration(style, property, value);
        }
    }

    /// <summary>
    /// Sets one declaration, expanding the font shorthand into the properties it sets, so a later declaration overrides it as in CSS
    /// </summary>
    public static void SetDeclaration(Dictionary<string, string> style, string property, string value) {
        if (property == "font")
            ExpandFontShorthand(value, style);
        else
            style[property] = value;
    }

    /// <summary>
    /// The font shorthand: <c>[style] [variant] [weight] size[/line-height] family</c>, e.g. <c>italic bold 9px/1.2 Verdana, sans-serif</c>.
    /// The style, weight and line-height it leaves out go back to normal, as in CSS.
    /// </summary>
    public static void ExpandFontShorthand(string value, Dictionary<string, string> style) {
        var fontStyle = "normal";
        var fontWeight = "normal";
        var rest = value.Trim();

        while (rest.Length > 0) {
            var word = NextWord(rest, out var restAfter);
            var lower = word.ToLowerInvariant();

            if (lower is "italic" or "oblique") {
                fontStyle = lower;
            } else if (lower is "bold" or "bolder" or "lighter" || (lower.Length == 3 && lower.EndsWith("00") && char.IsDigit(lower[0]))) {
                fontWeight = lower;
            } else if (lower is not ("normal" or "small-caps")) { // normal resets what's already the default; we don't draw small caps
                break;
            }

            rest = restAfter;
        }

        // The size, which may run into a /line-height with or without spaces around the slash
        var size = NextWord(rest, out rest);
        string? lineHeight = null;
        var slash = size.IndexOf('/');
        if (slash != -1) {
            lineHeight = size[(slash + 1)..];
            size = size[..slash];
            if (lineHeight.Length == 0)
                lineHeight = NextWord(rest, out rest);
        } else if (rest.StartsWith('/')) {
            rest = rest[1..].TrimStart();
            lineHeight = NextWord(rest, out rest);
        }

        // Without a size and a family it isn't a valid font shorthand
        if (size.Length == 0 || rest.Length == 0)
            return;

        style["font-style"] = fontStyle;
        style["font-weight"] = fontWeight;
        style["font-size"] = size;
        style["line-height"] = string.IsNullOrEmpty(lineHeight) ? "normal" : lineHeight;
        style["font-family"] = rest;
    }

    private static string NextWord(string text, out string rest) {
        var space = text.IndexOf(' ');
        var word = space == -1 ? text : text[..space];
        rest = space == -1 ? "" : text[(space + 1)..].TrimStart();
        return word;
    }

    /// <summary>
    /// Reads CSS declarations such as an inline style attribute: <c>color: #ff0000; text-align: center</c>
    /// </summary>
    public static List<(string Property, string Value)> ParseDeclarations(string css) {
        var declarations = new List<(string, string)>();

        foreach (var declaration in css.Split(';')) {
            var colon = declaration.IndexOf(':');
            if (colon == -1)
                continue;

            var property = declaration[..colon].Trim().ToLowerInvariant();
            var value = declaration[(colon + 1)..].Replace("!important", "").Trim();
            if (property.Length == 0 || value.Length == 0)
                continue;

            declarations.Add((property, value));
        }

        return declarations;
    }
}
