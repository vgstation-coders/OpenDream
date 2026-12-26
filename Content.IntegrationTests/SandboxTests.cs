using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using Robust.Shared.ContentPack;
using Robust.Shared.Log;
using Robust.UnitTesting;
using Serilog.Events;

namespace Content.IntegrationTests;

/// <summary>
/// Runs the client sandbox's type check on the content assemblies a player's client loads.
/// </summary>
/// <remarks>
/// A real client type-checks every content assembly against RobustToolbox's Sandbox.yml at startup,
/// and exits if any of them uses an API the sandbox doesn't allow. The other integration tests
/// load content through TestingModLoader, which skips that check, so without this test a forbidden
/// call only shows up when a player's client refuses to start.
///
/// Run it without code coverage. Collecting coverage (dotnet test --collect) rewrites the test's copies of the
/// assemblies and adds coverlet's hit tracker, which uses file, thread and AppDomain APIs the sandbox forbids,
/// so the check would fail on code clients never get. CI runs these tests in a step of their own, without coverage.
/// </remarks>
[TestFixture]
public sealed class SandboxTests : ContentIntegrationTest {
    [Test]
    [TestCase(typeof(OpenDreamShared.EntryPoint))]
    [TestCase(typeof(OpenDreamClient.EntryPoint))]
    public async Task ClientAssemblyPassesSandbox(Type entryPoint) {
        var assembly = entryPoint.Assembly;
        Assert.That(assembly.GetTypes().Any(type => type.Namespace == "Coverlet.Core.Instrumentation.Tracker"), Is.False,
            $"{assembly.GetName().Name} has been instrumented for code coverage, which the sandbox rejects. Run this test without --collect.");

        var client = StartClient();
        await client.WaitIdleAsync();

        // The type checker logs each violation as an error and only throws once it has checked the whole assembly.
        // Collect them, and stop the first error from failing the test, so the failure lists every violation.
        var errors = new ErrorCollector();
        client.ResolveDependency<ILogManager>().GetSawmill("res.typecheck").AddHandler(errors);
        await client.WaitPost(() => client.CfgMan.SetCVar(RTCVars.FailureLogLevel, LogLevel.Fatal));

        try {
            await client.CheckSandboxed(assembly);
        } catch (TypeCheckFailedException) {
            Assert.Fail($"{assembly.GetName().Name} failed the client sandbox's type check, so clients would refuse to load it:\n" +
                        string.Join('\n', errors.Messages));
        }

        Assert.That(errors.Messages, Is.Empty, $"{assembly.GetName().Name} passed the sandbox's type check but logged errors");
    }

    internal sealed class ErrorCollector : ILogHandler {
        public readonly ConcurrentQueue<string> Messages = new();

        public void Log(string sawmillName, LogEvent message) {
            if (message.Level >= LogEventLevel.Error)
                Messages.Enqueue(message.RenderMessage());
        }
    }
}
