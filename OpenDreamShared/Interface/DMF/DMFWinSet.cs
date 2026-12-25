namespace OpenDreamShared.Interface.DMF;

public sealed class DMFWinSet(
    string? element,
    string attribute,
    string value) {
    public readonly string? Element = element;
    public readonly string Attribute = attribute;
    public readonly string Value = value;
}
