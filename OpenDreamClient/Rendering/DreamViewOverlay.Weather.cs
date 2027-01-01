using System.Runtime.InteropServices;
using System.Threading.Tasks;
using OpenDreamShared;
using OpenDreamShared.Dream;
using OpenDreamShared.Rendering;
using Robust.Client.Graphics;
using Robust.Shared.Graphics;
using SixLabors.ImageSharp.PixelFormats;

namespace OpenDreamClient.Rendering;

/// <summary>
/// Not BYOND behaviour: the weather DM code sets with opendream_weather() and opendream_lightning(), under the sky that's over
/// the eye.
/// </summary>
/// <remarks>
/// Rain and snow are drawn in one go over all the exposed tiles, just below the lighting plane, so they're lit like the ground
/// (weather.swsl). The shadows of clouds and the light of lightning are on the lightmap (lightmap.swsl), so everything that's
/// lit by it has them.
/// </remarks>
internal sealed partial class DreamViewOverlay {
    /// <summary>
    /// The color of lightning
    /// </summary>
    private static readonly Vector3 LightningColor = new(0.82f, 0.88f, 1f);

    /// <summary>
    /// How fast each layer of rain falls and the size of its cells, in tiles, and how much further it moves than the ground
    /// when the view does. The first is the nearest to the camera. The cells are as in weather.swsl.
    /// </summary>
    private static readonly (float Speed, Vector2 Cell, float Parallax)[] RainLayers = [
        (24, new(0.45f, 2.8f), 1.25f), (19, new(0.25f, 1.9f), 1.1f), (15, new(0.17f, 1.3f), 1)
    ];

    /// <summary>
    /// Likewise for snow
    /// </summary>
    private static readonly (float Speed, float Cell, float Parallax, float Wind)[] SnowLayers = [
        (2.6f, 0.95f, 1.25f, 1.7f), (1.7f, 0.42f, 1.1f, 1.25f), (1.1f, 0.24f, 1, 1)
    ];

    /// <summary>
    /// How far clouds move before their shadows are drawn again, in tiles: half a pixel, or slow clouds would be seen to jump
    /// </summary>
    private const float CloudStep = 1 / 64f;

    /// <summary>
    /// How fast clouds go, as a part of the wind's speed on the ground. They're far up, so their shadows are slow.
    /// </summary>
    private const float CloudPace = 0.4f;

    private ShaderInstance _weatherInstance = default!;

    /// <summary>
    /// Makes the noise and the clouds once, for every map control
    /// </summary>
    private static Task<(Rgba32[] Noise, CloudShapes Clouds, Rgba32[] CloudPixels)>? _weatherShapesTask;

    /// <summary>
    /// The clouds, or null until <see cref="_weatherShapesTask"/> is done. There's no weather to see until then.
    /// </summary>
    private CloudShapes? _cloudShapes;
    private OwnedTexture? _cloudShapesTexture, _weatherNoiseTexture;
    private bool _weatherFlashes;

    /// <summary>
    /// The sky with the weather that's drawn, as an index of <see cref="_skies"/>, or -1
    /// </summary>
    private int _weatherSky = -1;

    /// <summary>
    /// The lowest plane with sprites that show the lightmap this frame, or int.MaxValue
    /// </summary>
    private int _lightmapPlane;

    /// <summary>
    /// How far from where a secondary map shows its turfs they are on the map
    /// </summary>
    private Vector2 _visTurfOffset;

    private WeatherLook _weather;
    private Vector2 _weatherDrift;
    private float _lightning;

    /// <summary>
    /// What clouds and lightning the lightmap was last drawn with
    /// </summary>
    private (float Clouds, Vector2 Drift, float Lightning) _lightmapWeather;

    /// <summary>
    /// 1 for each tile of <see cref="_lightWalls"/> that <see cref="_weatherSky"/> lights, and that smoothed like its light
    /// </summary>
    private Vector3[] _underWeather = [];
    private IRenderTexture? _underWeatherRenderTarget;
    private readonly List<DrawVertexUV2DColor> _underWeatherVertices = new();

    /// <summary>
    /// Which tiles of the lightmap rain and snow fall on, and which are drawn, see weather.swsl
    /// </summary>
    private OwnedTexture? _weatherTilesTexture;
    private Rgba32[] _weatherTiles = [], _lastWeatherTiles = [];

    /// <summary>
    /// What line-of-sight shadows hide of those tiles in the 3D view (opendream.pixel_shadows), or null if they hide nothing
    /// </summary>
    private Texture? _weatherShades;
    private IRenderTexture? _weatherShadesRenderTarget;
    private readonly List<DrawVertexUV2DColor> _weatherShadeVertices = new();

    private readonly Vector2[] _rainOrigins = new Vector2[3], _snowOrigins = new Vector2[3];
    private readonly DrawVertexUV2DColor[] _weatherVertices = new DrawVertexUV2DColor[4];

    private void InitWeather() {
        _weatherInstance = _protoManager.Index<ShaderPrototype>(OdShaderId.Weather).InstanceUnique();
        _cvars.OnValueChanged(OpenDreamCVars.WeatherFlashes, value => _weatherFlashes = value, true);
    }

    /// <summary>
    /// Has the noise and the clouds made. That takes long enough to be seen, so it isn't done while a frame waits for it.
    /// </summary>
    private void InitWeatherShapes() {
        _weatherShapesTask ??= Task.Run(() => {
            var clouds = new CloudShapes();
            return (WeatherNoise.MakePixels(), clouds, clouds.MakePixels());
        });
        if (!_weatherShapesTask.IsCompleted)
            return;

#pragma warning disable RA0004 // It's completed, so this doesn't wait
        (var noise, _cloudShapes, var cloudPixels) = _weatherShapesTask.Result;
#pragma warning restore RA0004
        _weatherNoiseTexture = CreateTexture("Weather Noise", WeatherNoise.Size, noise);
        _cloudShapesTexture = CreateTexture("Cloud Shapes", CloudShapes.Size, cloudPixels);
        return;

        OwnedTexture CreateTexture(string name, int width, Rgba32[] pixels) {
            var size = new Vector2i(width, width);
            var texture = _clyde.CreateBlankTexture<Rgba32>(size, name, new TextureLoadParameters {
                Srgb = false,
                SampleParameters = new TextureSampleParameters { Filter = true, WrapMode = TextureWrapMode.Repeat }
            });

            texture.SetSubImage(Vector2i.Zero, size, pixels);
            return texture;
        }
    }

    /// <summary>
    /// Finds the weather over the eye now
    /// </summary>
    /// <returns>Whether it's now another sky's</returns>
    private bool FindWeather(Vector2i eyeTile) {
        var last = _weatherSky;

        _weatherSky = -1;
        for (var i = _skies.Count - 1; i >= 0 && _weatherSky == -1; i--) {
            if (_skies[i].Sky.Contains(eyeTile))
                _weatherSky = i;
        }

        if (_weatherSky != -1) {
            var now = _gameTiming.CurTime;
            var weather = _skies[_weatherSky].Sky.Weather;

            _weather = weather.LookAt(now);
            _weatherDrift = weather.DriftAt(now);
            _lightning = weather.LightningBrightnessAt(now, _weatherFlashes);
            if (_cloudShapes == null)
                InitWeatherShapes();
        } else {
            _weather = default;
            _lightning = 0;
        }

        return _weatherSky != last;
    }

    /// <summary>
    /// Whether the clouds' shadows or the lightning on the lightmap look different from when it was last drawn
    /// </summary>
    private bool FindLightmapWeather() {
        // Nothing shows clouds while the sky gives no light
        var clouds = _anySkyLight && _cloudShapes != null ? MathF.Round(_weather.Clouds * 1000) / 1000 : 0;
        var drift = Vector2.Zero;
        if (clouds is > 0 and < 1) { // Nothing is seen to move when it's all cloud
            var steps = _weatherDrift * CloudPace / CloudStep;

            // They repeat, so this can be small enough for the shader to be exact with
            drift = new Vector2(MathF.Floor(steps.X), MathF.Floor(steps.Y)) * CloudStep;
            drift = new Vector2(drift.X % CloudShapes.Repeat, drift.Y % CloudShapes.Repeat);
        }

        var weather = (clouds, drift, _lightning);
        var changed = weather != _lightmapWeather;

        _lightmapWeather = weather;
        return changed;
    }

    /// <summary>
    /// Draws where the light of the weather's sky gets, for lightmap.swsl to know how much of the light clouds can take
    /// </summary>
    private void DrawUnderWeather(DrawingHandleWorld handle) {
        _underWeatherVertices.Clear();
        if (_weatherSky != -1) {
            Func<Vector2i, int, Vector3> underWeather = (tile, corner) =>
                _lightWalls.SmoothedAtCorner(_underWeather, tile, (corner & 1) * 2 - 1, (corner >> 1) * 2 - 1, isSky: true);

            for (var y = 0; y < _lightmapTiles.Y; y++) {
                for (var x = 0; x < _lightmapTiles.X; x++) {
                    if (!_lightWalls.IsOpaque(new(x + LightMargin, y + LightMargin)))
                        AddSmoothedLight(_underWeatherVertices, x, y, underWeather);
                }
            }
        }

        DrawLightVertices(handle, _underWeatherRenderTarget!, _underWeatherVertices);
    }

    /// <summary>
    /// Gives the shader that makes the lightmap the clouds and the lightning
    /// </summary>
    private void SetLightmapWeather() {
        var (clouds, drift, lightning) = _lightmapWeather;

        _lightmapInstance.SetParameter("cloudGrowths", clouds > 0 ? _cloudShapes!.GrowthsFor(clouds) : Vector2.Zero);
        _lightmapInstance.SetParameter("lightning", LightningColor * lightning);
        _lightmapInstance.SetParameter("mostShade", CloudShapes.MostShade(clouds));
        _lightmapInstance.SetParameter("thinning", CloudShapes.Thinning(clouds));
        _lightmapInstance.SetParameter("evenness", CloudShapes.Evenness(clouds));
        _lightmapInstance.SetParameter("drift", drift);
        _lightmapInstance.SetParameter("origin", (Vector2)_lightmapOrigin);
        _lightmapInstance.SetParameter("skyLight", _weatherSky != -1 ? Vector3.Max(_skies[_weatherSky].Light, Vector3.Zero) : Vector3.Zero);
        _lightmapInstance.SetParameter("underWeather", _underWeatherRenderTarget!.Texture);
        _lightmapInstance.SetParameter("cloudShapes", _cloudShapesTexture ?? Texture.White);
    }

    /// <summary>
    /// Works out which tiles have weather on them this frame, for <see cref="DrawWeather"/>
    /// </summary>
    /// <param name="isTileDrawn">Whether a tile is drawn, by its position on the map and on the lightmap</param>
    private void UpdateWeatherTiles(Func<Vector2i, int, int, bool> isTileDrawn) {
        if (!HasWeather)
            return;

        var size = _lightmapTiles;
        if (_weatherTilesTexture?.Size != size) {
            _weatherTilesTexture?.Dispose();
            _weatherTilesTexture = _clyde.CreateBlankTexture<Rgba32>(size, "Weather Tiles", new TextureLoadParameters {
                Srgb = false,
                SampleParameters = new TextureSampleParameters { Filter = true }
            });
            _weatherTiles = new Rgba32[size.X * size.Y];
            _lastWeatherTiles = new Rgba32[size.X * size.Y];
            _weatherTilesTexture.SetSubImage(Vector2i.Zero, size, _weatherTiles);
        }

        (_weatherTiles, _lastWeatherTiles) = (_lastWeatherTiles, _weatherTiles);
        var sky = _skies[_weatherSky].Sky;
        for (var y = 0; y < size.Y; y++) {
            for (var x = 0; x < size.X; x++) {
                var tile = _lightmapOrigin + new Vector2i(x, y);
                var exposed = _exposed[(y + LightMargin) * _lightWalls.Width + x + LightMargin] && sky.Contains(tile);

                // It doesn't show on walls and other buildings that are in the way
                var covered = !exposed && _lightWalls.IsOpaque(new(x + LightMargin, y + LightMargin));
                var drawn = !covered && isTileDrawn(tile, x, y);

                // Textures are measured from the top
                _weatherTiles[(size.Y - 1 - y) * size.X + x] = new(exposed ? byte.MaxValue : (byte)0, drawn ? byte.MaxValue : (byte)0, 0, 255);
            }
        }

        if (!_weatherTiles.AsSpan().SequenceEqual(_lastWeatherTiles))
            _weatherTilesTexture.SetSubImage(Vector2i.Zero, size, _weatherTiles);
    }

    /// <summary>
    /// Draws which parts of the ground line-of-sight shadows hide in the 3D view, for the weather not to show there. In 2D
    /// they hide it with everything else.
    /// </summary>
    private void DrawWeatherShades(DrawingHandleWorld handle) {
        _weatherShades = null;
        var sight = View3D.Sight;
        if (!HasWeather || !View3D.IsActive || !sight.IsActive || sight.SeesTurfs || sight.Lines.Shades.Count == 0)
            return;

        var size = _lightmapTiles * IconSize;
        if (_weatherShadesRenderTarget?.Size != size) {
            _weatherShadesRenderTarget?.Dispose();
            _weatherShadesRenderTarget = _clyde.CreateRenderTarget(size, new(RenderTargetColorFormat.Rgba8),
                new TextureSampleParameters { Filter = true }, "Weather Shades");
        }

        // Tiles are drawn around whole coordinates, so a tile's corner is half a tile from them
        var origin = sight.Origin - _lightmapOrigin + new Vector2(0.5f);
        _weatherShadeVertices.Clear();
        foreach (var shade in sight.Lines.Shades) {
            var outline = sight.Lines.Outline(shade);
            for (var i = 1; i + 1 < outline.Count; i++) {
                AddPoint(outline[0]);
                AddPoint(outline[i]);
                AddPoint(outline[i + 1]);
            }
        }

        handle.RenderInRenderTarget(_weatherShadesRenderTarget, () => {
            handle.UseShader(null);
            handle.SetTransform(Matrix3x2.CreateScale(IconSize) * CreateRenderTargetFlipMatrix(size, Vector2.Zero));
            handle.DrawPrimitives(DrawPrimitiveTopology.TriangleList, Texture.White, CollectionsMarshal.AsSpan(_weatherShadeVertices));
        }, Color.Black);
        _weatherShades = _weatherShadesRenderTarget.Texture;
        return;

        void AddPoint(SightLines.ShadePoint point) {
            _weatherShadeVertices.Add(new(origin + point.Position, new Vector2(0.5f), Color.White.WithAlpha(point.Alpha)));
        }
    }

    private bool HasWeather => _lightmapActive && _weather.Falls && _weatherNoiseTexture != null;

    /// <summary>
    /// The plane rain and snow are drawn just below, or null if they go above all of them. That's the one with the lighting,
    /// also while DM code has it do something else than multiply: night vision must not take the weather away.
    /// </summary>
    private DreamPlane? FindPlaneAboveWeather() {
        var lighting = _lightmapPlane;
        if (lighting == int.MaxValue)
            lighting = FindLightingPlane(_clientMobSystem.Mob).Plane;

        // The 3D view goes below the lighting too, or on top of everything if there's none
        if (View3D.IsActive && View3D.World.InsertBefore > lighting)
            lighting = View3D.World.InsertBefore;

        DreamPlane? found = null;
        var lowest = int.MaxValue;
        foreach (var (index, plane) in Planes) {
            if (index >= lighting && index < lowest)
                (found, lowest) = (plane, index);
        }

        return found;
    }

    /// <summary>
    /// Draws the rain and snow onto the current render target
    /// </summary>
    /// <param name="handle">Draws onto the render target</param>
    /// <param name="worldAABB">The part of the map the 2D view shows</param>
    /// <param name="targetSize">The render target's size</param>
    private void DrawWeather(DrawingHandleWorld handle, Box2 worldAABB, Vector2i targetSize) {
        using var _ = _prof.Group("weather");

        var camera = View3D.IsActive ? View3D.GroundCamera : new(worldAABB.Center + (_secondaryMap != null ? _visTurfOffset : Vector2.Zero), new(0, 1), new(0, 1), 1000);
        var right = new Vector2(camera.Forward.Y, -camera.Forward.X);

        // Not the game's time, which is off by a frame now and then to keep up with the server. That shows on something this fast.
        var time = _gameTiming.RealTime.TotalSeconds;

        // Where the middle of the view is on the layers, and which way the wind blows, as seen on the screen
        var middle = new Vector2(Vector2.Dot(camera.Target, right), Vector2.Dot(camera.Target, camera.Forward) * camera.Tilt.Y);
        var drift = new Vector2(Vector2.Dot(_weatherDrift, right), Vector2.Dot(_weatherDrift, camera.Forward) * camera.Tilt.Y);
        var wind = new Vector2(Vector2.Dot(_weather.Wind, right), Vector2.Dot(_weather.Wind, camera.Forward) * camera.Tilt.Y);

        for (var i = 0; i < RainLayers.Length; i++) {
            var (speed, cell, parallax) = RainLayers[i];
            _rainOrigins[i] = new(
                Wrap(middle.X * parallax / cell.X, WeatherNoise.Size),
                Wrap((middle.Y * parallax + speed * time) / cell.Y, WeatherNoise.Size));
        }

        for (var i = 0; i < SnowLayers.Length; i++) {
            var (speed, cell, parallax, blown) = SnowLayers[i];
            _snowOrigins[i] = new(
                Wrap((middle.X * parallax - drift.X * blown) / cell, WeatherNoise.Size),
                Wrap((middle.Y * parallax - drift.Y * blown + speed * time) / cell, WeatherNoise.Size));
        }

        _weatherInstance.SetParameter("noise", _weatherNoiseTexture!);
        _weatherInstance.SetParameter("tiles", _weatherTilesTexture!);
        _weatherInstance.SetParameter("tilesOrigin", (Vector2)_lightmapOrigin);
        _weatherInstance.SetParameter("tilesSize", (Vector2)_lightmapTiles);
        _weatherInstance.SetParameter("target", camera.Target);
        _weatherInstance.SetParameter("forward", camera.Forward);
        _weatherInstance.SetParameter("tilt", camera.Tilt);
        _weatherInstance.SetParameter("distance", camera.Distance);
        _weatherInstance.SetParameter("rain", _weather.Rain);
        _weatherInstance.SetParameter("snow", _weather.Snow);
        _weatherInstance.SetParameter("drift", _weatherDrift);
        _weatherInstance.SetParameter("rainSlant", Math.Clamp(wind.X / 16, -0.8f, 0.8f));
        _weatherInstance.SetParameter("snowStretch", Math.Min(Math.Abs(wind.X) * 0.35f, 4));
        _weatherInstance.SetParameter("splashTime", Wrap(time * 1.9, WeatherNoise.Size));
        _weatherInstance.SetParameter("swayTime", Wrap(time, Math.Tau));
        _weatherInstance.SetParameter("shades", _weatherShades ?? Texture.Black);
        var clientColor = _hasClientColor ? _clientColorMatrix!.Matrix : ColorMatrix.Identity;
        _weatherInstance.SetParameter("colorMatrix", clientColor.GetMatrix4());
        _weatherInstance.SetParameter("offsetVector", clientColor.GetOffsetVector());
        _weatherInstance.SetParameter("rainOrigins", _rainOrigins);
        _weatherInstance.SetParameter("snowOrigins", _snowOrigins);

        var half = worldAABB.Size / 2;
        for (var i = 0; i < 4; i++) {
            var corner = new Vector2(i is 1 or 2 ? 1 : 0, i >= 2 ? 1 : 0);

            _weatherVertices[i] = new(corner * targetSize, (corner * 2 - Vector2.One) * half, Color.White);
        }

        handle.UseShader(_weatherInstance);
        handle.SetTransform(CreateRenderTargetFlipMatrix(targetSize, Vector2.Zero));
        handle.DrawPrimitives(DrawPrimitiveTopology.TriangleFan, Texture.White, _weatherVertices);
        handle.UseShader(null);
        return;

        // Small enough for the shader to be exact with
        static float Wrap(double value, double size) => (float)(value - Math.Floor(value / size) * size);
    }

    /// <summary>
    /// What the 3D view's camera looks at, for drawing something that covers the ground
    /// </summary>
    /// <param name="Target">The point of the ground in the middle of the view</param>
    /// <param name="Forward">The way the camera looks, on the ground</param>
    /// <param name="Tilt">The sine and cosine of how far it's tilted up from looking straight down</param>
    /// <param name="Distance">How far it is from what it looks at, in tiles</param>
    public readonly record struct GroundCamera(Vector2 Target, Vector2 Forward, Vector2 Tilt, float Distance);
}
