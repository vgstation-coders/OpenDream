using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenDreamClient.Rendering;
using OpenDreamRuntime;
using OpenDreamRuntime.Map;
using OpenDreamRuntime.Objects.Types;
using OpenDreamShared.Dream;
using Robust.Client.Graphics;

namespace Content.IntegrationTests;

public sealed partial class GameTests {
    /// <summary>
    /// Clients show a filter on its way while animate() has it moving. See Tests/animate_filters_shown.dm.
    /// </summary>
    [Test]
    public async Task AnimatedFilterShows([Values("object", "vis_contents", "screen vis_contents", "turf")] string kind) {
        DreamObjectMovable animated = null;
        await _server.WaitAssertion(() => {
            var connection = _server.ResolveDependency<DreamManager>().Connections.Single(c => c.Session != null);

            Assert.That(_server.ResolveDependency<IDreamMapManager>().TryGetTurfAt((3, 3), 1, out var turf));
            connection.Mob = (DreamObjectMob)CreateMovable("/mob/test", turf);
            connection.Eye = connection.Mob;

            animated = CreateMovable("/obj/animated_filter", kind.StartsWith("screen") ? null : turf);
            animated.SpawnProc("show", connection.Mob, new DreamValue(kind), new DreamValue(connection.Mob)).Dispose();
        });

        try {
            await RunTicksSync(_client, _server, 40);
            Assert.That(await GetShownX(), Is.EqualTo(0).Within(50));
        } finally {
            await _server.WaitPost(() => animated.SpawnProc("end").Dispose());
            await RunTicksSync(_client, _server, 5);
        }

        async Task<float> GetShownX() {
            var x = float.NaN;
            await _client.WaitPost(() => {
                DrawView();
                x = _client.ResolveDependency<IOverlayManager>().GetOverlay<DreamViewOverlay>().Planes.Values
                    .SelectMany(plane => plane.Sprites)
                    .SelectMany(sprite => sprite.MainIcon!.Appearance!.Filters)
                    .OfType<DreamFilterLayer>()
                    .SingleOrDefault(filter => filter.FilterName == "slide")?.X ?? float.NaN;
            });
            return x;
        }
    }
}
