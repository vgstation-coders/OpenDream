using System;
using System.Numerics;
using NUnit.Framework;
using OpenDreamClient.Audio;
using OpenDreamShared.Network.Messages;

namespace Content.Tests;

/// <summary>
/// Where 3D sounds are heard from, and how loud
/// </summary>
[TestFixture]
public sealed class SoundPositioningTests {
    private const float Tolerance = 0.0001f;

    [Test]
    public void SoundOnThePlayersTileIsAtFullVolume() {
        // vgstation13's playsound() puts every sound one tile above the player, with a falloff of 1
        var position = SoundPositioning.GetPosition(new SoundPosition { Offset = new(0, 1, 0) }, null);

        Assert.That(SoundPositioning.GetAttenuation(position.Length(), 1f), Is.EqualTo(1f));
        Assert.That(SoundPositioning.GetSourcePosition(position).X, Is.EqualTo(0f));
    }

    [Test]
    public void FarSoundIsQuieterAndToItsSide() {
        // A sound 7 tiles to the east, at the edge of vgstation13's view
        var position = SoundPositioning.GetPosition(new SoundPosition { Offset = new(7, 1, 0) }, null);
        var source = SoundPositioning.GetSourcePosition(position);

        Assert.That(SoundPositioning.GetAttenuation(position.Length(), 1f), Is.EqualTo(1f / MathF.Sqrt(50f)).Within(Tolerance));
        Assert.That(source.X, Is.EqualTo(7f));
        Assert.That(source.Length(), Is.EqualTo(position.Length()).Within(Tolerance));
    }

    [Test]
    public void SoundToTheWestIsOnTheLeft() {
        var position = SoundPositioning.GetPosition(new SoundPosition { Offset = new(-3, 1, 2) }, null);

        Assert.That(SoundPositioning.GetSourcePosition(position).X, Is.EqualTo(-3f));
    }

    [Test]
    public void SoundWithinItsFalloffIsAtFullVolume() {
        Assert.That(SoundPositioning.GetAttenuation(4.9f, 5f), Is.EqualTo(1f));
        Assert.That(SoundPositioning.GetAttenuation(5f, 5f), Is.EqualTo(1f));
    }

    [Test]
    public void VolumeHalvesEachTimeTheDistancePastTheFalloffDoubles() {
        Assert.That(SoundPositioning.GetAttenuation(4f, 2f), Is.EqualTo(0.5f).Within(Tolerance));
        Assert.That(SoundPositioning.GetAttenuation(8f, 2f), Is.EqualTo(0.25f).Within(Tolerance));
    }

    [Test]
    public void AtomIsAddedThroughTheDefaultTransform() {
        // BYOND's default transform, list(1,0,0, 0,1,0, 0,0,0), puts an atom to the north above the player's head
        var sound = new SoundPosition { Offset = new(0, 0, 1) };
        var position = SoundPositioning.GetPosition(sound, new Vector2(3, 4));

        Assert.That(position, Is.EqualTo(new Vector3(3, 4, 1)));
    }

    [Test]
    public void TransformCanPutAnAtomToTheNorthAheadOfThePlayer() {
        // list(1,0,0, 0,0,1)
        var sound = new SoundPosition {
            TransformX = new(1, 0, 0),
            TransformY = new(0, 0, 1)
        };
        var position = SoundPositioning.GetPosition(sound, new Vector2(-2, 5));

        Assert.That(position, Is.EqualTo(new Vector3(-2, 0, 5)));
    }

    [Test]
    public void TransformOffsetIsAddedToAnAtom() {
        // list(2,0,0, 0,2,0, 1,0,3)
        var sound = new SoundPosition {
            TransformX = new(2, 0, 0),
            TransformY = new(0, 2, 0),
            TransformOffset = new(1, 0, 3)
        };
        var position = SoundPositioning.GetPosition(sound, new Vector2(1, 1));

        Assert.That(position, Is.EqualTo(new Vector3(3, 2, 3)));
    }

    [Test]
    public void TransformIsIgnoredWithoutAnAtom() {
        var sound = new SoundPosition {
            Offset = new(1, 2, 3),
            TransformOffset = new(10, 10, 10)
        };

        Assert.That(SoundPositioning.GetPosition(sound, null), Is.EqualTo(new Vector3(1, 2, 3)));
    }

    [Test]
    public void SourceKeepsTheDistanceAheadAndBehind() {
        Assert.That(SoundPositioning.GetSourcePosition(new Vector3(3, 0, 4)), Is.EqualTo(new Vector2(3, 4)));
        Assert.That(SoundPositioning.GetSourcePosition(new Vector3(3, 0, -4)), Is.EqualTo(new Vector2(3, -4)));
        Assert.That(SoundPositioning.GetSourcePosition(new Vector3(0, 3, 4)), Is.EqualTo(new Vector2(0, 5)));
    }
}
