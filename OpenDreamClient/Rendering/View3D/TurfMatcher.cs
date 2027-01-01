using OpenDreamShared.Rendering;
using Robust.Shared.Map.Components;

namespace OpenDreamClient.Rendering.View3D;

/// <summary>
/// Finds the turfs that one of the lists in <see cref="View3DRules"/> picks, whether they're drawn this frame or not
/// </summary>
/// <param name="overlay">Knows the turfs</param>
/// <param name="rules">The game's rules</param>
/// <param name="list">The list in them</param>
internal sealed class TurfMatcher(IView3DOverlay overlay, ClientView3DRulesManager rules, Func<View3DRules, List<AtomRule>> list) {
    /// <summary>
    /// Whether turfs are some of them, by their appearance
    /// </summary>
    private readonly Dictionary<int, bool> _known = new();

    private Entity<MapGridComponent>? _map;
    private View3DRules? _knownRules;

    /// <summary>
    /// Starts another frame
    /// </summary>
    /// <param name="map">The map the turfs are on</param>
    public void Begin(Entity<MapGridComponent> map) {
        _map = map;
        if (_knownRules == rules.Current)
            return;

        _knownRules = rules.Current;
        _known.Clear();
    }

    /// <summary>
    /// The appearance of the turf on a tile, or null before there's a map
    /// </summary>
    public int? FindId(Vector2i tile) => _map is { } map ? overlay.FindTurfId(map, tile) : null;

    public bool Contains(Vector2i tile) {
        var picked = list(rules.Current);
        if (picked.Count == 0 || _map is not { } map)
            return false;

        var turfId = overlay.FindTurfId(map, tile);
        if (_known.TryGetValue(turfId, out var contained))
            return contained;
        if (overlay.FindTurfAppearance(turfId) is not { } appearance) // Not loaded yet
            return false;

        var plane = DreamViewOverlay.ResolvePlane(appearance.Plane);
        contained = picked.Match(plane, appearance.Layer, appearance.Name, appearance.IconState);
        _known.Add(turfId, contained);
        return contained;
    }
}
