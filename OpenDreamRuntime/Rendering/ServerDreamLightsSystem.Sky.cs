using OpenDreamRuntime.Objects.Types;
using OpenDreamShared.Rendering;
using Robust.Shared.Timing;

namespace OpenDreamRuntime.Rendering;

// The skies DM code makes with opendream_sky(): kept on the grids of their z-levels for clients, and told to the z-levels'
// LightFields as their light changes, for opendream_lumcount()
public sealed partial class ServerDreamLightsSystem {
    [Dependency] private IGameTiming _timing = default!;

    private readonly Dictionary<int, Sky> _skies = new();

    /// <summary>
    /// The skies on each z-level, the oldest first
    /// </summary>
    private readonly Dictionary<int, List<Sky>> _skiesOn = new();

    /// <summary>
    /// The skies whose light is fading from one color to another
    /// </summary>
    private readonly HashSet<Sky> _fading = new();

    private int _lastSkyNumber;

    private sealed class Sky {
        public int Z;
        public DreamSky Value;

        /// <summary>
        /// Its light as LightFields were last told it, see <see cref="DreamSky.LightAt"/>
        /// </summary>
        public Vector3 Light;
    }

    /// <summary>
    /// Makes a sky over a block of turfs, or changes or moves one
    /// </summary>
    /// <param name="number">The sky to change, or 0 for a new one</param>
    /// <param name="start">A turf at one corner of the block</param>
    /// <param name="end">The turf at the other corner, on the same z-level</param>
    /// <param name="light">The sky's color times its power</param>
    /// <param name="fade">How long it takes to change from the light it has now</param>
    /// <returns>The sky's number</returns>
    public int SetSky(int number, DreamObjectTurf start, DreamObjectTurf end, Vector3 light, TimeSpan fade) {
        var now = _timing.CurTime;
        var low = new Vector2i(Math.Min(start.X, end.X), Math.Min(start.Y, end.Y));
        var high = new Vector2i(Math.Max(start.X, end.X), Math.Max(start.Y, end.Y));
        light = Vector3.Max(light, Vector3.Zero);

        if (!_skies.TryGetValue(number, out var sky)) {
            number = ++_lastSkyNumber;
            sky = new Sky { Z = start.Z, Value = new(low, high, light, light, now, now) };
            if (fade > TimeSpan.Zero) // A new sky fades in from the dark
                sky.Value = sky.Value with { From = Vector3.Zero, FadeEnd = now + fade };

            _skies.Add(number, sky);
            if (!_skiesOn.TryGetValue(sky.Z, out var onLevel))
                _skiesOn.Add(sky.Z, onLevel = new());
            onLevel.Add(sky);
        } else {
            var old = sky.Value;
            if (sky.Z == start.Z && old.Low == low && old.High == high && old.To == light && !old.IsFading(now))
                return number;

            SkyChanged(sky); // Where it was
            if (sky.Z != start.Z) {
                _skiesOn[sky.Z].Remove(sky);
                UpdateSkiesComponent(sky.Z);

                sky.Z = start.Z;
                if (!_skiesOn.TryGetValue(sky.Z, out var onLevel))
                    _skiesOn.Add(sky.Z, onLevel = new());
                onLevel.Add(sky);
            }

            sky.Value = new(low, high, fade > TimeSpan.Zero ? old.LightAt(now) : light, light, now, now + fade) { Weather = old.Weather };
        }

        sky.Light = sky.Value.LightAt(now);
        if (sky.Value.IsFading(now))
            _fading.Add(sky);
        else
            _fading.Remove(sky);

        SkyChanged(sky);
        UpdateSkiesComponent(sky.Z);
        return number;
    }

    public void RemoveSky(int number) {
        if (!_skies.Remove(number, out var sky))
            return;

        _fading.Remove(sky);
        _skiesOn[sky.Z].Remove(sky);
        SkyChanged(sky);
        UpdateSkiesComponent(sky.Z);
    }

    /// <summary>
    /// Changes the weather under a sky. DM code doesn't see it, only clients do.
    /// </summary>
    /// <param name="number">The sky</param>
    /// <param name="look">What it's to look like</param>
    /// <param name="fade">How long it takes to change to that from what it looks like now</param>
    /// <returns>False if there's no such sky</returns>
    public bool SetWeather(int number, WeatherLook look, TimeSpan fade) {
        if (!_skies.TryGetValue(number, out var sky))
            return false;

        var now = _timing.CurTime;
        var old = sky.Value.Weather;
        if (old.To == look && (old.FadeEnd <= now || fade > TimeSpan.Zero))
            return true;

        sky.Value = sky.Value with {
            Weather = old with {
                From = fade > TimeSpan.Zero ? old.LookAt(now) : look, To = look, FadeStart = now, FadeEnd = now + fade, Drift = old.DriftAt(now)
            }
        };
        UpdateSkiesComponent(sky.Z);
        return true;
    }

    /// <summary>
    /// Has lightning light up the sky for a moment
    /// </summary>
    /// <param name="number">The sky</param>
    /// <param name="power">How bright it is, from 0 to 1</param>
    /// <returns>False if there's no such sky</returns>
    public bool StrikeLightning(int number, float power) {
        if (!_skies.TryGetValue(number, out var sky))
            return false;

        sky.Value = sky.Value with { Weather = sky.Value.Weather with { LightningAt = _timing.CurTime, LightningPower = power } };
        UpdateSkiesComponent(sky.Z);
        return true;
    }

    /// <summary>
    /// Whether a turf is under a sky that makes it visible in the dark (<see cref="DreamSky.IsLit"/>), if its area is outdoors
    /// </summary>
    public bool IsSkyLit(int x, int y, int z) {
        return SkyOver(x, y, z) is { Value.IsLit: true };
    }

    /// <summary>
    /// The light of the sky over a turf, as LightFields were last told it
    /// </summary>
    private Vector3 SkyLightOver(int x, int y, int z) {
        return SkyOver(x, y, z)?.Light ?? Vector3.Zero;
    }

    /// <summary>
    /// The newest sky a turf is under
    /// </summary>
    private Sky? SkyOver(int x, int y, int z) {
        if (!_skiesOn.TryGetValue(z, out var onLevel))
            return null;

        for (var i = onLevel.Count - 1; i >= 0; i--) {
            if (onLevel[i].Value.Contains(new(x, y)))
                return onLevel[i];
        }

        return null;
    }

    public override void Update(float frameTime) {
        if (_fading.Count == 0)
            return;

        var now = _timing.CurTime;
        foreach (var sky in _fading) {
            var light = sky.Value.LightAt(now);
            if (light == sky.Light)
                continue;

            sky.Light = light;
            SkyChanged(sky);
        }

        _fading.RemoveWhere(sky => !sky.Value.IsFading(now));
    }

    /// <summary>
    /// Tells the LightField of a sky's z-level that the light under it may have changed
    /// </summary>
    private void SkyChanged(Sky sky) {
        // Tile (1, 1) is the field's (0, 0)
        if (_fields.TryGetValue(sky.Z, out var field))
            field.SkyChanged(sky.Value.Low - Vector2i.One, sky.Value.High - Vector2i.One);
    }

    /// <summary>
    /// Sends clients the skies of a z-level
    /// </summary>
    private void UpdateSkiesComponent(int z) {
        if (z < 1 || z > _mapManager.Levels)
            return;

        var grid = _mapManager.GetZLevelEntity(z);
        var onLevel = _skiesOn.GetValueOrDefault(z);
        if (onLevel == null || onLevel.Count == 0) {
            _skiesOn.Remove(z);
            RemComp<DreamSkiesComponent>(grid);
            return;
        }

        var skies = new DreamSky[onLevel.Count];
        for (var i = 0; i < skies.Length; i++)
            skies[i] = onLevel[i].Value;

        var component = EnsureComp<DreamSkiesComponent>(grid);
        component.Skies = skies;
        Dirty(grid, component);
    }
}
