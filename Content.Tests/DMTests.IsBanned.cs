using System;
using System.IO;
using System.Net;
using NUnit.Framework;
using OpenDreamRuntime;
using OpenDreamRuntime.Objects;
using OpenDreamRuntime.Objects.Types;
using Robust.Shared.IoC;
using Robust.Shared.Network;
using Robust.Shared.Timing;

namespace Content.Tests;

public sealed partial class DMTests {
    [Dependency] private IGameTiming _gameTiming = default!;

    /// <summary>
    /// Connects players to a world whose IsBanned() answers by key.
    /// What each answer does was measured with real BYOND servers, 516.1690.
    /// </summary>
    [TestCase("Null", null)]
    [TestCase("Zero", null)]
    [TestCase("EmptyText", null)]
    [TestCase("One", "Access denied.")]
    [TestCase("Text", "Access denied.")]
    [TestCase("EmptyList", "Access denied.")]
    [TestCase("ReasonOnly", "Access denied.")]
    [TestCase("Message", "Banned by host: a message")]
    [TestCase("Desc", "Banned by host: Reason: Griefing & more\nAppeal at https://example.com")]
    [TestCase("EmptyMessage", "Banned by host: a desc")]
    [TestCase("Login", null)]
    [TestCase("LoginZero", "Banned by host: a message")]
    [TestCase("Sleeps", null)]
    [TestCase("SleepsBanned", "Banned by host: a message")]
    [TestCase("Crashes", null, true)]
    [TestCase("CrashesBanned", "Banned by host: a message", true)]
    [TestCase("Recurses", null, true)]
    [TestCase("guest@Someone", null)] // What the engine calls players without an account
    public void IsBanned(string key, string? expectedRefusal, bool throws = false) {
        RunIsBannedWorld(() => {
            Assert.That(Connect(key, "10.0.0.1"), Is.EqualTo(expectedRefusal));
            Assert.That(_dreamMan.LastDMException != null, Is.EqualTo(throws));

            // It's asked again when the player reconnects
            Assert.That(Connect(key, "10.0.0.1"), Is.EqualTo(expectedRefusal));
            _dreamMan.LastDMException = null;
            Assert.That(RunTest("IsBannedCalls").Returned, Is.EqualTo(new DreamValue(2)));
        });
    }

    /// <summary>
    /// A world without an IsBanned() of its own checks the bans it made with SetConfig()
    /// </summary>
    [Test]
    public void IsBannedDefaultProc() {
        RunIsBannedWorld(() => {
            Assert.That(Connect("Banned", "10.0.0.1"), Is.Null);
            RunTest("IsBannedSetBans");

            try {
                Assert.That(Connect("Banned", "10.0.0.1"), Is.EqualTo("Banned by host: a message"));
                Assert.That(Connect("Someone", "10.0.0.2"), Is.EqualTo("Banned by host: an address"));
                Assert.That(Connect("Someone", "::ffff:10.0.0.2"), Is.EqualTo("Banned by host: an address")); // What net.dualstack makes of it
                Assert.That(Connect("Someone", "10.0.0.3"), Is.Null);
            } finally {
                RunTest("IsBannedClearBans");
            }

            Assert.That(_dreamMan.LastDMException, Is.Null);
        }, "world_isbanned_default_login.dm");
    }

    /// <summary>
    /// A message too long for the one packet it's sent in would never reach the player
    /// </summary>
    [Test]
    public void IsBannedLongMessage() {
        RunIsBannedWorld(() => {
            var refusal = Connect("LongMessage", "10.0.0.1");

            Assert.That(refusal, Does.StartWith("Banned by host: startstart").And.EndsWith("..."));
            Assert.That(refusal, Has.Length.LessThan(1100));
        });
    }

    /// <summary>
    /// BYOND lets players on the server's own computer in without asking
    /// </summary>
    [TestCase("127.0.0.1")]
    [TestCase("::ffff:127.0.0.1")]
    [TestCase("::1")]
    public void IsBannedNotCalledForLocalhost(string address) {
        RunIsBannedWorld(() => {
            Assert.That(Connect("One", address), Is.Null);
            Assert.That(RunTest("IsBannedCalls").Returned, Is.EqualTo(new DreamValue(0)));
        });
    }

    /// <summary>
    /// A world that bans by computer_id, or that refuses players without one, must get the one the player's client has
    /// </summary>
    [Test]
    public void IsBannedSameComputerIdAsClient() {
        RunIsBannedWorld(() => {
            Assert.That(Connect("Someone", "10.0.0.1"), Is.Null);

            var client = new DreamObjectClient(_objectTree.Client.ObjectDefinition, new DreamConnection("Someone"), null, null);
            try {
                client.InitSpawn(new());

                var (success, returned, exception) = RunTest("IsBannedClientTest", new DreamValue(client));
                Assert.That(success && returned?.IsTruthy() is true, $"{exception}");
            } finally {
                client.Delete();
            }
        });
    }

    /// <summary>
    /// A sticky ban, which an IsBanned() that calls ..() gets from the engine
    /// </summary>
    [Test]
    public void IsBannedSticky() {
        RunIsBannedWorld(() => {
            Assert.That(Connect("Stuck", "10.0.0.1"), Is.Null);
            RunTest("IsBannedSticky");

            try {
                Assert.That(Connect("Stuck", "10.0.0.1"), Is.EqualTo("Banned by host: stuck message"));
                Assert.That(Connect("Evader", "10.0.0.1"), Is.EqualTo("Banned by host: stuck message"));
                Assert.That(Connect("Someone", "10.0.0.2"), Is.Null);
            } finally {
                RunTest("IsBannedUnstick");
            }

            Assert.That(Connect("Stuck", "10.0.0.1"), Is.Null);
        });
    }

    /// <summary>
    /// Does what the server's network manager does with a new connection
    /// </summary>
    /// <returns>What the player is told, if they're refused</returns>
    private string? Connect(string name, string address, NetUserId? userId = null) {
        var args = new NetConnectingArgs(
            new NetUserData(userId ?? new NetUserId(Guid.NewGuid()), name),
            new IPEndPoint(IPAddress.Parse(address), 1234),
            LoginType.Guest);
        var task = _dreamMan.HandleConnecting(args);

        for (var i = 0; i < 100 && !task.IsCompleted; i++) {
            _gameTiming.CurTick = new GameTick(_gameTiming.CurTick.Value + 1); // For the procs that sleep
            _dreamMan.Update();
            _taskManager.ProcessPendingTasks();
        }

        Assert.That(task.IsCompleted, "The player was left waiting");
        task.GetAwaiter().GetResult();
        return args.DenyReason;
    }

    private void RunIsBannedWorld(Action test, string world = "world_isbanned_login.dm") {
        string initialDirectory = Directory.GetCurrentDirectory();
        string? compiledFile = Compile(new DMCompiler.DMCompiler(), Path.Join(initialDirectory, TestsDirectory, "Builtins", world));

        try {
            Assert.That(compiledFile is not null && _dreamMan.LoadJson(compiledFile), "Failed to load the world");
            _dreamMan.LastDMException = null;
            _dreamMan.StartWorld();

            test();
        } finally {
            GC.Collect();
            _dreamMan.Update();
            Cleanup(compiledFile);
            Directory.SetCurrentDirectory(initialDirectory);
        }
    }
}
