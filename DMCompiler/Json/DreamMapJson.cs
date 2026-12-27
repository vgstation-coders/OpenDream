// ReSharper disable AutoPropertyCanBeMadeGetOnly.Global

using System.Text.Json;

namespace DMCompiler.Json;

public sealed class DreamMapJson {
    public int MaxX { get; set; }
    public int MaxY { get; set; }
    public int MaxZ { get; set; }
    public Dictionary<string, CellDefinitionJson> CellDefinitions { get; set; } = new();
    public List<MapBlockJson> Blocks { get; set; } = new();
}

public sealed class CellDefinitionJson(string name) {
    public string Name { get; set; } = name;
    public MapObjectJson? Turf { get; set; }
    public MapObjectJson? Area { get; set; }
    public List<MapObjectJson> Objects { get; set; } = new();
}

public sealed class MapObjectJson(int type) {
    public int Type { get; set; } = type;
    public Dictionary<string, object?>? VarOverrides { get; set; }

    /// <summary>
    /// Which of <see cref="VarOverrides"/> are variables that the type's init proc sets, such as lists.
    /// They must be applied after it runs, or it would replace them with the type's own values.
    /// </summary>
    public HashSet<string>? InitProcVarOverrides { get; set; }

    public bool AddVarOverride(string varName, object? varValue) {
        VarOverrides ??= new();
        bool contained = VarOverrides.ContainsKey(varName);
        VarOverrides[varName] = varValue;
        return !contained;
    }

    /// <summary>
    /// Whether both are the same type with the same edits, whatever order the edits are in.
    /// BYOND gives all of a map's tiles with an equal area one instance of it.
    /// </summary>
    public override bool Equals(object? obj) {
        if (obj is not MapObjectJson json || Type != json.Type)
            return false;
        if ((VarOverrides?.Count ?? 0) != (json.VarOverrides?.Count ?? 0))
            return false;
        if (VarOverrides == null || json.VarOverrides == null)
            return true;

        foreach (var (varName, value) in VarOverrides) {
            if (!json.VarOverrides.TryGetValue(varName, out var otherValue) || !ValuesEqual(value, otherValue))
                return false;
        }

        return true;
    }

    public override int GetHashCode() {
        int varNames = 0;
        if (VarOverrides != null) {
            foreach (var varName in VarOverrides.Keys)
                varNames ^= varName.GetHashCode(); // The same in any order
        }

        return HashCode.Combine(Type, varNames);
    }

    private static bool ValuesEqual(object? a, object? b) {
        // The values of a compiled map. Their own Equals() compares references.
        if (a is JsonElement jsonA && b is JsonElement jsonB)
            return JsonElement.DeepEquals(jsonA, jsonB);

        return Equals(a, b);
    }
}

public sealed class MapBlockJson(int x, int y, int z) {
    public int X { get; set; } = x;
    public int Y { get; set; } = y;
    public int Z { get; set; } = z;
    public int Width { get; set; }
    public int Height { get; set; }
    public List<string> Cells { get; set; } = new();
}
