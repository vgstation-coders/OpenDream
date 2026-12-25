using OpenDreamShared.Dream;
using OpenDreamShared.Rendering;

namespace OpenDreamRuntime.Objects.Types;

public sealed class DreamObjectFilter(DreamObjectDefinition objectDefinition) : DreamObject(objectDefinition) {
    public override bool ShouldCallNew => false;

    public DreamFilter Filter;

    /// <summary>
    /// The filter list this filter was read from, or null for a standalone <c>filter()</c>.
    /// Writing a var updates that list. Adding the filter to another list stores a copy.
    /// </summary>
    public FiltersList? AttachedTo;

    protected override bool TryGetVar(string varName, out DreamValue value) {
        if (DreamFilterHelpers.TryGetVar(Filter, varName, ObjectTree, out value))
            return true;

        // Even vars, parent_type and tag, as in BYOND
        throw new DMException($"Cannot get value of undefined var \"{varName}\" on {Filter.FilterType} filter");
    }

    protected override void SetVar(string varName, DreamValue value) {
        var newFilter = DreamFilterHelpers.SetVar(Filter, varName, value);
        if (ReferenceEquals(newFilter, Filter))
            return;

        AttachedTo?.ReplaceFilter(Filter, newFilter, varName);
        Filter = newFilter;
    }

    /// <summary>
    /// Changes this filter's vars with animate()
    /// </summary>
    /// <param name="call">How to animate them</param>
    /// <param name="arguments">The named arguments of animate(), which are the vars and how to animate them</param>
    /// <returns>The filter to animate next, if the next animate() doesn't say which</returns>
    public DreamObjectFilter Animate(AnimateCall call, Dictionary<string, DreamValue> arguments) {
        if (AttachedTo == null)
            throw new DMException("Cannot animate abstract filter");

        var isRelative = call.Flags.HasFlag(AnimationFlags.AnimationRelative);
        var newFilter = Filter;
        foreach (var (name, value) in arguments) {
            // A filter has flags of its own, but these are the animation's
            if (name is "Object" or "time" or "loop" or "easing" or "flags" or "delay")
                continue;

            newFilter = DreamFilterHelpers.SetAnimatedVar(newFilter, name, value, isRelative);
        }

        return AttachedTo.AnimateFilter(this, newFilter, call);
    }

    public static DreamObjectFilter? TryCreateFilter(DreamObjectTree objectTree, IEnumerable<(string Name, DreamValue Value)> properties) {
        Type? filterType = null;
        var propertyList = new List<(string Name, DreamValue Value)>();

        foreach (var property in properties) {
            if (property.Value.IsNull)
                continue;

            if (property.Name == "type" && property.Value.TryGetValueAsString(out var filterTypeName)) {
                filterType = DreamFilter.GetType(filterTypeName);
            }

            propertyList.Add(property);
        }

        if (filterType == null)
            return null;

        var filter = DreamFilterHelpers.Create(filterType, propertyList);

        var filterObject = objectTree.CreateObject<DreamObjectFilter>(objectTree.Filter);
        filterObject.Filter = filter;
        return filterObject;
    }

    public static DreamObjectFilter? TryCreateFilter(DreamObjectTree objectTree, DreamList list) {
        static IEnumerable<(string, DreamValue)> EnumerateProperties(DreamList list) {
            foreach (var key in list.Enumerate()) {
                if (!key.TryGetValueAsString(out var keyStr))
                    continue;

                using var value = list.GetElement(key);
                if (value.IsNull)
                    continue;

                yield return (keyStr, value);
            }
        }

        return TryCreateFilter(objectTree, EnumerateProperties(list));
    }
}
