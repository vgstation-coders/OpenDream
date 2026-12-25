using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenDreamClient.Rendering;
using OpenDreamRuntime;
using OpenDreamRuntime.Map;
using OpenDreamRuntime.Objects.Types;
using Robust.Client.Graphics;

namespace Content.IntegrationTests;

public sealed partial class GameTests {
    /// <summary>
    /// What's in a screen object's vis_contents is drawn over the map and between other screen objects, by its layer.
    /// See Tests/screen_vis_contents.dm.
    /// </summary>
    [Test]
    public async Task DrawsVisContentsOfScreenObjects() {
        DreamObjectMovable test = null;
        await _server.WaitAssertion(() => {
            var connection = _server.ResolveDependency<DreamManager>().Connections.Single(c => c.Session != null);

            Assert.That(_server.ResolveDependency<IDreamMapManager>().TryGetTurfAt((3, 3), 1, out var turf));
            connection.Mob = (DreamObjectMob)CreateMovable("/mob/test", turf);
            connection.Eye = connection.Mob;
            test = CreateMovable("/obj/screen_vis_contents", turf);
            test.SpawnProc("show", null, new DreamValue(connection.Client!)).Dispose();
        });

        try {
            await RunTicksSync(_client, _server, 10);
            await _client.WaitAssertion(() => {
                DrawView();
                var drawn = _client.ResolveDependency<IOverlayManager>().GetOverlay<DreamViewOverlay>().Planes[0].Sprites
                    .Select(sprite => sprite.MainIcon?.Appearance?.Name)
                    .Where(name => name?.StartsWith("layer ") is true);

                Assert.That(drawn, Is.EqualTo(new[] {
                    "layer 20001", "layer inherited", // With BACKGROUND_LAYER
                    "layer 2.5", "layer 9", // On the map
                    "layer 2", "layer 2.5", "layer 3", "layer 4", "layer 4 overlay", "layer 5", "layer 6", "layer 9"
                }));
            });
        } finally {
            await _server.WaitPost(() => {
                test.SpawnProc("end").Dispose();
                test.Delete();
            });
            await RunTicksSync(_client, _server, 5);
        }
    }
}
