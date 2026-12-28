using OpenDreamRuntime.Objects.Types;
using OpenDreamRuntime.Procs.DebugAdapter;
using OpenDreamRuntime.Rendering;
using OpenDreamRuntime.Replays;
using OpenDreamShared;
using Robust.Server;
using Robust.Shared;
using Robust.Shared.Asynchronous;
using Robust.Shared.Configuration;
using Robust.Shared.ContentPack;
using Robust.Shared.Timing;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;
using System.IO;
using System.Linq;
using System.Threading;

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
        [Dependency] private ITaskManager _taskManager = default!;
        [Dependency] private IBaseServer _baseServer = default!;

        private ServerVerbSystem? _serverVerbSystem;
        private ServerAppearanceSystem? _appearanceSystem;
        private DMISpriteSystem? _spriteSystem;
        private ServerClientColorSystem? _clientColorSystem;
        private StopSignal? _stopSignal;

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
            // This has the SS14 launcher download the client for a replay, with build info OpenDream doesn't publish.
            // DreamReplayRecorder puts the client into the replay instead.
            _configManager.OverrideDefault(CVars.ReplayMakeContentBundle, false);
            // When a recording stops, the client's 80 or so files and the icons and sounds are written at once. The server
            // waits when they don't all fit in this queue, and if the disk is full it would wait forever.
            _configManager.OverrideDefault(CVars.ReplayWriteChannelSize, 256);
            // A state too big to arrive unreliably, such as after every turf on the map changed, only reaches a client once it
            // goes this many ticks without an ack and is sent one reliably. RobustToolbox remembers the last 20 states it sent
            // a client (PvsSystem.DirtyBufferSize, which this has to stay below). With more unacked than that, it takes the
            // reliable one for lost, and sends everything again every tick, forever.
            _configManager.OverrideDefault(CVars.NetForceAckThreshold, 19);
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
            _clientColorSystem = _entitySystemManager.GetEntitySystem<ServerClientColorSystem>();

            int debugAdapterPort = _configManager.GetCVar(OpenDreamCVars.DebugAdapterLaunched);
            if (debugAdapterPort == 0) {
                _dreamManager.PreInitialize(_configManager.GetCVar(OpenDreamCVars.JsonPath));
                _dreamManager.StartWorld();
            } else {
                // The debug manager is responsible for running _dreamManager.PreInitialize() and .StartWorld()
                _debugManager.Initialize(debugAdapterPort);
            }

            // Until now there's nothing to save, so a SIGTERM just ends the process. In tests it's the test runner's.
            if (TestingCallbacks.Count == 0)
                _stopSignal = StopSignal.Register(_taskManager, Logger.GetSawmill("opendream"), SaveAndExit);
        }

        protected override void Dispose(bool disposing) {
            Save();

            _dreamManager.Shutdown();
            _debugManager.Shutdown();
            ByondApi.ByondApi.Shutdown();
        }

        /// <summary>
        /// Writes what would be lost if the process ended now
        /// </summary>
        private void Save() {
            // Every savefile
            foreach (var savefile in DreamObjectSavefile.Savefiles.ToArray()) { //ToArray() to avoid modifying the collection while iterating over it
                try {
                    savefile.Close();
                } catch (Exception e) {
                    Logger.GetSawmill("opendream").Error($"Exception while flushing savefile '{savefile.Resource.ResourcePath}', data has been lost. {e}");
                }
            }

            // A replay recording, while the world it needs is still there
            try {
                _replayRecorder.Shutdown();
            } catch (Exception e) {
                Logger.GetSawmill("opendream").Error($"Exception while finishing the replay: {e}");
            }
        }

        /// <summary>
        /// Saves the round and ends the process, without shutting down the network
        /// </summary>
        /// <remarks>
        /// Deliberately not the usual shutdown after <see cref="IBaseServer.Shutdown"/>. That tells the clients the server is
        /// gone, and they go back to their launcher at once to connect again. The launcher tries only once, so it finds
        /// no server until the next one has loaded its world, and the players are left there. Clients that are told
        /// nothing do the same when their connection times out (net.connection_timeout, 25 seconds), by which time
        /// the next server is usually up. Until the process ends they stay connected, so saving doesn't use up that time.
        /// </remarks>
        private void SaveAndExit() {
            try {
                Save();
                _replayRecorder.WaitForFile();
            } finally {
                Logger.GetSawmill("opendream").Info("Saved everything, ending the process");
                _baseServer.Shutdown("Got SIGTERM"); // Or RobustToolbox's ProcessExit handler waits 10 seconds for it
                Thread.Sleep(100); // The console log is written by a timer, every millisecond or so
                Environment.Exit(0);
            }
        }

        public override void Update(ModUpdateLevel level, FrameEventArgs frameEventArgs) {
            if (level == ModUpdateLevel.PostEngine) {
                _serverVerbSystem?.RunRepeatingVerbs();
                _dreamManager.Update();

                // Send the appearances DM code just made, so they go out in the same tick as the states using them
                _spriteSystem?.RegisterChangedAppearances();
                _appearanceSystem?.SendQueuedAppearances();
                _appearanceSystem?.SendQueuedFlicks();
                _clientColorSystem?.SendChangedColors();
                _replayRecorder.Update();
                _debugManager.Update();
            }
        }
    }
}
