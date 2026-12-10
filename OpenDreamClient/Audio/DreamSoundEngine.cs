using OpenDreamClient.Resources;
using OpenDreamClient.Resources.ResourceTypes;
using OpenDreamShared.Network.Messages;
using Robust.Client.Audio;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Network;

namespace OpenDreamClient.Audio;

public sealed partial class DreamSoundEngine : IDreamSoundEngine {
    private const int SoundChannelLimit = 1024;

    [Dependency] private IDreamResourceManager _resourceManager = default!;
    [Dependency] private ILogManager _logManager = default!;
    [Dependency] private INetManager _netManager = default!;
    [Dependency] private IEntitySystemManager _entitySystemManager = default!;
    [Dependency] private IEntityManager _entityManager = default!;
    [Dependency] private IAudioManager _audioManager = default!;
    [Dependency] private IEyeManager _eyeManager = default!;
    private AudioSystem? _audioSystem;
    private TransformSystem? _transformSystem;

    private ISawmill _sawmill = default!;

    private readonly DreamSoundChannel?[] _channels = new DreamSoundChannel[SoundChannelLimit];

    public void Initialize() {
        _sawmill = _logManager.GetSawmill("opendream.audio");

        _netManager.RegisterNetMessage<MsgSound>(RxSound);
        _netManager.RegisterNetMessage<MsgSoundQuery>(RxSoundQuery);
        _netManager.RegisterNetMessage<MsgSoundQueryResponse>();

        _netManager.Disconnect += DisconnectedFromServer;
    }

    public void PlaySound(SoundData soundData, SoundPosition? position, MsgSound.FormatType format, ResourceSound sound) {
        if (_audioSystem == null)
            _entitySystemManager.Resolve(ref _audioSystem);

        var channel = (int)soundData.Channel;

        if (channel == 0) {
            //First available channel
            for (int i = 0; i < _channels.Length; i++) {
                //if it's null, deleted, or queued for deletion, it's free
                if (_channels[i] == null || _entityManager.Deleted(_channels[i]!.Source.Entity) || _entityManager.IsQueuedForDeletion(_channels[i]!.Source.Entity) ) {
                    channel = i + 1;
                    break;
                }
            }

            if (channel == 0) {
                _sawmill.Error("Failed to find a free audio channel to play a sound on");
                return;
            }
        }

        StopChannel(channel);

        var stream = sound.GetStream(format, _audioManager);
        if (stream == null) {
            _sawmill.Error($"Failed to load audio ${sound}");
            return;
        }

        var gain = soundData.Volume / 100f; // DM volume is 0-100
        var sourcePosition = Vector2.Zero;
        if (position != null)
            (gain, sourcePosition) = Locate(position.Value, gain);

        var audioParams = AudioParams.Default.WithVolume(SharedAudioSystem.GainToVolume(gain))
            .WithPlayOffset(soundData.Offset)
            .WithLoop(soundData.Repeat != 0);
        if (position != null) // Distance is handled by Locate(), the way BYOND does it, and not by OpenAL
            audioParams = audioParams.WithRolloffFactor(0f);

        // A global source is relative to the listener, like BYOND's 3D coordinates
        var source = _audioSystem.PlayGlobal(stream, null, audioParams);
        if (source == null) {
            _sawmill.Error($"Failed to play audio ${sound}");
            return;
        }

        // OpenAL only places mono sounds. A stereo one only gets quieter with distance.
        var mono = stream.ChannelCount == 1;
        if (position != null && mono)
            source.Value.Component.Position = sourcePosition;

        _channels[channel - 1] = new DreamSoundChannel(_audioSystem, source.Value, soundData, position, mono);
    }

    /// <summary>
    /// Moves the sounds that follow an atom, as it or the player's view moves
    /// </summary>
    public void FrameUpdate() {
        if (_audioSystem == null)
            return;

        foreach (var channel in _channels) {
            if (channel?.Position is not { } position || (position.AtomEntity == null && position.AtomTurf == null))
                continue;
            if (_entityManager.Deleted(channel.Source.Entity))
                continue;

            var (gain, sourcePosition) = Locate(position, channel.Volume);
            if (channel.Mono)
                channel.Source.Component.Position = sourcePosition;
            _audioSystem.SetGain(channel.Source.Entity, gain, channel.Source.Component);
        }
    }

    /// <summary>
    /// How loud a 3D sound is, and where its audio source goes relative to the listener
    /// </summary>
    /// <param name="position">The sound's x, y, z, falloff, atom and transform</param>
    /// <param name="volume">The sound's volume, from 0 to 1</param>
    private (float Gain, Vector2 SourcePosition) Locate(SoundPosition position, float volume) {
        Vector2? atomOffset = null;
        if (position.AtomEntity != null || position.AtomTurf != null) {
            // BYOND only plays a sound that follows an atom while the atom is in view
            if (!TryGetAtomOffset(position, out var offset))
                return (0f, Vector2.Zero);

            atomOffset = offset;
        }

        var soundPosition = SoundPositioning.GetPosition(position, atomOffset);
        var attenuation = SoundPositioning.GetAttenuation(soundPosition.Length(), position.Falloff);

        return (volume * attenuation, SoundPositioning.GetSourcePosition(soundPosition));
    }

    /// <summary>
    /// Where a sound's atom is from the center of the player's view, in tiles
    /// </summary>
    private bool TryGetAtomOffset(SoundPosition position, out Vector2 offset) {
        offset = default;

        var eye = _eyeManager.CurrentEye.Position;
        MapCoordinates atom;
        if (position.AtomEntity is { } netEntity) {
            if (!_entityManager.TryGetEntity(netEntity, out var entity) || _entityManager.Deleted(entity))
                return false;

            _entitySystemManager.Resolve(ref _transformSystem);
            atom = _transformSystem.GetMapCoordinates(entity.Value);
        } else {
            var turf = position.AtomTurf!.Value;

            atom = new MapCoordinates(turf.X, turf.Y, new MapId(turf.Z));
        }

        if (atom.MapId == MapId.Nullspace || atom.MapId != eye.MapId)
            return false;

        offset = atom.Position - eye.Position;
        return true;
    }

    public void StopChannel(int channel) {
        ref DreamSoundChannel? ch = ref _channels[channel - 1];

        ch?.Stop();
        // This will null the corresponding index in the array.
        ch = null;
    }

    public void StopAllChannels() {
        for (int i = 0; i < SoundChannelLimit; i++) {
            StopChannel(i + 1);
        }
    }

    private void RxSound(MsgSound msg) {
        if (msg.ResourceId.HasValue) {
            _resourceManager.LoadResourceAsync<ResourceSound>(msg.ResourceId.Value,
                sound => PlaySound(msg.SoundData, msg.Position, msg.Format!.Value, sound));
        } else {
            StopChannel(msg.SoundData.Channel);
        }
    }

    private void RxSoundQuery(MsgSoundQuery soundQuery) {
        var response = new MsgSoundQueryResponse {
            PromptId = soundQuery.PromptId,
            Sounds = GetSoundQuery()
        };
        _netManager.ClientSendMessage(response);
    }

    public List<SoundData> GetSoundQuery() {
        List<SoundData> result = new List<SoundData>();
        foreach (var channel in _channels) {
            if(channel is null) continue;
            result.Add(channel.SoundData);
        }

        return result;
    }

    private void DisconnectedFromServer(object? sender, NetDisconnectedArgs e) {
        StopAllChannels();
    }
}
