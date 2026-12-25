#nullable enable
using System.Threading.Tasks;
using NUnit.Framework;
using OpenDreamRuntime;

namespace Content.IntegrationTests;

public sealed partial class GameTests {
    /// <summary>
    /// A player whose mob is deleted, by itself or along with what it was in, can still get a new one and leave.
    /// The deleted mob has no Logout(), as in BYOND. See Tests/del_contents.dm.
    /// </summary>
    [Test]
    public async Task PlayerWithDeletedMob([Values] bool inBox) {
        var client = await ConnectTestClient("DeletedMob");
        try {
            var connection = await GetTestConnection("DeletedMob");
            Assert.That(connection, Is.Not.Null);

            var place = inBox ? "nowhere" : "somewhere";
            var steps = await CallTestProc("del_contents_player", new(connection!.Client), new("first"), new(inBox ? 1 : 0));
            Assert.That(steps, Is.EqualTo(new DreamValue($"first in, first {place} 0")));

            steps = await CallTestProc("del_contents_player", new(connection.Client), new("second"), new(inBox ? 1 : 0));
            Assert.That(steps, Is.EqualTo(new DreamValue($"second in, second {place} 0")));

            await _server.WaitPost(connection.HandleDisconnection);
            Assert.That(connection.Mob, Is.Null);
        } finally {
            await DisconnectTestClient(client);
        }
    }
}
