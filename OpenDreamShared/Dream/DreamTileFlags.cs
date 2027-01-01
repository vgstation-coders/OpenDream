namespace OpenDreamShared.Dream;

/// <summary>
/// Bits OpenDream keeps in a map tile's <see cref="Robust.Shared.Map.Tile.Flags"/>
/// </summary>
public static class DreamTileFlags {
    /// <summary>
    /// The turf's area has a non-zero luminosity, so the tile is lit whatever the lights around it
    /// </summary>
    public const byte AreaLit = 1;

    /// <summary>
    /// Not BYOND behaviour: the turf's area has opendream_outdoors set, so the sky over the tile lights it
    /// (<see cref="Rendering.DreamSkiesComponent"/>)
    /// </summary>
    public const byte Outdoors = 2;

    /// <summary>
    /// Not BYOND behaviour: the turf has opendream_exposed set, so rain and snow fall on it while it's under a sky with some
    /// (<see cref="Rendering.DreamWeather"/>)
    /// </summary>
    public const byte Exposed = 4;
}
