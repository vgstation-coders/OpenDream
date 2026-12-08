using OpenDreamShared.Dream;
using Robust.Shared.Utility;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace OpenDreamClient.Interface.Html;

// Super naive HTML parser for displaying formatted messages throughout the interface
public static class HtmlParser {
    private const string TagNotClosedError = "HTML tag was not closed";

    private static ISawmill? _sawmill;
    private static ISawmill Sawmill => _sawmill ??= IoCManager.Resolve<ILogManager>().GetSawmill("opendream.html_parser");
    private static readonly HashSet<string> WarnedAttributes = new();

    // An attribute's value may be quoted or bare, with spaces around the = (<font size = 8>)
    private static Regex? _attributeMatchRegex;
    private static Regex AttributeMatchRegex => _attributeMatchRegex ??= new Regex(@"[^\s=]+(?:\s*=\s*(?:""[^""]*""|'[^']*'|[^\s""'>]+))?");

    /// <param name="styleSheet">The control's style parameter, for the classes in the text</param>
    public static void Parse(string text, FormattedMessage appendTo, StyleSheet? styleSheet = null) {
        StringBuilder currentText = new();
        Stack<string> tags = new();
        int i;

        void SkipWhitespace() {
            while (i < text.Length && char.IsWhiteSpace(text[i]))
                i++;
        }

        void PushCurrentText() {
            if (currentText.Length == 0)
                return;

            appendTo.AddText(currentText.ToString());
            currentText.Clear();
        }

        void SkipComment() {
            while ((i - 2 < 0 || (text[i - 2] != '-' || text[i - 1] != '-' || text[i] != '>')) && text.Length > 2)
                i++;
        }

        for (i = 0; i < text.Length; i++) {
            char c = text[i];

            switch (c) {
                case '<':
                    PushCurrentText();

                    i++;
                    SkipWhitespace();
                    if (i >= text.Length) {
                        Sawmill.Error(TagNotClosedError);
                        return;
                    }

                    bool closingTag = text[i] == '/';
                    if (closingTag)
                        i++;

                    // Gather everything between the '<' and '>'
                    do {
                        c = text[i];
                        if (c == '>')
                            break;

                        currentText.Append(c);
                        i++;
                    } while (i < text.Length);

                    if (c != '>') {
                        Sawmill.Error(TagNotClosedError);
                        return;
                    }

                    string insideTag = currentText.ToString();
                    string[] attributes = AttributeMatchRegex.Matches(insideTag)
                        .Where(x => x.Length > 0)
                        .Select(x => x.Value)
                        .ToArray();
                    string tagType = attributes[0].ToLowerInvariant();

                    currentText.Clear();

                    bool isSelfClosing = IsSelfClosing(tagType, attributes);

                    // remove self-closing slash if attached to tagType
                    tagType = tagType.TrimEnd('/');

                    // remove self-closing slash at end of attributes, if present
                    if (attributes.Length > 0) {
                        attributes[^1] = attributes[^1].TrimEnd('/');
                    }

                    if (closingTag) {
                        if (isSelfClosing) {
                            // ignore closing tags of void elements since they don't
                            // do anything anyway. Should probably warn.
                            return;
                        } else if (tags.Count == 0) {
                            Sawmill.Error("Unexpected closing tag");
                            return;
                        } else if (tags.Peek() != tagType) {
                            Sawmill.Error($"Invalid closing tag </{tagType}>, expected </{tags.Peek()}>");
                            return;
                        }

                        appendTo.Pop();
                        tags.Pop();
                    } else {
                        // If a comment contained other HTML tags, we need to make sure those also
                        // get skipped.
                        if (tagType == "!--") {
                            SkipComment();
                            continue;
                        }
                        if (!isSelfClosing) {
                            tags.Push(tagType);
                        }

                        if (tagType == "br") {
                            appendTo.PushNewline();
                        } else {
                            appendTo.PushTag(new MarkupNode(tagType, null, ParseAttributes(attributes, styleSheet)), selfClosing: isSelfClosing);
                        }
                    }

                    break;
                case '&':
                    // HTML named/numbered entity
                    int end = text.IndexOf(';', i);
                    if (end == -1) {
                        // browsers usually allow for some fallibility here
                        break;
                    }

                    string insideEntity = text.Substring(i + 1, end - (i + 1));
                    i = end;

                    if (insideEntity.StartsWith('#')) {
                        if (int.TryParse(insideEntity.Substring(1), out int result)) {
                            currentText.Append((char)result);
                        }
                    } else {
                        switch (insideEntity) {
                            case "nbsp": currentText.Append("\u00A0"); break;
                            case "lt": currentText.Append("<"); break;
                            case "gt": currentText.Append(">"); break;
                            case "amp": currentText.Append("&"); break;
                            case "quot": currentText.Append("\""); break;
                            case "apos": currentText.Append("'"); break;
                            case "cent": currentText.Append("¢"); break;
                            case "pound": currentText.Append("£"); break;
                            case "yen": currentText.Append("¥"); break;
                            case "euro": currentText.Append("€"); break;
                            case "copyright": currentText.Append("©"); break;
                            case "trademark": currentText.Append("®"); break;
                            default:
                                currentText.Append("&" + insideEntity + ";");
                                break;
                        }
                    }

                    break;
                case '\n':
                    PushCurrentText();
                    appendTo.PushNewline();
                    break;
                default:
                    // Not really HTML, but this is a very convenient place to put this
                    if (c == StringFormatting.Icon) {
                        // The appearance ID is encoded in the next 2 chars (4 bytes)
                        var upper = (ushort)text[++i];
                        var lower = (ushort)text[++i];
                        var appearanceId = (uint)((upper << 16) | lower);

                        PushCurrentText();
                        appendTo.PushTag(new MarkupNode("icon", new(appearanceId), null), true);
                        break;
                    }

                    currentText.Append(c);
                    break;
            }
        }

        PushCurrentText();
        while (tags.TryPop(out _))
            appendTo.Pop();
    }

    /**
     * <summary>
     * Returns if a tag is written in old self-closing form, or if the tag
     * represents a void element, which must have no children
     * </summary>
     */
    private static bool IsSelfClosing(string tagType, string[] attributes) {
        if (tagType.EndsWith("/") || attributes[^1].EndsWith("/")) {
            return true;
        }

        switch (tagType) {
            case "area":
            case "base":
            case "br":
            case "col":
            case "embed":
            case "hr":
            case "img":
            case "input":
            case "link":
            case "meta":
            case "param":
            case "source":
            case "track":
            case "wbr":
                return true;

            default:
                return false;
        }
    }

    private static Dictionary<string, MarkupParameter> ParseAttributes(string[] attributes, StyleSheet? styleSheet) {
        Dictionary<string, MarkupParameter> parsedAttributes = new();
        string? classNames = null, inlineStyle = null;

        for (int i = 1; i < attributes.Length; i++) { // First one should be the tag type, skip it
            string attribute = attributes[i];

            if (attribute == "") // tag ended with a detached self-closing slash
                continue;

            int equalsIndex = attribute.IndexOf('=');
            if (equalsIndex == -1)
                continue;

            string attributeName = attribute.Substring(0, equalsIndex).TrimEnd().ToLowerInvariant();
            string attributeValue = attribute.Substring(equalsIndex + 1).TrimStart();
            if (attributeValue.Length == 0)
                continue;

            // Quotes are optional, as in BYOND: <font size=1> and <font size='1'> are the same
            string attributeTextValue = attributeValue;
            if (attributeValue.Length >= 2 && attributeValue[0] is '"' or '\'' && attributeValue[^1] == attributeValue[0])
                attributeTextValue = attributeValue.Substring(1, attributeValue.Length - 2);

            MarkupParameter parameter;
            switch (attributeName) {
                case "size":
                    // <font size=+1> and size=-1 are relative to the default size, 3
                    var sizeText = attributeTextValue.Trim();
                    long.TryParse(sizeText, out var longValue);
                    if (sizeText.StartsWith('+') || sizeText.StartsWith('-'))
                        longValue += 3;

                    parameter = new(longValue);
                    break;
                case "face":
                    parameter = new(attributeTextValue);
                    break;
                case "valign":
                    parameter = new(attributeTextValue.Trim().ToLowerInvariant());
                    break;
                case "color":
                    if (!Color.TryFromName(attributeTextValue, out var color))
                        color = Color.TryFromHex(attributeTextValue, out var parsedColor) ? parsedColor : Color.Black;

                    parameter = new(color);
                    break;
                case "align":
                    parameter = new(attributeTextValue.ToLowerInvariant());
                    break;
                case "class":
                    classNames = attributeTextValue;
                    continue;
                case "style":
                    inlineStyle = attributeTextValue;
                    continue;
                default:
                    if (WarnedAttributes.Add(attributeName))
                        Sawmill.Debug($"Unimplemented HTML attribute \"{attributeName}\"");
                    continue;
            }

            parsedAttributes.TryAdd(attributeName, parameter);
        }

        if (classNames != null || inlineStyle != null)
            ApplyStyle(parsedAttributes, classNames, inlineStyle, styleSheet);

        return parsedAttributes;
    }

    /// <summary>
    /// Turns the CSS of a tag's classes and style attribute into the attributes our tags read.
    /// Supported: color (text color), text-align ("align"), vertical-align ("valign"), -dm-text-outline ("outline-width" and "outline-color"),
    /// and the font properties font-family, font-size, font-weight, font-style and line-height (and the font shorthand), kept as text for
    /// <see cref="Rendering.MapTextStyle"/> to read, as sizes like em and % depend on the parent's font.
    /// </summary>
    private static void ApplyStyle(Dictionary<string, MarkupParameter> attributes, string? classNames, string? inlineStyle, StyleSheet? styleSheet) {
        var style = new Dictionary<string, string>();
        if (classNames != null)
            styleSheet?.Apply(classNames, style);

        // The style attribute beats any class
        if (inlineStyle != null) {
            foreach (var (property, value) in StyleSheet.ParseDeclarations(inlineStyle))
                StyleSheet.SetDeclaration(style, property, value);
        }

        foreach (var property in FontProperties) {
            if (style.TryGetValue(property, out var value))
                attributes[property] = new(value);
        }

        if (style.TryGetValue("vertical-align", out var verticalAlign))
            attributes["valign"] = new(verticalAlign.ToLowerInvariant());

        // CSS also beats the color attribute of <font>
        if (style.TryGetValue("color", out var colorText) && TryParseColor(colorText, out var color))
            attributes["color"] = new(color);

        if (style.TryGetValue("text-align", out var align))
            attributes["align"] = new(align.ToLowerInvariant());

        if (style.TryGetValue("-dm-text-outline", out var outline) && TryParseOutline(outline, out var outlineWidth, out var outlineColor)) {
            attributes["outline-width"] = new(outlineWidth);
            attributes["outline-color"] = new(outlineColor);
        }
    }

    private static readonly string[] FontProperties = ["font-family", "font-size", "font-weight", "font-style", "line-height"];

    private static bool TryParseColor(string text, out Color color) {
        return Color.TryFromName(text, out color) || Color.TryFromHex(text, out color);
    }

    /// <summary>
    /// Reads BYOND's -dm-text-outline: a width, a color and an optional "sharp", e.g. "1px black" or "2px #000 sharp".
    /// The width defaults to 1px and the color to black. A width of 0 or "none" means no outline.
    /// </summary>
    private static bool TryParseOutline(string text, out long width, out Color color) {
        width = 1;
        color = Color.Black;

        foreach (var part in text.Split(' ', StringSplitOptions.RemoveEmptyEntries)) {
            if (part.Equals("none", StringComparison.OrdinalIgnoreCase))
                return false;

            if (part.EndsWith("px", StringComparison.OrdinalIgnoreCase)) {
                if (float.TryParse(part[..^2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var pixels))
                    width = (long)MathF.Round(pixels);
            } else if (TryParseColor(part, out var partColor)) {
                color = partColor;
            }
        }

        return width > 0;
    }
}
