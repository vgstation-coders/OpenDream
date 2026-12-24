using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenDreamRuntime;
using OpenDreamRuntime.Map;
using OpenDreamRuntime.Objects;
using OpenDreamRuntime.Objects.Types;
using OpenDreamShared.Dream;
using OpenDreamShared.Input;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests;

public sealed partial class GameTests {
    /// <summary>
    /// A turf that was deleted can still be clicked, as there's a new one in its place.
    /// Every click on one failed after an admin deleted it, until the round ended.
    /// </summary>
    [Test]
    public async Task ClickingWhereTurfWasDeleted() {
        ClientObjectReference reference = default;
        DreamObjectTurf turf = null;

        await _server.WaitAssertion(() => {
            var dreamManager = _server.ResolveDependency<DreamManager>();
            var connection = dreamManager.Connections.Single(c => c.Session != null);

            Assert.That(_server.ResolveDependency<IDreamMapManager>().TryGetTurfAt((4, 4), 1, out turf));
            connection.Mob = (DreamObjectMob)CreateMovable("/mob/test", turf);
            reference = dreamManager.GetClientReference(turf);
            turf.Delete();
        });
        await RunTicksSync(_client, _server, 5);

        await _client.WaitPost(() => {
            var clickParams = new SharedMouseInputSystem.ClickParams(new ScreenLocation(0, 0, 32), false, false, false, false, false, 16, 16);
            var net = _client.ResolveDependency<IEntityManager>().EntityNetManager;

            net.SendSystemNetworkMessage(new SharedMouseInputSystem.AtomPressedEvent(reference, "map", clickParams));
            net.SendSystemNetworkMessage(
                new SharedMouseInputSystem.AtomClickedEvent(reference, clickParams, new(reference, "map", clickParams), false));
        });
        await RunTicksSync(_client, _server, 10);

        await _server.WaitAssertion(() => {
            using var desc = turf.GetVariable("desc");

            Assert.That(desc, Is.EqualTo(new DreamValue("clicked")));
        });
    }
}
