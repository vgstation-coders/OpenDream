#nullable enable
using System.Threading.Tasks;
using NUnit.Framework;
using OpenDreamRuntime;

namespace Content.IntegrationTests;

public sealed partial class GameTests {
    /// <summary>
    /// A player whose mob or client is deleted is disconnected at once, as in BYOND. When they join again, they get the mob
    /// that has their key. See Tests/del_player.dm.
    /// </summary>
    [TestCase("mob", "old deleted with a client, held deleted, client leaves no mob, then no client, can't set client.mob", "late")]
    [TestCase("mob in a box", "old deleted with a client, held deleted, client leaves no mob, then no client, can't set client.mob", "late")]
    [TestCase("client", "client leaves old, old out, then no client", "old")]
    public async Task DeletedPlayerLeaves(string what, string expected, string nextMob) {
        var client = await ConnectTestClient("DeletedPlayer");
        try {
            var connection = await GetTestConnection("DeletedPlayer");
            Assert.That(connection, Is.Not.Null);

            var steps = await CallTestProc("del_player", new(connection!.Client), new(what));
            Assert.That(steps, Is.EqualTo(new DreamValue(expected)));
            Assert.Multiple(() => {
                Assert.That(connection.Session, Is.Null);
                Assert.That(connection.Client, Is.Null);
                Assert.That(connection.Mob, Is.Null);
            });

            await RunTicksWithTestClient(client.Instance, 10);
            Assert.That(client.InGame, Is.False);
        } finally {
            await DisconnectTestClient(client);
        }

        await CallTestProc("get_del_player_steps");
        client = await ConnectTestClient("DeletedPlayer");
        try {
            Assert.That(client.InGame);
            Assert.That(await CallTestProc("get_del_player_steps"), Is.EqualTo(new DreamValue($"{nextMob} in")));
        } finally {
            await DisconnectTestClient(client);
        }
    }

    /// <summary>
    /// A game can delete the client in its New(), as vgstation13 does with banned players, or the mob in its Login()
    /// </summary>
    [Test]
    public async Task PlayerDeletedWhileJoining([Values("DeletedInNew", "DeletedInLogin")] string name) {
        var client = await ConnectTestClient(name);
        try {
            Assert.That(client.InGame, Is.False);
            Assert.That(await GetTestConnection(name), Is.Null);
        } finally {
            await DisconnectTestClient(client);
        }
    }

    /// <summary>
    /// A player stays if the mob's Del(), or that of what it holds, gives them another one. They also stay if it's
    /// client.mob that's deleted: del() sets that to null first, which takes them out of the mob.
    /// </summary>
    [TestCase("mob that saves its player",
        "old deleted with a client, old out, new in, held deleted, then new")]
    [TestCase("mob with a thing that saves its player",
        "old deleted with a client, held deleted, old out, new in, then new")]
    [TestCase("client.mob", "old out, old deleted with no client, held deleted, then no mob")]
    public async Task PlayerOutlivesMob(string what, string expected) {
        var client = await ConnectTestClient("SavedPlayer");
        try {
            var connection = await GetTestConnection("SavedPlayer");
            Assert.That(connection, Is.Not.Null);

            var steps = await CallTestProc("del_player", new(connection!.Client), new(what));
            Assert.That(steps, Is.EqualTo(new DreamValue(expected)));

            await RunTicksWithTestClient(client.Instance, 10);
            Assert.That(client.InGame);

            steps = await CallTestProc("del_player_new_mob", new DreamValue(connection.Client));
            Assert.That(steps, Is.EqualTo(new DreamValue(what == "client.mob" ? "new in" : "new out, new in")));
        } finally {
            await DisconnectTestClient(client);
        }
    }
}
