using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenDreamClient.Interface;
using OpenDreamRuntime;
using OpenDreamRuntime.Map;
using OpenDreamRuntime.Objects;
using OpenDreamRuntime.Objects.Types;
using Robust.Client;
using Robust.Client.Input;
using Robust.Client.Player;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Network;

namespace Content.IntegrationTests;

public sealed partial class GameTests {
    /// <summary>
    /// A key stays held while client.eye changes. Its +UP macro ran on every change, so a player who held a direction
    /// in vgstation13's pipes stopped at each one until the keyboard repeated the key.
    /// This has a client of its own, with the real interface.
    /// </summary>
    /// <param name="shared">Another player's eye is on the same things, see <see cref="PlayersShareEye"/></param>
    [TestCase(false, TestName = "ChangingEyeKeepsKeysHeld")]
    [TestCase(true, TestName = "ChangingSharedEyeKeepsKeysHeld")]
    public async Task ChangingEyeKeepsKeysHeld(bool shared) {
        var otherConnection = await GetPlayingConnection();
        var client = StartClient(new ClientContentIntegrationOption {
            ContentBeforeIoC = () => IoCManager.Register<IDreamInterfaceManager, DreamInterfaceManager>(true)
        });
        await client.WaitIdleAsync();
        client.SetConnectTarget(_server);
        await client.WaitPost(() => client.ResolveDependency<IClientNetManager>().ClientConnect(null!, 0, "MacroTester"));
        await RunTicksWithTestClient(client, 20);
        Assert.That(client.ResolveDependency<IBaseClient>().RunLevel, Is.EqualTo(ClientRunLevel.InGame));

        var interfaceManager = client.ResolveDependency<IDreamInterfaceManager>();
        var inputManager = client.ResolveDependency<IInputManager>();
        var connection = _server.ResolveDependency<DreamManager>().Connections.Single(c => c.Session?.Name == "MacroTester");

        var eyeX = 1;

        async Task MoveEye(bool isShared) {
            var eyeEntity = NetEntity.Invalid;
            await _server.WaitPost(() => {
                Assert.That(_server.ResolveDependency<IDreamMapManager>().TryGetTurfAt((++eyeX, 3), 1, out var turf));
                var objectTree = _server.ResolveDependency<DreamObjectTree>();
                var eye = objectTree.CreateObject<DreamObjectMovable>(objectTree.Obj);
                eye.InitSpawn(new(new DreamValue(turf!)));
                if (isShared)
                    otherConnection.Eye = eye;
                connection.Eye = eye;
                eyeEntity = _server.ResolveDependency<IEntityManager>().GetNetEntity(eye.Entity);
            });
            await RunTicksWithTestClient(client, 10);

            var attached = client.ResolveDependency<IPlayerManager>().LocalEntity;
            if (!isShared)
                Assert.That(client.ResolveDependency<IEntityManager>().GetNetEntity(attached), Is.EqualTo(eyeEntity));
            Assert.That(await GetViewCenter(client), Is.EqualTo((eyeX, 3)));
        }

        async Task<string> GetText() {
            string text = null;
            await client.WaitPost(() => text = interfaceManager.WinGet("keys", "text"));
            return text;
        }

        try {
            await client.WaitPost(() => interfaceManager.LoadInterfaceFromSource(
                """
                macro "macro"
                	elem
                		name = "D"
                		command = ".winset \"keys.text=held\""
                	elem
                		name = "D+UP"
                		command = ".winset \"keys.text=released\""

                window "main"
                	elem "main"
                		type = MAIN
                		size = 640x480
                		is-default = true
                		macro = "macro"
                	elem "keys"
                		type = LABEL
                		size = 100x20
                """));
            await MoveEye(shared); // The macros work after a change of eye

            var key = new KeyEventArgs(Keyboard.Key.D, false, false, false, false, false, 0);
            await client.WaitPost(() => inputManager.KeyDown(key));
            Assert.That(await GetText(), Is.EqualTo("held"));

            await MoveEye(shared);
            Assert.That(await GetText(), Is.EqualTo("held"), "The key was released by the change of eye");
            await MoveEye(!shared);
            Assert.That(await GetText(), Is.EqualTo("held"), "The key was released by the change to or from a shared eye");

            await _server.WaitPost(() => connection.Client!.SetVariable("eye", new(GetTurf(2, 4))));
            await RunTicksWithTestClient(client, 10);
            Assert.That(await GetViewCenter(client), Is.EqualTo((2, 4)));
            Assert.That(await GetText(), Is.EqualTo("held"), "The key was released by the change to a turf");

            await client.WaitPost(() => inputManager.KeyUp(key));
            Assert.That(await GetText(), Is.EqualTo("released"));
        } finally {
            await _server.WaitPost(() => otherConnection.Eye = otherConnection.Mob);
            await client.WaitPost(() => client.ResolveDependency<IBaseClient>().DisconnectFromServer("Test"));
            await RunTicksWithTestClient(client, 10);
        }
    }
}
