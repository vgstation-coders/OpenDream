using System.IO;
using OpenDreamShared.Rendering;
using Robust.Shared.Serialization.Manager;
using Robust.Shared.Serialization.Markdown;
using Robust.Shared.Serialization.Markdown.Mapping;
using Robust.Shared.Serialization.Markdown.Sequence;
using Robust.Shared.Serialization.Markdown.Validation;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace OpenDreamRuntime.Rendering;

/// <summary>
/// Reads a game's <see cref="View3DRules"/> from YAML. A setting with a mistake in it is left at its default.
/// </summary>
public sealed class View3DRulesParser(ISerializationManager serialization) {
    /// <summary>The tallest walls and tables there can be, in tiles</summary>
    private const float MaxHeight = 10;

    /// <summary>The furthest down that what's under a floor or in water can be, in tiles</summary>
    private const float MaxDepth = 1;

    /// <param name="yaml">The YAML</param>
    /// <param name="mistakes">What's wrong with it, each with its line</param>
    /// <returns>Null if it isn't a list of settings at all</returns>
    public View3DRules? Parse(string yaml, out List<string> mistakes) {
        mistakes = new();

        var stream = new YamlStream();
        try {
            stream.Load(new StringReader(yaml));
        } catch (YamlException e) {
            mistakes.Add($"line {e.End.Line}: {e.Message}");
            return null;
        }

        if (stream.Documents.Count == 0) // Nothing but comments
            return new();
        if (stream.Documents[0].RootNode is not YamlMappingNode settings) {
            mistakes.Add("it has to be a list of settings, like \"wall_height: 1.25\"");
            return null;
        }

        var valid = new YamlMappingNode();
        foreach (var (name, value) in settings) {
            var found = FindMistakes(name, value);
            if (found.Count == 0)
                valid.Add(name, value);

            mistakes.AddRange(found);
        }

        return Read<View3DRules>(new MappingDataNode(valid));
    }

    private List<string> FindMistakes(YamlNode name, YamlNode value) {
        if (name is not YamlScalarNode)
            return [$"line {name.Start.Line}: the name of a setting can't be a list"];

        var mistakes = new List<string>();
        var setting = new MappingDataNode(new YamlMappingNode(name, value));
        try {
            foreach (var error in serialization.ValidateNode<View3DRules>(setting).GetErrors()) {
                var reason = error is FieldNotFoundErrorNode ? $"there's no such thing as \"{error.Node}\"" : error.ErrorReason;
                mistakes.Add($"line {LineOf(error.Node, name)}: {name}: {reason}");
            }
        } catch (Exception) { // What the validation does with a list instead of one value
            mistakes.Add($"line {name.Start.Line}: {name}: there's a list where one value should be, or the other way around");
        }

        if (mistakes.Count > 0)
            return mistakes;

        var rules = Read<View3DRules>(setting);
        if (rules.WallHeight is not (> 0 and <= MaxHeight) || rules.TableHeight is not (> 0 and <= MaxHeight))
            mistakes.Add($"line {name.Start.Line}: {name}: it has to be more than 0 and at most {MaxHeight} tiles");
        if (rules.UnderFloorDepth is not (>= 0 and <= MaxDepth) || rules.WaterDepth is not (>= 0 and <= MaxDepth) ||
            rules.DeepWaterDepth is not (>= 0 and <= MaxDepth))
            mistakes.Add($"line {name.Start.Line}: {name}: it has to be from 0 to {MaxDepth} tiles");
        if (rules.TableFront < 0)
            mistakes.Add($"line {name.Start.Line}: {name}: it can't be less than 0");
        if (setting[0].Value is SequenceDataNode entries) {
            foreach (var entry in entries) {
                if (entry is MappingDataNode && !Read<AtomRule>(entry).HasCondition)
                    mistakes.Add($"line {LineOf(entry, name)}: {name}: this doesn't say which atoms it's about");
            }
        }

        return mistakes;
    }

    private T Read<T>(DataNode node) where T : notnull {
        return serialization.Read<T>(node, notNullableOverride: true);
    }

    private static long LineOf(DataNode node, YamlNode setting) {
        return node.Start.Line > 0 ? node.Start.Line : setting.Start.Line;
    }
}
