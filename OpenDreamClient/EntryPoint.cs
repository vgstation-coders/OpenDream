using System.Globalization;
using OpenDreamClient.Audio;
using OpenDreamClient.Interface;
using OpenDreamClient.Interface.Controls;
using OpenDreamClient.Rendering;
using OpenDreamClient.Rendering.View3D;
using OpenDreamClient.Replays;
using OpenDreamClient.Resources;
using OpenDreamClient.States;
using OpenDreamShared;
using OpenDreamShared.Network.Messages;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.WebView;
using Robust.Shared;
using Robust.Shared.Configuration;
using Robust.Shared.ContentPack;
using Robust.Shared.Network;
using Robust.Shared.Timing;

namespace OpenDreamClient;

public sealed partial class EntryPoint : GameClient {
    [Dependency] private IDreamInterfaceManager _dreamInterface = default!;
    [Dependency] private IDreamResourceManager _dreamResource = default!;
    [Dependency] private ILightManager _lightManager = default!;
    [Dependency] private IConfigurationManager _configurationManager = default!;
    [Dependency] private IClientNetManager _netManager = default!;
    [Dependency] private IEntitySystemManager _entitySystemManager = default!;
    [Dependency] private DreamReplayManager _replayManager = default!;
    [Dependency] private IDreamSoundEngine _soundEngine = default!;

    private DreamUserInterfaceStateManager _uiStateManager = default!;
    private readonly StateApplyTiming _stateApplyTiming = new();
    private readonly SettingsSaver _settingsSaver = new();

    private const string IEUserAgent =
        "Mozilla/4.0 (compatible; MSIE 7.0; Windows NT 6.2; WOW64; Trident/7.0; .NET4.0C; .NET4.0E; .NET CLR 2.0.50727; .NET CLR 3.0.30729; .NET CLR 3.5.30729)";

    public override void PreInit() {
        var config = IoCManager.Resolve<IConfigurationManager>();

        // We share settings with other RT games, such as SS14.
        // SS14 supports fullscreen, but it breaks us horribly. This disables fullscreen if it's already set.
        // Saving our settings would take it from the other games too, so the next game to start puts it back.
        if (config.GetCVar(CVars.DisplayWindowMode) != 0) {
            config.MarkForRollback(CVars.DisplayWindowMode);
            config.SetCVar(CVars.DisplayWindowMode, 0);
        }

        config.SetCVar(CVars.RenderTileEdges, false);

        if (config.GetCVar(OpenDreamCVars.SpoofIEUserAgent)) {
            config.OverrideDefault(WCVars.WebUserAgentOverride, IEUserAgent);
        }
    }

    public override void Init() {
        IComponentFactory componentFactory = IoCManager.Resolve<IComponentFactory>();
        componentFactory.DoAutoRegistrations();

        ClientContentIoC.Register();

        // This needs to happen after all IoC registrations, but before IoC.BuildGraph();
        foreach (var callback in TestingCallbacks) {
            var cast = (ClientModuleTestingCallbacks)callback;
            cast.ClientBeforeIoC?.Invoke();
        }

        IoCManager.BuildGraph();
        IoCManager.InjectDependencies(this);
        IoCManager.InjectDependencies(_stateApplyTiming);
        IoCManager.InjectDependencies(_settingsSaver);

        _configurationManager.OverrideDefault(CVars.NetPredict, false);
        // RT's client steers its clock to keep (net.interp ? 2 : 1) + net.buffer_size received game states waiting after each
        // tick, 4 by default, and so shows every server change 4-5 ticks after it arrives. That's tuned for SS14's 30-60 ticks
        // a second. At BYOND tick rates (10 a second, ~11 for vgstation13) a step or an item moving between slots shows up
        // ~400 ms late. Interpolation does nothing for us since AtomGlideSystem replaces RT's transform lerping, so hold back
        // only the one state RT requires: each change then shows 1-2 ticks after it arrives. StateApplyTiming goes further and
        // applies each state as it arrives, unless opendream.apply_states_on_arrival is off.
        _configurationManager.OverrideDefault(CVars.NetInterp, false);
        _configurationManager.OverrideDefault(CVars.NetBufferSize, 0);
        _configurationManager.OverrideDefault(CVars.ResAutoScaleEnabled, false); // Fixes weird scaling when sizing windows too small
        // Robust's rich presence advertises SS14, and it logs connection errors whenever Discord's IPC is unresponsive
        _configurationManager.OverrideDefault(CVars.DiscordEnabled, false);
        // RT's replay_load command needs a rooted replay folder, and throws "Path must be rooted" with the default "replays"
        _configurationManager.OverrideDefault(CVars.ReplayDirectory, "/replays");

        _uiStateManager = IoCManager.Resolve<DreamUserInterfaceStateManager>();
        _uiStateManager.Initialize();

        componentFactory.GenerateNetIds();

        _dreamResource.Initialize();

        // Load localization. Needed for some engine texts, such as the ones in Robust ViewVariables.
        IoCManager.Resolve<ILocalizationManager>().LoadCulture(new CultureInfo("en-US"));

        IoCManager.Resolve<IClyde>().SetWindowTitle(ControlWindow.DefaultMainTitle);
    }

    public override void PostInit() {
        _lightManager.Enabled = false;

        // In PostInit() since the engine stylesheet gets set in Init()
        var uimanager = IoCManager.Resolve<IUserInterfaceManager>();
        uimanager.Stylesheet = DreamStylesheet.Make();
        uimanager.MainViewport.Visible = false;

        IoCManager.Resolve<ClientView3DRulesManager>().Initialize();
        _dreamInterface.Initialize();
        IoCManager.Resolve<FileUploadManager>().Initialize();
        _soundEngine.Initialize();

        _netManager.RegisterNetMessage<MsgAllAppearances>(RxAllAppearances);
        _replayManager.Initialize();
        _settingsSaver.Initialize();
        _replayManager.LoadingStarted += _settingsSaver.Stop;

        if (_configurationManager.GetCVar(CVars.DisplayCompat))
            _dreamInterface.OpenAlert(
                "Compatibility Mode Warning",
                "You are using compatibility mode. Clicking in-game objects is not supported in this mode.",
                "Ok", null, null, null);
    }

    public override void Update(ModUpdateLevel level, FrameEventArgs frameEventArgs) {
        switch (level) {
            case ModUpdateLevel.FramePostEngine:
                _dreamInterface.FrameUpdate(frameEventArgs);
                _uiStateManager.FrameUpdate();
                _replayManager.FrameUpdate();
                _soundEngine.FrameUpdate();
                _settingsSaver.FrameUpdate(frameEventArgs.DeltaSeconds);
                break;
            case ModUpdateLevel.InputPostEngine:
                _stateApplyTiming.FrameInputUpdate();
                break;
            case ModUpdateLevel.PostEngine:
                _stateApplyTiming.TickUpdate();
                break;
        }
    }

    public override void Shutdown() {
        // The engine closes the connection without raising a disconnect, so save the skin's params here as well
        _dreamInterface.SaveAllParams();
        _settingsSaver.Stop();
    }

    private void RxAllAppearances(MsgAllAppearances message) {
        if (!_entitySystemManager.TryGetEntitySystem<ClientAppearanceSystem>(out var clientAppearanceSystem)) {
            Logger.GetSawmill("opendream").Error("Received MsgAllAppearances before initializing entity systems");
            return;
        }

        clientAppearanceSystem.SetAllAppearances(message.AllAppearances);
    }
}
