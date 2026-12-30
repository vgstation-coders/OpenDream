using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenDreamClient.Interface;
using OpenDreamRuntime;
using Robust.Client;
using Robust.Shared.IoC;
using Robust.Shared.Network;

namespace Content.IntegrationTests;

public sealed partial class GameTests {
    /// <summary>
    /// client.mouse_pointer_icon shows once its icon is downloaded, unless it was set to null in the meantime.
    /// This has a client of its own, with the real interface.
    /// </summary>
    [Test]
    public async Task CursorResetWhileItsIconDownloads() {
        var client = StartClient(new ClientContentIntegrationOption {
            ContentBeforeIoC = () => IoCManager.Register<IDreamInterfaceManager, DreamInterfaceManager>(true)
        });
        await client.WaitIdleAsync();
        client.SetConnectTarget(_server);

        // The client the other tests use has to keep up with the server
        async Task RunTicks(int ticks) {
            for (int i = 0; i < ticks; i++) {
                await RunTicksSync(client, _server, 1);
                await _client.WaitRunTicks(1);
            }
        }

        await client.WaitPost(() => client.ResolveDependency<IClientNetManager>().ClientConnect(null!, 0, "CursorTester"));
        await RunTicks(20);

        var connection = _server.ResolveDependency<DreamManager>().Connections.Single(c => c.Session?.Name.EndsWith("CursorTester") == true);
        var interfaceManager = client.ResolveDependency<IDreamInterfaceManager>();

        async Task SetCursors(params string[] colors) {
            await _server.WaitPost(() => {
                foreach (var color in colors)
                    connection.Client!.SpawnProc("set_cursor", null, color != null ? new DreamValue(color) : DreamValue.Null).Dispose();
            });
            await RunTicks(20);
        }

        Assert.That(interfaceManager.Cursors.BaseCursor, Is.Null);
        await SetCursors("#ff0000");
        Assert.That(interfaceManager.Cursors.BaseCursor, Is.Not.Null, "The cursor was not shown");
        await SetCursors([null]);
        Assert.That(interfaceManager.Cursors.BaseCursor, Is.Null, "The cursor was not reset");

        // The client doesn't have this one yet when it's told to go back to the normal cursor
        await SetCursors("#0000ff", null);
        var isReset = interfaceManager.Cursors.BaseCursor == null;

        await client.WaitPost(() => client.ResolveDependency<IBaseClient>().DisconnectFromServer("Test"));
        await RunTicks(10);
        Assert.That(isReset, "The cursor that was reset showed once its icon was downloaded");
    }
}
