using System;
using System.Numerics;
using Robust.Shared.Analyzers;
using Robust.Shared.GameObjects;
using Robust.Shared.GameStates;
using Robust.Shared.Maths;
using Robust.Shared.Serialization;
using Robust.Shared.ViewVariables;

namespace OpenDreamShared.Rendering;

/// <summary>
/// Not BYOND behaviour: the skies over parts of a z-level, made by DM code with opendream_sky(). On the z-level's grid.
/// </summary>
/// <remarks>
/// A sky lights the turfs under it whose area has opendream_outdoors set (<see cref="Dream.DreamTileFlags.Outdoors"/>),
/// all of them evenly, and its light spreads from them as the light of opendream_light() does. So a whole planet's daylight
/// is one sky, and changing the time of day is one change to it.
/// </remarks>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(true)]
public sealed partial class DreamSkiesComponent : Component {
    /// <summary>
    /// The oldest first. Where skies overlap, the newest one lights the tiles.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoNetworkedField] public DreamSky[] Skies = [];

    /// <summary>
    /// The sky that lights a tile, if it's outdoors: the newest one it's under
    /// </summary>
    /// <param name="skies">Oldest first</param>
    /// <param name="tile">In turf coordinates</param>
    /// <returns>Its index, or -1 if there's no sky over the tile</returns>
    public static int SkyOver(ReadOnlySpan<DreamSky> skies, Vector2i tile) {
        for (var i = skies.Length - 1; i >= 0; i--) {
            if (skies[i].Contains(tile))
                return i;
        }

        return -1;
    }
}

/// <summary>
/// A sky over a block of turfs. Its light can fade from one color to another over time.
/// </summary>
/// <param name="Low">Its bottom-left turf</param>
/// <param name="High">Its top-right turf</param>
/// <param name="From">Its light when it started fading: color times power, as DM colors are, with 1 for white at full brightness</param>
/// <param name="To">Its light once it's done fading</param>
/// <param name="FadeStart">When it started fading, in game time</param>
/// <param name="FadeEnd">When it's done fading, in game time</param>
[Serializable, NetSerializable]
public readonly record struct DreamSky(Vector2i Low, Vector2i High, Vector3 From, Vector3 To, TimeSpan FadeStart, TimeSpan FadeEnd) {
    /// <summary>
    /// How many steps light fades in from 0 to 1. Each step is one of the 255 a pixel's color has.
    /// </summary>
    public const float FadeSteps = 255;

    /// <summary>
    /// The weather under it
    /// </summary>
    public DreamWeather Weather { get; init; }

    /// <param name="tile">In turf coordinates</param>
    public bool Contains(Vector2i tile) {
        return tile.X >= Low.X && tile.Y >= Low.Y && tile.X <= High.X && tile.Y <= High.Y;
    }

    /// <summary>
    /// Whether the sky makes the turfs under it visible in the dark, as an area with luminosity does: whenever it has any
    /// light at either end of its fade
    /// </summary>
    public bool IsLit => MathF.Max(From.X, MathF.Max(From.Y, From.Z)) > 0 || MathF.Max(To.X, MathF.Max(To.Y, To.Z)) > 0;

    /// <summary>
    /// Whether its light is still changing at a time
    /// </summary>
    public bool IsFading(TimeSpan time) => time < FadeEnd;

    /// <summary>
    /// The light the sky gives at a time. While it fades, that's rounded to steps that show, so clients draw it again and
    /// the server works it out again only when it's different by enough to see, and both have the same light.
    /// </summary>
    public Vector3 LightAt(TimeSpan time) {
        if (time >= FadeEnd)
            return To;
        if (time <= FadeStart)
            return From;

        var light = Vector3.Lerp(From, To, (float)((time - FadeStart) / (FadeEnd - FadeStart)));
        return new Vector3(MathF.Round(light.X * FadeSteps), MathF.Round(light.Y * FadeSteps), MathF.Round(light.Z * FadeSteps)) / FadeSteps;
    }
}
