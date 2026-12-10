using OpenDreamShared.Network.Messages;
using Robust.Client.Audio;
using Robust.Shared.Audio.Components;

namespace OpenDreamClient.Audio;

public sealed class DreamSoundChannel(AudioSystem audioSystem, (EntityUid Entity, AudioComponent Component) source, SoundData soundData, SoundPosition? position, bool mono) {
    public readonly (EntityUid Entity, AudioComponent Component) Source = source;
    private SoundData _soundData = soundData;

    /// <summary>
    /// Where the sound comes from, if it's a 3D sound
    /// </summary>
    public readonly SoundPosition? Position = position;

    /// <summary>
    /// Whether the sound is mono. OpenAL can only place mono sounds to the left or right.
    /// </summary>
    public readonly bool Mono = mono;

    /// <summary>
    /// The sound's volume before it's turned down for distance, from 0 to 1
    /// </summary>
    public float Volume => _soundData.Volume / 100f;

    public SoundData SoundData {
        get {
            _soundData.Offset = Source.Component.PlaybackPosition;
            _soundData.Length = (float)audioSystem.GetAudioLength(Source.Component.FileName).TotalSeconds;
            return _soundData;
        }
    }

    public void Stop() {
        audioSystem.Stop(Source.Entity, Source.Component);
    }
}
