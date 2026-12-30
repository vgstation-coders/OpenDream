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

        async Task<bool> ShowsCursorAfter(params string[] colors) {
            await _server.WaitPost(() => {
                foreach (var color in colors)
                    connection.Client!.SpawnProc("set_cursor", null, color != null ? new DreamValue(color) : DreamValue.Null).Dispose();
            });
            await RunTicks(20);
            return interfaceManager.Cursors.BaseCursor != null;
        }

        var isShown = await ShowsCursorAfter("#ff0000");
        var isShownAfterReset = await ShowsCursorAfter([null]);
        // The client doesn't have this one yet when it's told to go back to the normal cursor
        var isShownLate = await ShowsCursorAfter("#0000ff", null);

        // Disconnected before anything can fail, as other tests expect to be alone on the server
        await client.WaitPost(() => client.ResolveDependency<IBaseClient>().DisconnectFromServer("Test"));
        await RunTicks(10);

        Assert.Multiple(() => {
            Assert.That(isShown, "The cursor was not shown");
            Assert.That(isShownAfterReset, Is.False, "The cursor was not reset");
            Assert.That(isShownLate, Is.False, "The cursor that was reset showed once its icon was downloaded");
        });
    }
}
