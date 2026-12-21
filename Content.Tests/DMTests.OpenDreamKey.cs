using System;
using NUnit.Framework;
using OpenDreamRuntime;
using OpenDreamRuntime.Objects.Types;
using Robust.Shared.Network;

namespace Content.Tests;

public sealed partial class DMTests {
    private const string NoKeyRefusal = "The server couldn't look up your account. Try again later.";

    /// <summary>
    /// Connects players to a world whose /world/opendream_key() answers by account name.
    /// A player plays as the key it gives, which IsBanned() is asked about, and one given no key can't join.
    /// </summary>
    [TestCase("Someone", null, "Someone")] // ..() keeps the account's name
    [TestCase("Linked", null, "Linked Key")]
    [TestCase("Sleeps", null, "Slept Key")]
    [TestCase("CrashesKeyed", null, "Crashed Key", true)] // Like IsBanned(), what . holds counts
    [TestCase("Banned", "Banned by host: banned as Banned Key", "Banned Key")]
    [TestCase("guest@Someone", null, "guest@Someone")] // What the engine calls players without an account
    [TestCase("Null", NoKeyRefusal, null)]
    [TestCase("EmptyText", NoKeyRefusal, null)]
    [TestCase("NoCkey", NoKeyRefusal, null)]
    [TestCase("Number", NoKeyRefusal, null)]
    [TestCase("Crashes", NoKeyRefusal, null, true)] // Not the account's name, which may be someone else's key
    [TestCase("Recurses", NoKeyRefusal, null, true)]
    public void OpenDreamKey(string name, string? expectedRefusal, string? expectedKey, bool throws = false) {
        RunIsBannedWorld(() => {
            var userId = new NetUserId(Guid.NewGuid());

            Assert.That(Connect(name, "10.0.0.1", userId), Is.EqualTo(expectedRefusal));
            Assert.That(_dreamMan.LastDMException != null, Is.EqualTo(throws));
            _dreamMan.LastDMException = null;

            Assert.That(RunTest("OpenDreamKeyLastCall").Returned, Is.EqualTo(new DreamValue($"{userId}|{name}")));
            Assert.That(RunTest("OpenDreamKeyLastBanCheck").Returned,
                Is.EqualTo(expectedKey == null ? DreamValue.Null : new DreamValue(expectedKey)));
        }, "world_opendream_key.dm");
    }

    /// <summary>
    /// A player on the server's own computer gets a key too, though BYOND doesn't ask IsBanned() about them
    /// </summary>
    [Test]
    public void OpenDreamKeyForLocalhost() {
        RunIsBannedWorld(() => {
            var userId = new NetUserId(Guid.NewGuid());

            Assert.That(Connect("Null", "127.0.0.1", userId), Is.EqualTo(NoKeyRefusal));
            Assert.That(RunTest("OpenDreamKeyLastCall").Returned, Is.EqualTo(new DreamValue($"{userId}|Null")));
            Assert.That(RunTest("OpenDreamKeyLastBanCheck").Returned, Is.EqualTo(DreamValue.Null));
        }, "world_opendream_key.dm");
    }

    /// <summary>
    /// client.opendream_user_id is the account's ID, and client.opendream_account_created the UTC day the account was made
    /// </summary>
    [Test]
    public void OpenDreamKeyClientVars() {
        RunIsBannedWorld(() => {
            var userId = new NetUserId(Guid.NewGuid());

            // The auth server's time, as the engine gets it: "2020-10-22T23:30:00-05:00" in the server's time zone
            var created = new DateTimeOffset(2020, 10, 22, 23, 30, 0, TimeSpan.FromHours(-5)).LocalDateTime;
            Assert.That(ClientVars(new DreamConnection("Linked Key", userId), created),
                Is.EqualTo($"Linked Key|linkedkey|{userId}|2020-10-23"));

            // Guests and players on a server without auth have no creation date
            Assert.That(ClientVars(new DreamConnection("guest@Someone", userId), null),
                Is.EqualTo($"guest@Someone|guest@someone|{userId}|null"));
        }, "world_opendream_key.dm");

        string? ClientVars(DreamConnection connection, DateTime? created) {
            typeof(DreamConnection).GetProperty(nameof(DreamConnection.AccountCreated))!.SetValue(connection, created);
            var client = new DreamObjectClient(_objectTree.Client.ObjectDefinition, connection, null, null);

            try {
                client.InitSpawn(new());

                var (success, returned, exception) = RunTest("OpenDreamKeyClientVars", new DreamValue(client));
                Assert.That(success, $"{exception}");
                return returned?.Stringify();
            } finally {
                client.Delete();
            }
        }
    }
}
