using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenDreamClient.Interface;
using OpenDreamRuntime;
using Robust.Client;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.IoC;
using Robust.Shared.Network;

namespace Content.IntegrationTests;

public sealed partial class GameTests {
    private const string OutputSkin =
        """
        window "main"
        	elem "main"
        		type = MAIN
        		size = 640x480
        		is-default = true
        	elem "default"
        		type = OUTPUT
        		size = 200x200
        		is-default = true
        	elem "cleared"
        		type = OUTPUT
        		size = 200x200
        	elem "empty"
        		type = OUTPUT
        		size = 200x200
        """;

    /// <summary>
    /// output(null, control) clears an output control, as in BYOND 516.1689. It wrote an empty line.
    /// This has a client of its own, with the real interface.
    /// </summary>
    [Test]
    public async Task OutputNullClearsControl() {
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

        await client.WaitPost(() => client.ResolveDependency<IClientNetManager>().ClientConnect(null!, 0, "OutputTester"));
        await RunTicks(20);

        var interfaceManager = client.ResolveDependency<IDreamInterfaceManager>();
        await client.WaitPost(() => interfaceManager.LoadInterfaceFromSource(OutputSkin));
        await _server.WaitPost(() => {
            var connection = _server.ResolveDependency<DreamManager>().Connections.Single(c => c.Session?.Name.EndsWith("OutputTester") == true);
            connection.Client!.SpawnProc("output_nothing").Dispose();
        });
        await RunTicks(20);

        string Lines(string id) => string.Join('|', Labels(interfaceManager.Windows["main"].ChildControls
            .Single(control => control.Id.Value == id).UIElement)
            .Select(label => string.Concat(label.Nodes.Where(node => node.Name == null).Select(node => node.Value.StringValue))));

        static IEnumerable<RichTextLabel> Labels(Control control) => control.Children
            .SelectMany(child => child is RichTextLabel label ? [label] : Labels(child));

        string cleared = null, empty = null, noControl = null;
        await client.WaitPost(() => (cleared, empty, noControl) = (Lines("cleared"), Lines("empty"), Lines("default")));

        // Disconnected before anything can fail, as other tests expect to be alone on the server
        await client.WaitPost(() => client.ResolveDependency<IBaseClient>().DisconnectFromServer("Test"));
        await RunTicks(10);

        Assert.Multiple(() => {
            Assert.That(cleared, Is.EqualTo("new"));
            Assert.That(empty, Is.EqualTo("old||new"));
            Assert.That(noControl, Is.EqualTo("old||new"));
        });
    }
}
