using OpenDreamClient.Audio;
using OpenDreamClient.Interface;
using OpenDreamClient.Interface.PlayerMacros;
using OpenDreamClient.Rendering;
using OpenDreamClient.Rendering.Particles;
using OpenDreamClient.Rendering.View3D;
using OpenDreamClient.Replays;
using OpenDreamClient.Resources;
using OpenDreamClient.States;

namespace OpenDreamClient;

public static class ClientContentIoC {
    public static void Register() {
        IoCManager.Register<IDreamInterfaceManager, DreamInterfaceManager>();
        IoCManager.Register<IDreamResourceManager, DreamResourceManager>();
        IoCManager.Register<DreamUserInterfaceStateManager>();
        IoCManager.Register<IDreamSoundEngine, DreamSoundEngine>();
        IoCManager.Register<ParticlesManager>(); //TODO remove when particles RT PR is merged
        IoCManager.Register<DreamReplayManager>();
        IoCManager.Register<TextureMasks>();
        IoCManager.Register<FileUploadManager>();
        IoCManager.Register<MainWindowFocus>();
        IoCManager.Register<PlayerMacroManager>();
        IoCManager.Register<ClientView3DRulesManager>();
    }
}
