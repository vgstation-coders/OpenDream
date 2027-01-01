using System.Threading.Tasks;
using NUnit.Framework;
using OpenDreamRuntime;
using OpenDreamRuntime.Map;
using OpenDreamRuntime.Objects;
using OpenDreamRuntime.Objects.Types;
using OpenDreamShared.Dream;
using Robust.Shared.GameObjects;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;

namespace Content.IntegrationTests;

public sealed partial class GameTests {
    /// <summary>
    /// Clients are told which turfs rain and snow fall on, and that stays so when the turf's type changes
    /// </summary>
    [Test]
    public async Task ClientsKnowExposedTurfs() {
        DreamObjectTurf turf = null!;
        NetEntity level = default;
        await _server.WaitAssertion(() => {
            var mapManager = _server.ResolveDependency<IDreamMapManager>();

            Assert.That(mapManager.TryGetTurfAt((3, 3), 1, out turf!));
            level = _server.ResolveDependency<IEntityManager>().GetNetEntity(mapManager.GetZLevelEntity(1));
        });
        await AssertExposed(false, "at first");

        await _server.WaitPost(() => turf.SetVariable("opendream_exposed", DreamValue.True));
        await AssertExposed(true, "once it's set");

        await _server.WaitPost(() => {
            var objectTree = _server.ResolveDependency<DreamObjectTree>();
            _server.ResolveDependency<IDreamMapManager>().SetTurf(turf, objectTree.Turf.ObjectDefinition, new());
        });
        await AssertExposed(true, "once its type changed");

        await _server.WaitPost(() => turf.SetVariable("opendream_exposed", DreamValue.False));
        await AssertExposed(false, "once it's cleared");

        async Task AssertExposed(bool expected, string when) {
            await RunTicksSync(_client, _server, 10);
            await _server.WaitAssertion(() =>
                Assert.That(turf.GetVariable("opendream_exposed").IsTruthy(), Is.EqualTo(expected), $"opendream_exposed {when}"));
            await _client.WaitAssertion(() => {
                var entityManager = _client.ResolveDependency<IEntityManager>();
                var grid = entityManager.GetEntity(level);
                var tile = entityManager.System<SharedMapSystem>().GetTileRef(grid, entityManager.GetComponent<MapGridComponent>(grid), new Vector2i(3, 3)).Tile;

                Assert.That((tile.Flags & DreamTileFlags.Exposed) != 0, Is.EqualTo(expected), $"The client's tile {when}");
            });
        }
    }
}
