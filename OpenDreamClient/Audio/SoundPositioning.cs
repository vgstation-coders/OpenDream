using OpenDreamShared.Network.Messages;

namespace OpenDreamClient.Audio;

/// <summary>
/// Works out BYOND's 3D sound for RobustToolbox's audio sources
/// </summary>
public static class SoundPositioning {
    /// <summary>
    /// Where a sound is, in BYOND's 3D coordinates: x to the right of the player, y above their head, z ahead of them
    /// </summary>
    /// <param name="sound">The sound's x, y, z, atom and transform</param>
    /// <param name="atomOffset">Where the sound's atom is from the center of the player's view, in tiles, if it has one</param>
    public static Vector3 GetPosition(in SoundPosition sound, Vector2? atomOffset) {
        var position = sound.Offset;

        if (atomOffset is { } offset)
            position += offset.X * sound.TransformX + offset.Y * sound.TransformY + sound.TransformOffset;

        return position;
    }

    /// <summary>
    /// How loud a sound is at this distance, from 0 to 1. Like BYOND's client (FMOD's default inverse rolloff), it stays at
    /// full volume out to its falloff, and from there its amplitude halves each time the distance doubles.
    /// </summary>
    public static float GetAttenuation(float distance, float falloff) {
        if (distance <= falloff)
            return 1f;

        return MathF.Max(falloff, 0f) / distance;
    }

    /// <summary>
    /// Where to put an audio source, relative to the listener, so it pans the way the 3D position would.
    /// RobustToolbox's sources only have two dimensions: X is to the right, and Y carries the rest of the distance
    /// (ahead or behind, and above), which doesn't change the panning.
    /// </summary>
    public static Vector2 GetSourcePosition(Vector3 position) {
        var rest = MathF.Sqrt(position.Y * position.Y + position.Z * position.Z);

        return new Vector2(position.X, position.Z < 0f ? -rest : rest);
    }
}
