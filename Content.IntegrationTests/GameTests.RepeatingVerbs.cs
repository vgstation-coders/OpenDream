#nullable enable
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenDreamClient;
using OpenDreamRuntime;
using OpenDreamRuntime.Map;
using OpenDreamRuntime.Objects;
using OpenDreamRuntime.Objects.Types;
using OpenDreamShared.Dream;
using Robust.Client;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests;

public sealed partial class GameTests {
    /// <summary>
    /// A verb that one player holds down but can't run anymore doesn't stop the verbs that other players hold down.
    /// See Tests/repeating_verbs.dm.
    /// </summary>
    [Test]
    public async Task BlockedRepeatingVerbLeavesOthers([Values("lost", "deleted")] string what) {
        var players = await ConnectRepeatingPlayers();
        try {
            foreach (var player in players)
                await StartRepeating(player.Client, "hold_mob", player.Mob);

            // Each in turn, as the server goes through the players in no particular order
            foreach (var (blocked, other) in new[] { (players[0], players[1]), (players[1], players[0]) }) {
                var held = await StartRepeating(blocked.Client, "hold_thing", blocked.Thing); // The one held down last is what runs
                await RunTicksWithRepeatingPlayers(players, 3);
                Assert.That(await CountRuns(players, blocked.Thing, 5), Is.EqualTo(5));
                Assert.That(await CountRuns(players, other.Mob, 5), Is.EqualTo(5));

                await CallTestProc("repeating_verbs_stop", new DreamValue(blocked.Thing), new DreamValue(what));
                Assert.That(await CountRuns(players, other.Mob, 5), Is.EqualTo(5));

                await StopRepeating(blocked.Client, held);
                await RunTicksWithRepeatingPlayers(players, 3);
                Assert.That(await CountRuns(players, blocked.Mob, 5), Is.EqualTo(5));
            }
        } finally {
            foreach (var player in players)
                await DisconnectTestClient(player.Client);
        }
    }

    /// <summary>
    /// A verb that's held down can disconnect its player, while the server is going through the players
    /// </summary>
    [Test]
    public async Task RepeatingVerbDisconnectsPlayer([Values(0, 1)] int who) {
        var players = await ConnectRepeatingPlayers();
        try {
            var (leaver, other) = (players[who], players[1 - who]);
            await StartRepeating(players[0].Client, who == 0 ? "hold_thing" : "hold_mob", who == 0 ? leaver.Thing : other.Mob);
            await StartRepeating(players[1].Client, who == 1 ? "hold_thing" : "hold_mob", who == 1 ? leaver.Thing : other.Mob);
            await RunTicksWithRepeatingPlayers(players, 3);

            await CallTestProc("repeating_verbs_stop", new DreamValue(leaver.Thing), new DreamValue("leaves"));
            Assert.That(await CountRuns(players, other.Mob, 5), Is.EqualTo(5));
            await RunTicksWithRepeatingPlayers(players, 10);
            Assert.That(leaver.Client.InGame, Is.False);
        } finally {
            foreach (var player in players)
                await DisconnectTestClient(player.Client);
        }
    }

    /// <summary>
    /// A verb that's held down runs after the sleeping procs that wake in the same tick and world.Tick(), as in BYOND. One
    /// that waits for a spawn() runs again in the tick that ends in, and took a tick longer. What it does after a spawn(0)
    /// or sleep(0) is still in the same tick. See Tests/repeating_verbs.dm.
    /// </summary>
    [Test]
    public async Task RepeatingVerbRunsAfterSleepersAndTick() {
        var client = await ConnectTestClient("RepeatsWaiting");
        try {
            var mob = await GiveRepeatingMob("RepeatsWaiting");
            await RunTicksWithTestClient(client.Instance, 10);

            await CallTestProc("repeating_verbs_watch", new DreamValue(mob));
            await StartRepeating(client, "hold_waiting", mob);
            await RunTicksWithTestClient(client.Instance, 15);
            await _server.WaitAssertion(() => {
                Assert.That(mob.GetVariable("order"), Is.EqualTo(new DreamValue("sleeper, Tick, spawn in Tick, verb")));
                Assert.That(mob.GetVariable("wait"), Is.EqualTo(new DreamValue(3)));
                Assert.That(mob.GetVariable("deferred"), Is.EqualTo(new DreamValue("spawn 0, sleep 0")));
            });
        } finally {
            await DisconnectTestClient(client);
        }
    }

    /// <summary>
    /// A held verb that its player can't run anymore doesn't stop the verb that another player holds.
    /// </summary>
    [Test]
    public async Task BlockedRepeatingVerbTest() {
        var secondClient = StartClient();
        await secondClient.Connect(_server);
        await RunTicksWithTestClient(secondClient, 10);

        var players = _server.ResolveDependency<DreamManager>().Connections
            .Where(connection => connection.Session != null).Select(connection => connection.Client!).ToArray();
        var countRuns = players[0].GetProc("count_runs");

        try {
            foreach (var client in new[] { _client, secondClient }) {
                await client.WaitPost(() =>
                    client.System<ClientVerbSystem>().StartRepeatingVerb(ClientObjectReference.Client, countRuns.VerbId!.Value));
                await RunTicksWithTestClient(secondClient, 10);
            }

            // The server goes through the players in no particular order, so block each of them in turn
            foreach (var (blocked, other) in new[] { (players[0], players[1]), (players[1], players[0]) }) {
                await _server.WaitPost(() => {
                    blocked.ClientVerbs.Remove(new DreamValue(countRuns));
                    blocked.SetVariable("runs", new DreamValue(0));
                    other.SetVariable("runs", new DreamValue(0));
                });
                await RunTicksWithTestClient(secondClient, 5);
                await _server.WaitPost(() => blocked.ClientVerbs.Add(new DreamValue(countRuns)));

                Assert.That(blocked.GetVariable("runs").MustGetValueAsInteger(), Is.Zero, "The blocked player's verb still ran");
                Assert.That(other.GetVariable("runs").MustGetValueAsInteger(), Is.Positive, "The other player's verb stopped");
            }
        } finally {
            await _client.WaitPost(() =>
                _client.System<ClientVerbSystem>().StopRepeatingVerb(ClientObjectReference.Client, countRuns.VerbId!.Value));
            await secondClient.WaitPost(() => secondClient.ResolveDependency<IBaseClient>().DisconnectFromServer("Test ended"));
            await RunTicksWithTestClient(secondClient, 10);
        }
    }

    private sealed record RepeatingPlayer(KeyTestClient Client, DreamObjectMob Mob, DreamObjectMovable Thing);

    private async Task<RepeatingPlayer[]> ConnectRepeatingPlayers() {
        string[] names = ["RepeatsOne", "RepeatsTwo"];
        var players = new RepeatingPlayer[names.Length];

        for (var i = 0; i < names.Length; i++) {
            var client = await ConnectTestClient(names[i]);
            var mob = await GiveRepeatingMob(names[i]);
            DreamObjectMovable thing = null!;
            await _server.WaitPost(() => thing = CreateMovable("/obj/repeats", mob));
            players[i] = new(client, mob, thing);
        }

        await RunTicksWithRepeatingPlayers(players, 10);
        return players;
    }

    private async Task RunTicksWithRepeatingPlayers(RepeatingPlayer[] players, int ticks) {
        for (var i = 0; i < ticks; i++) {
            await RunTicksSync(_client, _server, 1);
            foreach (var player in players)
                await player.Client.Instance.WaitRunTicks(1);
        }
    }

    /// <summary>How many times a verb that adds to this object's "runs" runs in this many ticks</summary>
    private async Task<float> CountRuns(RepeatingPlayer[] players, DreamObject counter, int ticks) {
        var before = await GetRuns(counter);
        await RunTicksWithRepeatingPlayers(players, ticks);
        return await GetRuns(counter) - before;
    }

    private async Task<DreamObjectMob> GiveRepeatingMob(string name) {
        var connection = await GetTestConnection(name);
        Assert.That(connection, Is.Not.Null);

        DreamObjectMob? mob = null;
        await _server.WaitAssertion(() => {
            Assert.That(_server.ResolveDependency<IDreamMapManager>().TryGetTurfAt((3, 3), 1, out var turf));
            mob = (DreamObjectMob)CreateMovable("/mob/repeats", turf!);
            connection!.Mob = mob;
        });
        return mob!;
    }

    /// <summary>Does what holding down a key of a +REP macro does</summary>
    private async Task<(ClientObjectReference Src, int Id)> StartRepeating(KeyTestClient client, string verb, DreamObjectMovable src) {
        (ClientObjectReference Src, int Id) held = default;
        await client.Instance.WaitAssertion(() => {
            var verbSystem = client.Instance.ResolveDependency<IEntityManager>().System<ClientVerbSystem>();
            var found = verbSystem.FindVerbWithCommandName(verb);
            Assert.That(found, Is.Not.Null);
            Assert.That(found!.Value.Src.Entity, Is.EqualTo(GetNetEntity(src)));
            held = (found.Value.Src, found.Value.Id);
            verbSystem.StartRepeatingVerb(held.Src, held.Id);
        });
        return held;
    }

    /// <summary>Does what letting go of that key does</summary>
    private static Task StopRepeating(KeyTestClient client, (ClientObjectReference Src, int Id) held) =>
        client.Instance.WaitPost(() => client.Instance.ResolveDependency<IEntityManager>().System<ClientVerbSystem>()
            .StopRepeatingVerb(held.Src, held.Id));

    private async Task<float> GetRuns(DreamObject counter) {
        var runs = 0f;
        await _server.WaitPost(() => runs = counter.GetVariable("runs").MustGetValueAsFloat());
        return runs;
    }
}
