using System;
using System.Numerics;
using Robust.Shared.Serialization;

namespace OpenDreamShared.Rendering;

/// <summary>
/// What the weather under a sky looks like
/// </summary>
/// <param name="Rain">How hard it rains, from 0 to 1</param>
/// <param name="Snow">How hard it snows, from 0 to 1</param>
/// <param name="Clouds">How much of the sky has clouds, from 0 to 1. Their shadows take some of the sky's light.
/// The more there are the larger they get, and at 1 they're one even cover.</param>
/// <param name="Wind">Which way the wind blows, in tiles a second. Clouds go along with it, but slower.</param>
[Serializable, NetSerializable]
public readonly record struct WeatherLook(float Rain, float Snow, float Clouds, Vector2 Wind) {
    /// <summary>
    /// Whether there's anything to draw but the shadows of clouds
    /// </summary>
    public bool Falls => Rain > 0 || Snow > 0;

    public static WeatherLook Lerp(in WeatherLook from, in WeatherLook to, float amount) {
        return new(
            from.Rain + (to.Rain - from.Rain) * amount,
            from.Snow + (to.Snow - from.Snow) * amount,
            from.Clouds + (to.Clouds - from.Clouds) * amount,
            Vector2.Lerp(from.Wind, to.Wind, amount));
    }
}

/// <summary>
/// Not BYOND behaviour: the weather under a sky, set by DM code with opendream_weather() and opendream_lightning(). Clients
/// draw it on the turfs outdoors. It's only for show: the light DM code gets from opendream_lumcount() is without it.
/// </summary>
/// <remarks>
/// Everything about it follows from the game's time, so it's sent once whenever it changes, and every client has the same
/// clouds in the same place.
/// </remarks>
/// <param name="From">What it looked like when it started changing</param>
/// <param name="To">What it looks like once it's done changing</param>
/// <param name="FadeStart">When it started changing, in game time</param>
/// <param name="FadeEnd">When it's done changing, in game time</param>
/// <param name="Drift">How far the wind had blown the clouds at <paramref name="FadeStart"/>, in tiles</param>
/// <param name="LightningAt">When lightning last struck, in game time</param>
/// <param name="LightningPower">How bright that was, from 0 to 1</param>
[Serializable, NetSerializable]
public readonly record struct DreamWeather(WeatherLook From, WeatherLook To, TimeSpan FadeStart, TimeSpan FadeEnd, Vector2 Drift,
    TimeSpan LightningAt, float LightningPower) {
    /// <summary>
    /// How long a flash of lightning is seen for
    /// </summary>
    private const double FlashSeconds = 0.6;

    /// <summary>
    /// How long it's seen for by players who don't want flashes
    /// </summary>
    private const double GlowSeconds = 1.5;

    public WeatherLook LookAt(TimeSpan time) {
        if (time >= FadeEnd)
            return To;
        if (time <= FadeStart)
            return From;

        return WeatherLook.Lerp(From, To, (float)((time - FadeStart) / (FadeEnd - FadeStart)));
    }

    /// <summary>
    /// How far the wind has blown the clouds at a time, in tiles. It never jumps, also when the wind changes.
    /// </summary>
    public Vector2 DriftAt(TimeSpan time) {
        var seconds = Math.Max(0, (time - FadeStart).TotalSeconds);
        var fade = Math.Max(0, (FadeEnd - FadeStart).TotalSeconds);
        var fading = Math.Min(seconds, fade);

        // The wind changes evenly while it fades, so that's half of the change on average
        var drift = From.Wind * (float)fading;
        if (fading > 0)
            drift += (To.Wind - From.Wind) * (float)(fading * fading / (2 * fade));

        return Drift + drift + To.Wind * (float)(seconds - fading);
    }

    /// <summary>
    /// How bright the lightning is at a time: a flash, and a weaker one right after
    /// </summary>
    /// <param name="time">In game time</param>
    /// <param name="flashes">Otherwise it's a dim glow that comes and goes, for players that flashes are bad for</param>
    public float LightningBrightnessAt(TimeSpan time, bool flashes) {
        var seconds = (time - LightningAt).TotalSeconds;
        if (LightningPower <= 0 || seconds < 0)
            return 0;

        if (!flashes)
            return seconds < GlowSeconds ? LightningPower * 0.25f * (float)Math.Sin(Math.PI * seconds / GlowSeconds) : 0;
        if (seconds >= FlashSeconds)
            return 0;

        var flash = Math.Exp(-seconds * 14);
        if (seconds > 0.14)
            flash = Math.Max(flash, 0.7 * Math.Exp(-(seconds - 0.14) * 8));

        return LightningPower * (float)(flash * (1 - seconds / FlashSeconds));
    }
}
