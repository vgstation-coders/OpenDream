using System;
using System.Numerics;
using NUnit.Framework;
using OpenDreamShared.Rendering;

namespace Content.Tests;

/// <summary>
/// The weather made with opendream_weather() and opendream_lightning(), as clients work it out
/// </summary>
[TestFixture]
public sealed class DreamWeatherTests {
    private static readonly WeatherLook Calm = new(0, 0, 0.2f, new(1, 0));
    private static readonly WeatherLook Storm = new(1, 0, 1, new(4, 2));

    /// <summary>Calm until 10 seconds, and a storm from 20</summary>
    private static readonly DreamWeather Weather = new(Calm, Storm, TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(20),
        new(5, 5), TimeSpan.FromSeconds(30), 1);

    [Test]
    public void FadesFromOneLookToTheOther() {
        Assert.Multiple(() => {
            Assert.That(Weather.LookAt(TimeSpan.FromSeconds(5)), Is.EqualTo(Calm));
            Assert.That(Weather.LookAt(TimeSpan.FromSeconds(15)), Is.EqualTo(new WeatherLook(0.5f, 0, 0.6f, new(2.5f, 1))));
            Assert.That(Weather.LookAt(TimeSpan.FromSeconds(20)), Is.EqualTo(Storm));
        });
    }

    [Test]
    public void CloudsGoAsFarAsTheWindBlows() {
        Assert.Multiple(() => {
            Assert.That(Weather.DriftAt(TimeSpan.FromSeconds(10)), Is.EqualTo(new Vector2(5, 5)));

            // 5 seconds with an average wind of (1.75, 0.5), then 5 with one of (3.25, 1.5), then 2 with the storm's
            Assert.That(Weather.DriftAt(TimeSpan.FromSeconds(15)), Is.EqualTo(new Vector2(13.75f, 7.5f)));
            Assert.That(Weather.DriftAt(TimeSpan.FromSeconds(20)), Is.EqualTo(new Vector2(30, 15)));
            Assert.That(Weather.DriftAt(TimeSpan.FromSeconds(22)), Is.EqualTo(new Vector2(38, 19)));
        });
    }

    [Test]
    public void LightningIsShort() {
        Assert.Multiple(() => {
            Assert.That(Weather.LightningBrightnessAt(TimeSpan.FromSeconds(29.9), flashes: true), Is.Zero);
            Assert.That(Weather.LightningBrightnessAt(TimeSpan.FromSeconds(30), flashes: true), Is.EqualTo(1));
            Assert.That(Weather.LightningBrightnessAt(TimeSpan.FromSeconds(31), flashes: true), Is.Zero);
        });
    }

    [Test]
    public void LightningWithoutFlashesIsAGlow() {
        Assert.Multiple(() => {
            Assert.That(Weather.LightningBrightnessAt(TimeSpan.FromSeconds(30), flashes: false), Is.Zero, "It doesn't start at once");
            Assert.That(Weather.LightningBrightnessAt(TimeSpan.FromSeconds(30.75), flashes: false), Is.EqualTo(0.25f).Within(1e-4f));
            Assert.That(Weather.LightningBrightnessAt(TimeSpan.FromSeconds(32), flashes: false), Is.Zero);
        });
    }
}
