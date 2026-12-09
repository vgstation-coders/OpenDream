using System.Text.Json;
using DMCompiler.Bytecode;
using OpenDreamRuntime.Procs;

namespace OpenDreamRuntime.Objects.Types;

/// <summary>
/// A type path with var overrides used as a value, such as <c>/obj/item{name = "thing"}</c> in a list.
/// Like in BYOND it is not a path and prints as an empty string, and <c>new</c> on it creates
/// <see cref="BaseType"/> with <see cref="Overrides"/> applied.
/// </summary>
public sealed class DreamObjectModifiedType(DreamObjectDefinition objectDefinition) : DreamObject(objectDefinition) {
    public override bool ShouldCallNew => false;

    public TreeEntry? BaseType { get; private set; }

    /// <summary>Var name to its JSON value, in the format the compiler emits for <c>new /type{...}</c></summary>
    public Dictionary<string, object?>? Overrides { get; private set; }

    public override void Initialize(DreamProcArguments args) {
        base.Initialize(args);

        // Created by the compiler as new /__modified_type(base type, overrides as JSON)
        if (args.GetArgument(0).TryGetValueAsType(out var baseType))
            BaseType = baseType;
        if (args.GetArgument(1).TryGetValueAsString(out var overridesJson))
            Overrides = JsonSerializer.Deserialize<Dictionary<string, object?>>(overridesJson);
    }

    public override string GetDisplayName(StringFormatEncoder.FormatSuffix? article = null, ProcState? state = null) {
        return string.Empty;
    }
}
