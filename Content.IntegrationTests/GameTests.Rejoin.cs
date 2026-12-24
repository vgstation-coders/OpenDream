#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenDreamClient.Interface;
using OpenDreamClient.Interface.Controls;
using OpenDreamClient.States;
using OpenDreamClient.States.MainMenu;
using OpenDreamShared.Network.Messages;
using Robust.Client;
using Robust.Client.State;
using Robust.Shared.Analyzers;
using Robust.Shared.IoC;
using Robust.Shared.Network;

namespace Content.IntegrationTests;

public sealed partial class GameTests {
    /// <summary>The engine's game controller, but started by a launcher that notes where it's told to redial</summary>
    [Virtual]
    public class LauncherGameController : DispatchProxy {
        public IGameController Engine = null!;
        public bool FromLauncher;
        public List<string> Redials = null!;

        protected override object? Invoke(MethodInfo? method, object?[]? args) {
            switch (method!.Name) {
                case "get_LaunchState" when FromLauncher:
                    return new InitialLaunchState(true, "udp://game.example.com:1212", "ss14://game.example.com:1212", null);
                case nameof(IGameController.Redial):
                    Redials.Add((string)args![0]!);
                    return null;
                default:
                    return method.Invoke(Engine, args);
            }
        }
    }

    // vgstation13's credits: a browser over the map that the page itself shows and hides
    private const string CreditsInterface =
        """
        macro "macro"

        window "mainwindow"
        	elem "mainwindow"
        		type = MAIN
        		size = 640x480
        		is-default = true
        		macro = "macro"
        	elem "map"
        		type = MAP
        		pos = 0,0
        		size = 640x480
        		anchor1 = 0,0
        		anchor2 = 100,100
        		is-default = true
        	elem "credits"
        		type = BROWSER
        		pos = 0,0
        		size = 640x480
        		anchor1 = 0,0
        		anchor2 = 100,100
        		is-visible = false
        """;

    private sealed record RejoinClient(GameTests Tests, ClientIntegrationInstance Client, List<string> Redials) {
        public DreamUserInterfaceStateManager States => Client.ResolveDependency<DreamUserInterfaceStateManager>();
        public State CurrentState => Client.ResolveDependency<IStateManager>().CurrentState;

        public async Task ShowCredits(bool shown) {
            await Client.WaitPost(() => Client.ResolveDependency<IDreamInterfaceManager>()
                .WinSet("mainwindow.credits", $"is-visible={(shown ? "true" : "false")}"));
            await Client.WaitRunTicks(2); // Lays it out
        }

        /// <summary>Adds a map during the round, as tgui does for a camera console</summary>
        public async Task<ControlMap> AddSecondaryMap() {
            var interfaceManager = Client.ResolveDependency<IDreamInterfaceManager>();
            await Client.WaitPost(() => {
                interfaceManager.LoadInterfaceFromSource(CreditsInterface);
                interfaceManager.WinSet("mainwindow.popupmap", "parent=mainwindow;type=map;size=100x100");
            });
            await Client.WaitRunTicks(2);

            var map = interfaceManager.Windows["mainwindow"].ChildControls.OfType<ControlMap>()
                .Single(control => control.Id.Value == "popupmap");
            Assert.That(map.SecondaryView, Is.Not.Null);
            Assert.That(map.Viewport.Eye, Is.Not.Null);
            return map;
        }

        public async Task Disconnect() {
            await Client.WaitPost(() => Client.ResolveDependency<IBaseClient>().DisconnectFromServer("Test"));
            await RunTicksWithServer(10);
        }

        /// <summary>The other tests' client has to keep up with the server, or it gets what they send too late</summary>
        public async Task RunTicksWithServer(int ticks) {
            for (var i = 0; i < ticks; i++) {
                await RunTicksSync(Tests._client, Tests._server, 1);
                await Client.WaitRunTicks(1);
            }
        }

        public Task Probe(params bool[] answers) => Client.WaitPost(() => {
            foreach (var answer in answers)
                States.OnServerProbed(answer);
        });

        /// <summary>Longer than the client waits for a page to come up, and for the others to rejoin</summary>
        public async Task RunFor(double seconds) {
            for (var end = DateTime.UtcNow.AddSeconds(seconds); DateTime.UtcNow < end; await Task.Delay(50))
                await Client.WaitRunTicks(1);
        }
    }

    private async Task<RejoinClient> StartRejoinClient(bool fromLauncher) {
        var redials = new List<string>();
        var client = StartClient(new ClientContentIntegrationOption {
            ContentBeforeIoC = () => IoCManager.Register<IDreamInterfaceManager, DreamInterfaceManager>(true)
        });
        await client.WaitIdleAsync();

        var controller = DispatchProxy.Create<IGameController, LauncherGameController>();
        var launcher = (LauncherGameController)(object)controller;
        launcher.Engine = client.ResolveDependency<IGameController>();
        launcher.FromLauncher = fromLauncher;
        launcher.Redials = redials;
        typeof(DreamUserInterfaceStateManager).GetField("_gameController", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(client.ResolveDependency<DreamUserInterfaceStateManager>(), controller); // The engine's can't be replaced

        client.SetConnectTarget(_server);
        await client.WaitPost(() => client.ResolveDependency<IClientNetManager>().ClientConnect(null!, 0, "Rejoiner"));
        var rejoiner = new RejoinClient(this, client, redials);
        await rejoiner.RunTicksWithServer(20);
        Assert.That(client.ResolveDependency<IBaseClient>().RunLevel, Is.EqualTo(ClientRunLevel.InGame));

        await client.WaitPost(() =>
            client.ResolveDependency<IDreamInterfaceManager>().LoadInterfaceFromSource(CreditsInterface));
        await client.WaitRunTicks(5);
        return rejoiner;
    }

    /// <summary>
    /// The credits go on after the server's gone, and the client redials once they're over and the next server is up
    /// </summary>
    [Test]
    public async Task RejoinWaitsForCreditsAndServer() {
        var client = await StartRejoinClient(true);

        await client.ShowCredits(true);
        await client.Disconnect();
        await client.Probe(true, false, false, true); // The server is back before the credits are over
        await client.RunFor(3);
        Assert.That(client.Redials, Is.Empty);
        Assert.That(client.CurrentState, Is.TypeOf<InGameState>());

        await client.Probe(false, false); // As if it went away again
        await client.ShowCredits(false);
        await client.RunFor(3);
        Assert.That(client.Redials, Is.Empty);

        await client.Probe(true);
        await client.RunFor(3);
        Assert.That(client.Redials, Is.EqualTo(new[] { "ss14://game.example.com:1212" }));
    }

    /// <summary>
    /// A link() to another server is followed at once. One to this server waits, and .reconnect doesn't.
    /// </summary>
    [Test]
    public async Task RejoinAfterLink() {
        var client = await StartRejoinClient(true);

        await client.Client.WaitPost(() => client.States.FollowServerLink(new Uri("byond://other.example.com:1212")));
        Assert.That(client.Redials, Is.EqualTo(new[] { "ss14://other.example.com:1212" }));

        client.Redials.Clear();
        var port = client.Client.ResolveDependency<IClientNetManager>().ServerChannel!.RemoteEndPoint.Port;
        await client.Client.WaitPost(() => client.States.FollowServerLink(new Uri($"byond://game.example.com:{port}")));
        await client.RunFor(3);
        Assert.That(client.Redials, Is.Empty);

        await client.Client.WaitPost(() => client.States.Reconnect());
        await client.Client.WaitRunTicks(5);
        Assert.That(client.Redials, Is.EqualTo(new[] { "ss14://game.example.com:1212" }));
        await client.Disconnect();
    }

    /// <summary>
    /// A map added during the round doesn't keep the client from leaving, and one can be added again on the next server.
    /// This leaves after the credits, as .reconnect can't fail here: the test network only disconnects after it's done.
    /// </summary>
    [Test]
    public async Task LeaveWithSecondaryMap() {
        var client = await StartRejoinClient(false);

        for (var i = 0; i < 2; i++) {
            var map = await client.AddSecondaryMap();
            await client.ShowCredits(true);
            await client.Disconnect();
            await client.RunFor(1);
            Assert.That(client.CurrentState, Is.TypeOf<InGameState>());
            Assert.That(map.Viewport.Eye, Is.Null); // Or it would go on drawing a map that's gone

            await client.ShowCredits(false);
            await client.Client.WaitRunTicks(5);
            Assert.That(client.CurrentState, Is.TypeOf<MainMenuState>());

            await client.Client.WaitPost(() =>
                client.Client.ResolveDependency<IClientNetManager>().ClientConnect(null!, 0, "Rejoiner"));
            await client.RunTicksWithServer(20);
            Assert.That(client.Client.ResolveDependency<IBaseClient>().RunLevel, Is.EqualTo(ClientRunLevel.InGame));
        }

        await client.Disconnect(); // The next test uses the same name
    }

    /// <summary>
    /// Without a launcher the client goes to the main menu, after the credits if there are any
    /// </summary>
    [Test]
    public async Task DisconnectWithoutLauncher([Values] bool credits) {
        var client = await StartRejoinClient(false);

        if (credits) {
            await client.ShowCredits(true);
            await client.Disconnect();
            await client.RunFor(1);
            Assert.That(client.CurrentState, Is.TypeOf<InGameState>());
            await client.ShowCredits(false);
        } else {
            await client.Disconnect();
        }

        await client.Client.WaitRunTicks(5);
        Assert.That(client.CurrentState, Is.TypeOf<MainMenuState>());
        Assert.That(client.Redials, Is.Empty);
    }
}
