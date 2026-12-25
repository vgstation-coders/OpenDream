using System.Reflection;
using OpenDreamRuntime.Objects;
using OpenDreamRuntime.Objects.Types;
using OpenDreamRuntime.Procs.Native;
using OpenDreamRuntime.Resources;
using OpenDreamShared.Dream;

namespace OpenDreamRuntime;

/// <summary>
/// Converts DM filter vars (DreamValues) directly onto <see cref="DreamFilter"/> classes.
/// </summary>
public static class DreamFilterHelpers {
    private static readonly Dictionary<Type, Dictionary<string, (FieldInfo Field, bool Required)>> FieldsByType = BuildFieldsByType();

    private static Dictionary<Type, Dictionary<string, (FieldInfo Field, bool Required)>> BuildFieldsByType() {
        var cache = new Dictionary<Type, Dictionary<string, (FieldInfo Field, bool Required)>>();
        foreach (var type in DreamFilter.AllTypes) {
            cache[type] = BuildFields(type);
        }

        return cache;
    }

    private static Dictionary<string, (FieldInfo Field, bool Required)> BuildFields(Type type) {
        var fields = new Dictionary<string, (FieldInfo, bool)>();
        for (Type? t = type; t != null && t != typeof(object); t = t.BaseType) {
            foreach (var field in t.GetFields(BindingFlags.Public | BindingFlags.Instance)) {
                var dataField = field.GetCustomAttribute<DataFieldAttribute>();
                if (dataField?.Tag == null)
                    continue;

                fields[dataField.Tag] = (field, dataField.Required);
            }
        }

        return fields;
    }

    private static Dictionary<string, (FieldInfo Field, bool Required)> GetFields(Type filterType) => FieldsByType[filterType];

    /// <summary>
    /// Creates a new filter of the given type, applying defaults from field initializers,
    /// setting the provided vars, and enforcing required fields.
    /// </summary>
    public static DreamFilter Create(Type filterType, IEnumerable<(string Name, DreamValue Value)> vars) {
        var filter = (DreamFilter)Activator.CreateInstance(filterType)!;
        var provided = new HashSet<string>();

        foreach (var (name, value) in vars) {
            if (SetField(filter, name, value))
                provided.Add(name);
        }

        foreach (var (name, field) in GetFields(filterType)) {
            if (field.Required && !provided.Contains(name))
                throw new Exception($"Filter type \"{filter.FilterType}\" requires a value for \"{name}\"");
        }

        return filter;
    }

    /// <summary>
    /// Returns a copy of the filter with the var changed, or the same filter if the value is unchanged.
    /// The original is never modified, since other appearances may share it.
    /// </summary>
    /// <exception cref="DMException">The filter type has no such var, or the var is read-only</exception>
    public static DreamFilter SetVar(DreamFilter filter, string varName, DreamValue value) {
        if (varName is "type" or "name")
            throw new DMException($"Cannot set var \"{varName}\" on filters");
        if (!GetFields(filter.GetType()).TryGetValue(varName, out var fieldInfo))
            throw new DMException($"Cannot set undefined var \"{varName}\" on {filter.FilterType} filter");

        var converted = Convert(value, fieldInfo.Field.FieldType, varName);
        if (Equals(fieldInfo.Field.GetValue(filter), converted))
            return filter;

        var newFilter = filter with { };
        fieldInfo.Field.SetValue(newFilter, converted);
        UpdateColorAlpha(newFilter, varName);
        return newFilter;
    }

    /// <summary>
    /// Like <see cref="SetVar"/>, for a var that's given to animate(). That's less strict: a value of the wrong type is a
    /// 0 or nothing, or leaves a color as it was.
    /// </summary>
    /// <param name="filter">The filter, which isn't modified</param>
    /// <param name="varName">The var to change</param>
    /// <param name="value">Its new value</param>
    /// <param name="isRelative">Add a number to the value there is, or multiply a color or transform with it (ANIMATION_RELATIVE)</param>
    /// <exception cref="DMException">The filter type has no such var, or it can't be animated</exception>
    public static DreamFilter SetAnimatedVar(DreamFilter filter, string varName, DreamValue value, bool isRelative) {
        if (varName is "type" or "name" || !GetFields(filter.GetType()).TryGetValue(varName, out var fieldInfo))
            throw new DMException($"bad arg name '{varName}'");

        var field = fieldInfo.Field;
        var oldValue = field.GetValue(filter)!;
        object newValue;
        if (oldValue is float or short) {
            var number = value.UnsafeGetValueAsFloat();

            newValue = oldValue switch {
                short oldNumber => (short)(isRelative ? oldNumber + number : number),
                _ => isRelative ? (float)oldValue + number : number
            };
        } else {
            try {
                newValue = Convert(value, field.FieldType, varName);
            } catch (Exception) {
                newValue = oldValue switch {
                    int => 0, // No icon
                    string => string.Empty,
                    ColorMatrix => ColorMatrix.Identity,
                    Matrix3x2 => Matrix3x2.Identity,
                    _ => oldValue
                };
            }

            if (isRelative) {
                switch (newValue) {
                    case Color color:
                        newValue = (Color)oldValue * color;
                        break;
                    case ColorMatrix matrix:
                        var oldMatrix = (ColorMatrix)oldValue;
                        ColorMatrix.Multiply(ref oldMatrix, ref matrix, out var multiplied);
                        newValue = multiplied;
                        break;
                    case Matrix3x2 transform:
                        newValue = (Matrix3x2)oldValue * transform;
                        break;
                }
            }
        }

        var newFilter = filter with { };
        field.SetValue(newFilter, newValue);
        UpdateColorAlpha(newFilter, varName);
        return newFilter;
    }

    /// <summary>
    /// Reads a filter var. Returns false if the filter type has no such var.
    /// </summary>
    public static bool TryGetVar(DreamFilter filter, string varName, DreamObjectTree objectTree, out DreamValue value) {
        if (!GetFields(filter.GetType()).TryGetValue(varName, out var fieldInfo)) {
            value = DreamValue.Null;
            return false;
        }

        value = fieldInfo.Field.GetValue(filter) switch {
            float f => new(f),
            short s => new(s),
            // Filters store their icon as a resource ID
            int iconId => iconId != 0 && IoCManager.Resolve<DreamResourceManager>().TryLoadResource(iconId, out var icon)
                ? new(icon)
                : DreamValue.Null,
            string { Length: > 0 } str => new(str),
            Color color => new(color.A >= 1f ? color.ToHexNoAlpha().ToLower() : color.ToHex().ToLower()),
            ColorMatrix matrix => new(CreateColorMatrixList(objectTree, matrix)),
            Matrix3x2 m => new(DreamObjectMatrix.MakeMatrix(objectTree, m.M11, m.M21, m.M31, m.M12, m.M22, m.M32)),
            _ => DreamValue.Null // Null or empty string
        };

        return true;
    }

    private static DreamList CreateColorMatrixList(DreamObjectTree objectTree, ColorMatrix matrix) {
        var list = objectTree.CreateList(20);
        foreach (float entry in matrix.GetValues())
            list.Add(new(entry));

        return list;
    }

    private static bool SetField(DreamFilter filter, string varName, DreamValue value) {
        var fields = GetFields(filter.GetType());
        if (!fields.TryGetValue(varName, out var fieldInfo))
            return false;

        fieldInfo.Field.SetValue(filter, Convert(value, fieldInfo.Field.FieldType, varName));
        UpdateColorAlpha(filter, varName);
        return true;
    }

    /// <summary>
    /// The alpha of these filters is the same thing as that of their color, so whichever was set last changes the other
    /// </summary>
    private static void UpdateColorAlpha(DreamFilter filter, string varName) {
        switch (filter) {
            case DreamFilterDropShadow shadow when varName == "color": shadow.Alpha = MathF.Round(shadow.Color.A * 255); break;
            case DreamFilterDropShadow shadow when varName == "alpha": shadow.Color.A = ToColorAlpha(shadow.Alpha); break;
            case DreamFilterOutline outline when varName == "color": outline.Alpha = MathF.Round(outline.Color.A * 255); break;
            case DreamFilterOutline outline when varName == "alpha": outline.Color.A = ToColorAlpha(outline.Alpha); break;
            case DreamFilterBloom bloom when varName == "threshold": bloom.Alpha = MathF.Round(bloom.Threshold.A * 255); break;
            case DreamFilterBloom bloom when varName == "alpha": bloom.Threshold.A = ToColorAlpha(bloom.Alpha); break;
        }

        static float ToColorAlpha(float alpha) => Math.Clamp(alpha, 0, 255) / 255;
    }

    private static object Convert(DreamValue value, Type fieldType, string varName) {
        if (fieldType == typeof(float)) {
            if (value.TryGetValueAsFloat(out var floatValue))
                return floatValue;

            throw new Exception($"Value {value} is not a float");
        }

        if (fieldType == typeof(int)) {
            if (varName == "icon") {
                if (value.IsNull) // No icon
                    return 0;

                var resourceManager = IoCManager.Resolve<DreamResourceManager>();
                if (!resourceManager.TryLoadIcon(value, out var icon))
                    throw new Exception($"Value {value} is not a valid IconResource type");

                return icon.Id;
            }

            if (value.TryGetValueAsInteger(out var intValue))
                return intValue;

            throw new Exception($"Value {value} is not an integer");
        }

        if (fieldType == typeof(short)) {
            if (value.TryGetValueAsInteger(out var intValue))
                return (short)intValue;

            throw new Exception($"Value {value} is not an integer");
        }

        if (fieldType == typeof(string)) {
            if (value.TryGetValueAsString(out var stringValue))
                return stringValue;
            if (value.IsNull)
                return string.Empty;

            throw new Exception($"Value {value} is not a string");
        }

        if (fieldType == typeof(Color)) {
            if (value.TryGetValueAsString(out var colorString) && ColorHelpers.TryParseColor(colorString, out var color))
                return color;

            throw new Exception($"Value {value} is not a color");
        }

        if (fieldType == typeof(ColorMatrix)) {
            if (value.IsNull)
                return ColorMatrix.Identity;
            if (value.TryGetValueAsString(out var maybeColorString)) {
                if (ColorHelpers.TryParseColor(maybeColorString, out Color basicColor))
                    return new ColorMatrix(basicColor);
            } else if (value.TryGetValueAsDreamList(out var matrixList)) {
                if (DreamProcNativeHelpers.TryParseColorMatrix(matrixList, out ColorMatrix matrix))
                    return matrix;
            }

            throw new Exception($"Value {value} is not a color matrix");
        }

        if (fieldType == typeof(Matrix3x2)) {
            if (value.TryGetValueAsDreamObject<DreamObjectMatrix>(out var matrixObject)) {
                return new Matrix3x2(
                    matrixObject.A, matrixObject.D,
                    matrixObject.B, matrixObject.E,
                    matrixObject.C, matrixObject.F);
            }

            throw new Exception($"Value {value} is not a matrix");
        }

        throw new Exception($"Unsupported filter field type {fieldType}");
    }
}
