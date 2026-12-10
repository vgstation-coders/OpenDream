using OpenDreamRuntime.Objects.Types;
using OpenDreamRuntime.Procs.DebugAdapter;
using OpenDreamRuntime.Rendering;
using OpenDreamRuntime.Replays;
using OpenDreamShared;
using Robust.Shared;
using Robust.Shared.Configuration;
using Robust.Shared.ContentPack;
using Robust.Shared.Timing;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;
using System.IO;
using System.Linq;

[module: System.Runtime.CompilerServices.SkipLocalsInit]

namespace OpenDreamRuntime {
    public sealed partial class EntryPoint : GameServer {
        [Dependency] private IEntitySystemManager _entitySystemManager = default!;
        [Dependency] private DreamManager _dreamManager = default!;
        [Dependency] private IConfigurationManager _configManager = default!;
        [Dependency] private IPrototypeManager _prototypeManager = default!;
        [Dependency] private IDreamDebugManager _debugManager = default!;
        [Dependency] private ServerInfoManager _serverInfoManager = default!;
        [Dependency] private DreamReplayRecorder _replayRecorder = default!;

        private ServerVerbSystem? _serverVerbSystem;
        private ServerAppearanceSystem? _appearanceSystem;
        private DMISpriteSystem? _spriteSystem;

        public override void Init() {
            IComponentFactory componentFactory = IoCManager.Resolve<IComponentFactory>();
            componentFactory.DoAutoRegistrations();

            ServerContentIoC.Register();

            // This needs to happen after all IoC registrations, but before IoC.BuildGraph();
            foreach (var callback in TestingCallbacks) {
                var cast = (ServerModuleTestingCallbacks) callback;
                cast.ServerBeforeIoC?.Invoke();
            }

            IoCManager.BuildGraph();
            IoCManager.InjectDependencies(this);
            componentFactory.GenerateNetIds();

            _configManager.OverrideDefault(CVars.NetLogLateMsg, false); // Disable since disabling prediction causes timing errors otherwise.
            _configManager.OverrideDefault(CVars.GameAutoPauseEmpty, false); // DreamObjectWorld sets this appropriately but we need to keep it disabled til then or it won't be reached
            _configManager.OverrideDefault(CVars.DiscordRichPresenceSecondIconId, "opendream");
            _configManager.SetCVar(CVars.GridSplitting, false); // Grid splitting should never be used
            // A replay that the SS14 launcher could open by itself needs build info OpenDream doesn't publish
            _configManager.OverrideDefault(CVars.ReplayMakeContentBundle, false);
            if(string.IsNullOrEmpty(_configManager.GetCVar(OpenDreamCVars.JsonPath))) //if you haven't set the jsonpath cvar, set it to the first valid file path passed as an arg
                foreach (string arg in Environment.GetCommandLineArgs().Skip(1)) //skip the first element, because it's just the server's exe path
                    if(File.Exists(arg)){
                        _configManager.SetCVar(OpenDreamCVars.JsonPath, arg);
                        break;
                    }

            if(_configManager.GetCVar(OpenDreamCVars.TracyEnable))
                Profiler.Activate();

            _prototypeManager.LoadDirectory(new ResPath("/Resources/Prototypes"));

            _serverInfoManager.Initialize();
            _replayRecorder.Initialize();
        }

        public override void PostInit() {
            _serverVerbSystem = _entitySystemManager.GetEntitySystem<ServerVerbSystem>();
            _appearanceSystem = _entitySystemManager.GetEntitySystem<ServerAppearanceSystem>();
            _spriteSystem = _entitySystemManager.GetEntitySystem<DMISpriteSystem>();

            int debugAdapterPort = _configManager.GetCVar(OpenDreamCVars.DebugAdapterLaunched);
            if (debugAdapterPort == 0) {
                _dreamManager.PreInitialize(_configManager.GetCVar(OpenDreamCVars.JsonPath));
                _dreamManager.StartWorld();
            } else {
                // The debug manager is responsible for running _dreamManager.PreInitialize() and .StartWorld()
                _debugManager.Initialize(debugAdapterPort);
            }
        }

        protected override void Dispose(bool disposing) {
            // Finish a replay recording while the world it needs is still there
            _replayRecorder.Shutdown();

            // Write every savefile to disk
            foreach (var savefile in DreamObjectSavefile.Savefiles.ToArray()) { //ToArray() to avoid modifying the collection while iterating over it
                try {
                    savefile.Close();
                } catch (Exception e) {
                    Logger.GetSawmill("opendream").Error($"Exception while flushing savefile '{savefile.Resource.ResourcePath}', data has been lost. {e}");
                }
            }

            _dreamManager.Shutdown();
            _debugManager.Shutdown();
            ByondApi.ByondApi.Shutdown();
        }

        public override void Update(ModUpdateLevel level, FrameEventArgs frameEventArgs) {
            if (level == ModUpdateLevel.PostEngine) {
                _serverVerbSystem?.RunRepeatingVerbs();
                _dreamManager.Update();

                // Send the appearances DM code just made, so they go out in the same tick as the states using them
                _spriteSystem?.RegisterChangedAppearances();
                _appearanceSystem?.SendQueuedAppearances();
                _replayRecorder.Update();
                _debugManager.Update();
            }
        }
    }
}
