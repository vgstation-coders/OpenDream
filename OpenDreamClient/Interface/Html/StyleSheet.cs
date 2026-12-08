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
                style[property] = value;
        }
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
