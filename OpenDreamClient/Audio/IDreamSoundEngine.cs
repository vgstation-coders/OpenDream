using OpenDreamClient.Resources.ResourceTypes;
using OpenDreamShared.Network.Messages;

namespace OpenDreamClient.Audio;

public interface IDreamSoundEngine {
    void Initialize();
    void PlaySound(SoundData soundData, SoundPosition? position, MsgSound.FormatType format, ResourceSound sound);
    void StopChannel(int channel);
    void StopAllChannels();

    /// <summary>
    /// Moves the sounds that follow an atom
    /// </summary>
    void FrameUpdate();

    List<SoundData>? GetSoundQuery();
}
