using JetBrains.Annotations;
using Robust.Client.UserInterface.RichText;
using Robust.Shared.Utility;

namespace OpenDreamClient.Interface.Html.Tags;

/// <summary>
/// &lt;span&gt;, for its text color: <c>&lt;span style='color: #ff0000;'&gt;</c>, as SS13 runechat writes its maptext.
/// <see cref="HtmlParser"/> turns the color property of its style and classes into the "color" attribute.
/// Maptext alignment and outlines come from the same CSS, read by <see cref="Rendering.MapTextRenderer"/>.
/// </summary>
[UsedImplicitly]
public sealed class TagSpan : IMarkupTagHandler {
    public string Name => "span";

    public void PushDrawContext(MarkupNode node, MarkupDrawingContext context) {
        node.Attributes.TryGetValue("color", out var colorParameter);
        context.Color.Push(colorParameter.ColorValue ?? context.Color.Peek());
    }

    public void PopDrawContext(MarkupNode node, MarkupDrawingContext context) {
        context.Color.Pop();
    }
}
