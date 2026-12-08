namespace OpenDreamShared.Dream;

/// <summary>
/// Bits OpenDream keeps in a map tile's <see cref="Robust.Shared.Map.Tile.Flags"/>
/// </summary>
public static class DreamTileFlags {
    /// <summary>
    /// The turf's area has a non-zero luminosity, so the tile is lit whatever the lights around it
    /// </summary>
    public const byte AreaLit = 1;
}
