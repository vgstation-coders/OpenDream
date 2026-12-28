#nullable enable
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenDreamClient.Rendering;
using OpenDreamRuntime;
using OpenDreamRuntime.Map;
using OpenDreamRuntime.Objects;
using OpenDreamRuntime.Objects.Types;
using Robust.Client.Player;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Player;

namespace Content.IntegrationTests;

public sealed partial class GameTests {
    /// <summary>
    /// Any number of players can have the same client.eye. The second one's view stayed where it was, as RobustToolbox
    /// attaches only one player to an entity.
    /// </summary>
    [Test]
    public async Task PlayersShareEye() {
        var firstConnection = await GetPlayingConnection();
        var second = await ConnectTestClient("SharedEye");
        var secondConnection = (await GetTestConnection("SharedEye"))!;
        DreamObjectMovable shared = null!, other = null!;

        async Task Set(DreamConnection connection, DreamObjectMovable? eye) {
            await _server.WaitPost(() => connection.Eye = eye);
            await RunTicksWithTestClient(second.Instance, 10);
        }

        async Task AssertViews((int X, int Y)? first, (int X, int Y)? secondView, string when) {
            var firstActual = await GetViewCenter(_client);
            var secondActual = await GetViewCenter(second.Instance);
            Assert.Multiple(() => {
                Assert.That(firstActual, Is.EqualTo(first), $"The first player's view, {when}");
                Assert.That(secondActual, Is.EqualTo(secondView), $"The second player's view, {when}");
            });
        }

        try {
            await _server.WaitPost(() => {
                shared = CreateMovable(3, 3);
                other = CreateMovable(5, 3);
                firstConnection.Mob!.SetLoc(GetTurf(1, 5));
                secondConnection.Mob!.SetLoc(GetTurf(5, 5));
            });

            await Set(firstConnection, shared);
            await Set(secondConnection, shared);
            await AssertViews((3, 3), (3, 3), "once both are on it");

            // Each client knows what it's on, whose dir the 2.5D view follows
            var sharedEntity = _server.ResolveDependency<IEntityManager>().GetNetEntity(shared.Entity);
            foreach (var client in new[] { _client, second.Instance }) {
                await client.WaitAssertion(() => {
                    var entityManager = client.ResolveDependency<IEntityManager>();
                    Assert.That(entityManager.GetNetEntity(entityManager.System<ClientMobSystem>().Eye), Is.EqualTo(sharedEntity));
                });
            }

            // Animations and flicks are sent to the players whose view is near
            await _server.WaitAssertion(() => {
                var near = Filter.Pvs(new MapCoordinates(3, 3, new(1)), 0.1f).Recipients;
                Assert.That(near, Is.SupersetOf(new[] { firstConnection.Session, secondConnection.Session }));
            });

            // Further than a step, so the view jumps there and doesn't glide
            await _server.WaitPost(() => shared.SetLoc(GetTurf(3, 1)));
            await RunTicksWithTestClient(second.Instance, 10);
            await AssertViews((3, 1), (3, 1), "once it moved");

            await Set(firstConnection, other);
            await AssertViews((5, 3), (3, 1), "once the first left");
            await Set(firstConnection, shared);
            await AssertViews((3, 1), (3, 1), "once the first came back");
            await Set(secondConnection, other);
            await AssertViews((3, 1), (5, 3), "once the second left");
            await Set(firstConnection, other);
            await AssertViews((5, 3), (5, 3), "once both are on another");

            // A player whose mob is watched can still go back to it
            await Set(secondConnection, firstConnection.Mob);
            await AssertViews((5, 3), (1, 5), "once the second watches the first's mob");
            await Set(firstConnection, firstConnection.Mob);
            await AssertViews((1, 5), (1, 5), "once the first is back on their mob");
            await Set(secondConnection, secondConnection.Mob);
            await AssertViews((1, 5), (5, 5), "once the second is back on theirs");

            // The view ends with what it's on, and only that one
            await Set(firstConnection, shared);
            await Set(secondConnection, shared);
            await _server.WaitPost(() => shared.Delete());
            await RunTicksWithTestClient(second.Instance, 10);
            await AssertViews(null, null, "once it's deleted");
            await _server.WaitAssertion(() => Assert.That(firstConnection.Client!.GetVariable("bound_x"), Is.EqualTo(DreamValue.Null)));
            await Set(firstConnection, other);
            await Set(secondConnection, other);
            await AssertViews((5, 3), (5, 3), "after another was deleted");
        } finally {
            await _server.WaitPost(() => firstConnection.Eye = firstConnection.Mob);
            await DisconnectTestClient(second);
        }

        await AssertViews((1, 5), null, "once the second disconnected");
    }

    /// <summary>
    /// A player joins with their view on their mob while someone else is watching it
    /// </summary>
    [Test]
    public async Task RejoinWatchedMob() {
        var watcher = await GetPlayingConnection();
        var client = await ConnectTestClient("WatchedMob");

        try {
            var mob = (await GetTestConnection("WatchedMob"))!.Mob!;
            await _server.WaitPost(() => {
                mob.SetLoc(GetTurf(4, 4));
                watcher.Mob!.SetLoc(GetTurf(1, 5));
            });
            await DisconnectTestClient(client);
            await _server.WaitPost(() => watcher.Eye = mob);

            client = await ConnectTestClient("WatchedMob");
            var connection = (await GetTestConnection("WatchedMob"))!;
            await _server.WaitPost(() => connection.Mob = mob);
            await RunTicksWithTestClient(client.Instance, 10);

            Assert.That(await GetViewCenter(client.Instance), Is.EqualTo((4, 4)), "The player who rejoined");
            Assert.That(await GetViewCenter(_client), Is.EqualTo((4, 4)), "The one watching");
        } finally {
            await _server.WaitPost(() => watcher.Eye = watcher.Mob);
            await DisconnectTestClient(client);
        }
    }

    /// <summary>
    /// client.eye can be a turf, which several players can share as well. That threw a runtime error.
    /// </summary>
    [Test]
    public async Task EyeOnTurf() {
        var firstConnection = await GetPlayingConnection();
        var second = await ConnectTestClient("TurfEye");
        var secondConnection = (await GetTestConnection("TurfEye"))!;
        DreamObjectTurf turf = null!;

        async Task Set(DreamConnection connection, DreamObjectAtom eye) {
            await _server.WaitPost(() => connection.Client!.SetVariable("eye", new(eye)));
            await RunTicksWithTestClient(second.Instance, 10);
            await _server.WaitAssertion(() => Assert.That(connection.Client!.GetVariable("eye"), Is.EqualTo(new DreamValue(eye))));
        }

        async Task AssertViews((int X, int Y)? first, (int X, int Y)? secondView, string when) {
            var firstActual = await GetViewCenter(_client);
            var secondActual = await GetViewCenter(second.Instance);
            Assert.Multiple(() => {
                Assert.That(firstActual, Is.EqualTo(first), $"The first player's view, {when}");
                Assert.That(secondActual, Is.EqualTo(secondView), $"The second player's view, {when}");
            });
        }

        try {
            await _server.WaitPost(() => {
                turf = GetTurf(3, 2);
                firstConnection.Mob!.SetLoc(GetTurf(1, 5));
                secondConnection.Mob!.SetLoc(GetTurf(5, 5));
            });

            await Set(secondConnection, turf);
            await AssertViews((1, 5), (3, 2), "once the second is on the turf");
            await Set(firstConnection, turf);
            await AssertViews((3, 2), (3, 2), "once both are on it");

            await _server.WaitAssertion(() => {
                var near = Filter.Pvs(new MapCoordinates(3, 2, new(1)), 0.1f).Recipients;
                Assert.That(near, Is.SupersetOf(new[] { firstConnection.Session, secondConnection.Session }));

                // The middle of the view, in pixels from (1, 1)
                var client = firstConnection.Client!;
                client.GetVariable("bound_x").TryGetValueAsInteger(out var x);
                client.GetVariable("bound_width").TryGetValueAsInteger(out var width);
                Assert.That(x - 1 + width / 2, Is.EqualTo(2 * 32 + 16));
            });

            // It has no icon of its own, but the client still knows whose view it is
            await second.Instance.WaitAssertion(() => {
                var eye = second.Instance.ResolveDependency<IEntityManager>().System<ClientMobSystem>().Eye;
                Assert.That(eye, Is.EqualTo(second.Instance.ResolveDependency<IPlayerManager>().LocalEntity));
            });

            // The turf's place stays when its type changes, and the players' mobs can go anywhere
            await _server.WaitPost(() => {
                var objectTree = _server.ResolveDependency<DreamObjectTree>();
                _server.ResolveDependency<IDreamMapManager>().SetTurf(turf, objectTree.Turf.ObjectDefinition, new());
                firstConnection.Mob!.SetLoc(GetTurf(2, 5));
            });
            await RunTicksWithTestClient(second.Instance, 10);
            await AssertViews((3, 2), (3, 2), "once its type changed");

            await Set(firstConnection, GetTurf(4, 4));
            await AssertViews((4, 4), (3, 2), "once the first is on another turf");
            await Set(secondConnection, firstConnection.Mob!);
            await AssertViews((4, 4), (2, 5), "once the second watches the first's mob");
            await Set(firstConnection, firstConnection.Mob!);
            await AssertViews((2, 5), (2, 5), "once the first is back on their mob");

            // The turf goes when the map gets smaller
            var mapManager = _server.ResolveDependency<IDreamMapManager>();
            var size = mapManager.Size;
            await _server.WaitPost(() => mapManager.SetWorldSize(size + (1, 0)));
            DreamObjectTurf removed = null!;
            await _server.WaitPost(() => removed = GetTurf(size.X + 1, 3));
            await Set(secondConnection, removed);
            await AssertViews((2, 5), (size.X + 1, 3), "once the second is on a new turf");
            await _server.WaitPost(() => mapManager.SetWorldSize(size));
            await RunTicksWithTestClient(second.Instance, 10);
            await _server.WaitAssertion(() => {
                Assert.That(secondConnection.Client!.GetVariable("eye"), Is.EqualTo(DreamValue.Null));
                Assert.That(secondConnection.Client!.GetVariable("bound_x"), Is.EqualTo(DreamValue.Null));
            });
            await Set(secondConnection, secondConnection.Mob!);
            await AssertViews((2, 5), (5, 5), "once the second is back on their mob");

            // A turf that's gone is null to DM code, wherever it's still referred to
            await _server.WaitPost(() => secondConnection.Client!.SetVariable("eye", new(removed)));
            await RunTicksWithTestClient(second.Instance, 10);
            await AssertViews((2, 5), null, "once the second is on a turf that's gone");
        } finally {
            await _server.WaitPost(() => firstConnection.Eye = firstConnection.Mob);
            await DisconnectTestClient(second);
        }
    }

    /// <summary>The turf in the middle of a client's view, or null if it's on nothing</summary>
    private static async Task<(int X, int Y)?> GetViewCenter(ClientIntegrationInstance client) {
        (int X, int Y)? center = null;
        await client.WaitPost(() => {
            if (client.ResolveDependency<IPlayerManager>().LocalEntity is not { } entity)
                return;

            var position = client.ResolveDependency<IEntityManager>().System<SharedTransformSystem>().GetMapCoordinates(entity);
            if (position.MapId != MapId.Nullspace)
                center = ((int)position.X, (int)position.Y);
        });

        return center;
    }

    private DreamObjectTurf GetTurf(int x, int y) {
        Assert.That(_server.ResolveDependency<IDreamMapManager>().TryGetTurfAt((x, y), 1, out var turf));
        return turf!;
    }

    private DreamObjectMovable CreateMovable(int x, int y) {
        var objectTree = _server.ResolveDependency<DreamObjectTree>();
        var movable = objectTree.CreateObject<DreamObjectMovable>(objectTree.Obj);
        movable.InitSpawn(new(new DreamValue(GetTurf(x, y))));
        return movable;
    }
}
