using System;
using System.Linq;
using System.Numerics;
using NUnit.Framework;
using OpenDreamClient.Interface;
using OpenDreamClient.Rendering.Particles;
using OpenDreamShared.Dream;
using OpenDreamShared.Rendering;
using Robust.Shared.IoC;
using Robust.Shared.Maths;
using Robust.Shared.Random;
using Robust.UnitTesting;

namespace Content.Tests;

/// <summary>
/// How particles move and look with age, compared with pictures of BYOND 516.1689
/// </summary>
[TestFixture]
public sealed class ParticleSystemTests : ContentUnitTest {
    public override UnitTestProject Project => UnitTestProject.Client;

    protected override void OverrideIoC() {
        base.OverrideIoC();

        // The real one needs a running client
        IoCManager.Register<IDreamInterfaceManager, DummyDreamInterfaceManager>(overwrite: true);
    }

    private const float Age = 0.06f; // In ticks, of the newest particle. In BYOND's picture they're between 0.04 and 0.1 past a tick.

    /// <param name="velocity">velocity</param>
    /// <param name="gravity">gravity</param>
    /// <param name="drift">drift</param>
    /// <param name="friction">friction</param>
    /// <param name="expected">How far to the right BYOND's particles got at a client.fps of 60, one for each tick of age</param>
    [TestCase(5, 1.5f, 0, 0, new[] { 0, 6, 13, 22, 32, 44, 58, 73, 89, 107, 127, 148, 171, 195, 220 }, TestName = "Gravity")]
    [TestCase(10, 0, 0.1f, 0, new[] { 0, 11, 21, 31, 42, 53, 65, 77, 90, 104, 119, 135, 152, 170, 190 }, TestName = "Drift")]
    [TestCase(80, 0, 0, 0.1f, new[] { 4, 78, 144, 205, 259, 308, 352, 392, 428, 460, 488, 514, 538, 559, 578 }, TestName = "Friction")]
    [TestCase(10, 1, 0.2f, 0.1f, new[] { 0, 10, 20, 31, 42, 53, 65, 78, 91, 105, 120, 135, 152, 168, 186 }, TestName = "All of them")]
    public void MovesAsInByond(float velocity, float gravity, float drift, float friction, int[] expected) {
        var drawn = Run(expected.Length, new() {
            Width = 2000,
            Height = 32,
            Count = 100,
            Spawning = 1,
            SpawnVelocity = Constant(velocity),
            Gravity = new(gravity, 0, 0),
            Drift = Constant(drift),
            Friction = new GeneratorNum(friction)
        });

        Assert.That(drawn, Has.Length.EqualTo(expected.Length));
        for (var i = 0; i < expected.Length; i++) {
            var position = drawn[^(i + 1)].Transform.Translation; // The last drawn is the newest
            Assert.That(position.X - 1000, Is.EqualTo(expected[i]).Within(2.5f), $"After {i} ticks");
            Assert.That(position.Y, Is.EqualTo(16));
        }
    }

    /// <summary>
    /// In BYOND this friction slows them to the right as well, though it's only for up and down
    /// </summary>
    [Test]
    public void FrictionIsTheSameInEveryDirection() {
        var drawn = Run(24, new() {
            Width = 2000,
            Height = 32,
            Count = 100,
            Spawning = 1,
            SpawnVelocity = Constant(26),
            Friction = new GeneratorVector3(new(0, 0.3f, 0))
        });

        Assert.That(drawn[0].Transform.Translation.X - 1000, Is.EqualTo(69).Within(2f));
    }

    /// <summary>
    /// How far random drift scatters them, which was measured from 13 pictures of BYOND at a client.fps of 60
    /// </summary>
    [Test]
    public void ScattersAsInByond() {
        const int ticks = 20;
        var drawn = Run(ticks, new() {
            Width = 2000,
            Height = 2000,
            Count = 100000,
            Spawning = 500,
            Drift = new GeneratorVector3(new(0, -0.04f, 0), new(0, 0.04f, 0), GeneratorDistribution.Uniform)
        });

        var oldest = drawn.Take(500).ToArray(); // As old as the first
        var scatter = Math.Sqrt(oldest.Average(particle => Math.Pow(particle.Transform.Translation.Y - 1000, 2)));
        Assert.That(oldest.Average(particle => particle.Transform.Translation.Y - 1000), Is.EqualTo(0).Within(1.5f));
        Assert.That(scatter, Is.EqualTo(5.4).Within(0.9)); // 9 with a new number each tick
    }

    [Test]
    public void ChangesColorWithAge() {
        var drawn = Run(20, new() {
            Width = 32,
            Height = 32,
            Count = 100,
            Spawning = 1,
            Lifespan = new GeneratorNum(20),
            FadeIn = new GeneratorNum(4),
            FadeOut = new GeneratorNum(8),
            Gradient = [new(0, Color.Red), new(1, Color.Blue)],
            ColorNumber = new GeneratorNum(0),
            ColorChange = new GeneratorNum(0.1f)
        });

        for (var i = 0; i < drawn.Length; i++) {
            var age = i + Age;
            var blue = Math.Min(age * 0.1f, 1);
            var alpha = Math.Min(age / 4, 1) * Math.Min((20 - age) / 8, 1);

            var color = drawn[^(i + 1)].Color;
            Assert.That(color.B, Is.EqualTo(blue).Within(0.01f));
            Assert.That(color.R, Is.EqualTo(1 - blue).Within(0.01f));
            Assert.That(color.A, Is.EqualTo(alpha).Within(0.01f));
        }
    }

    [Test]
    public void StopsAtCount() {
        // The sixth is due as the first is still there, so it's left out
        var drawn = Run(7, new() { Width = 32, Height = 32, Count = 5, Spawning = 1, Lifespan = new GeneratorNum(5) });

        Assert.That(drawn, Has.Length.EqualTo(4));
    }

    [Test]
    public void CountCanBeInfinite() {
        var drawn = Run(7, new() { Width = 32, Height = 32, Count = int.MaxValue, Spawning = 1 });

        Assert.That(drawn, Has.Length.EqualTo(7));
    }

    /// <summary>
    /// Runs particles at 60 frames per second until the newest is of BYOND's <see cref="Age"/>
    /// </summary>
    private static ParticleSystem.DrawnParticle[] Run(int ticks, DreamParticlesComponent.ParticleData data) {
        var system = new ParticleSystem(null!, new RobustRandom(), TimeSpan.Zero);
        system.SetData(data);

        var end = TimeSpan.FromSeconds((ticks + Age) * 0.1);
        for (var time = TimeSpan.Zero; time < end; time += TimeSpan.FromSeconds(1 / 60.0))
            system.Update(time, out _);
        system.Update(end, out _);

        return system.Drawn.ToArray();
    }

    private static GeneratorVector3 Constant(float x) => new(new Vector3(x, 0, 0));
}
