#nullable enable
using System.Threading.Tasks;
using NUnit.Framework;
using OpenDreamRuntime;

namespace Content.IntegrationTests;

public sealed partial class GameTests {
    /// <summary>
    /// A player who's away comes back to the one mob that has their key, in any spelling. The mob that had it before
    /// loses it, without a Logout(). See Tests/mob_keys.dm.
    /// </summary>
    [TestCase("another key", "nothing; old null; new Key_Mover", "new in")]
    [TestCase("another ckey", "nothing; old null; new keymover", "new in")]
    [TestCase("another in capitals", "nothing; old null; new KEY_MOVER", "new in")]
    [TestCase("another ckey, old one deleted", "old deleted with no client; new keymover", "new in")]
    [TestCase("another key, then back", "nothing; old Key_Mover; new null", "old in")]
    [TestCase("own ckey", "nothing; old Key_Mover; new null", "old in")]
    [TestCase("own key with an @", "nothing; old @Key_Mover; new null", "")]
    [TestCase("null", "nothing; old null; new null", "")]
    [TestCase("key of its type", "nothing; old null; typed key null", "typed in")]
    [TestCase("mob that's being deleted", "tied deleted with no client; old Key_Mover; new null", "old in")]
    public async Task AwayPlayerComesBackToTheirKey(string what, string expected, string nextMob) {
        var client = await ConnectTestClient("Key_Mover");
        try {
            var connection = await GetTestConnection("Key_Mover");
            Assert.That(connection, Is.Not.Null);
            await CallTestProc("start_mob_keys", new DreamValue(connection!.Client));
        } finally {
            await DisconnectTestClient(client);
        }

        var result = await CallTestProc("give_mob_key", DreamValue.Null, new("Key_Mover"), new(what));
        client = await ConnectTestClient("Key_Mover");
        try {
            var steps = await CallTestProc("end_mob_keys");
            Assert.Multiple(() => {
                Assert.That(result, Is.EqualTo(new DreamValue(expected)));
                Assert.That(steps, Is.EqualTo(new DreamValue(nextMob)));
            });
        } finally {
            await DisconnectTestClient(client);
        }
    }

    /// <summary>
    /// A player who's here moves with their key, and has to leave if their mob gets another key or none
    /// </summary>
    [TestCase("another key", "old out, new in; old null; new Key_Mover", true)]
    [TestCase("own ckey", "nothing; old Key_Mover; new null", true)]
    [TestCase("key of its type", "nothing; old Key_Mover; typed null null", true)]
    [TestCase("mob that's being deleted", "tied deleted with no client; old Key_Mover; new null", true)]
    [TestCase("own key with an @", "client leaves no mob, old out; old @Key_Mover; new null", false)]
    [TestCase("null", "client leaves no mob, old out; old null; new null", false)]
    public async Task PresentPlayerFollowsTheirKey(string what, string expected, bool stays) {
        var client = await ConnectTestClient("Key_Mover");
        try {
            var connection = await GetTestConnection("Key_Mover");
            Assert.That(connection, Is.Not.Null);
            await CallTestProc("start_mob_keys", new DreamValue(connection!.Client));

            var result = await CallTestProc("give_mob_key", new(connection.Client), new("Key_Mover"), new(what));
            Assert.That(result, Is.EqualTo(new DreamValue(expected)));
            await RunTicksWithTestClient(client.Instance, 10);
            Assert.That(client.InGame, Is.EqualTo(stays));
        } finally {
            await DisconnectTestClient(client);
            await CallTestProc("end_mob_keys");
        }
    }
}
