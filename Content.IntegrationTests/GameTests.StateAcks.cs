using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenDreamRuntime;
using OpenDreamRuntime.Map;
using OpenDreamRuntime.Objects;
using Robust.Client.GameStates;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests;

public sealed partial class GameTests {
    /// <summary>
    /// A client that acks nothing for a while is sent a changed turf until a state is sent reliably, and not again after it.
    /// When many turfs changed, those states are too big to arrive any other way, so it never ended.
    /// </summary>
    [Test]
    public async Task ReliableStateEndsResending() {
        const int ticksWithoutAcks = 70;

        await RunTicksSync(_client, _server, 10);

        var turfs = NetEntity.Invalid; // The entity with every turf of the z-level
        var resent = new List<bool>(); // For each state, whether the turfs were in it
        void OnStateApplied(GameStateAppliedArgs args) {
            resent.Add(args.AppliedState.EntityStates.Value.Any(entity => entity.NetEntity == turfs));
        }

        await _client.WaitPost(() => _client.ResolveDependency<IClientGameStateManager>().GameStateApplied += OnStateApplied);
        try {
            await _server.WaitAssertion(() => {
                var mapManager = _server.ResolveDependency<IDreamMapManager>();

                turfs = _server.ResolveDependency<IEntityManager>().GetNetEntity(mapManager.GetZLevelEntity(1));
                Assert.That(mapManager.TryGetTurfAt((3, 3), 1, out var turf));
                turf!.SetVariable("icon_state", new DreamValue("resent"));
            });

            await _server.WaitRunTicks(ticksWithoutAcks); // The client only acks what it gets while it's running
            await _client.WaitRunTicks(ticksWithoutAcks + 10);
        } finally {
            await _client.WaitPost(() => _client.ResolveDependency<IClientGameStateManager>().GameStateApplied -= OnStateApplied);
            await RunTicksSync(_client, _server, 10);
        }

        TestContext.Out.WriteLine(string.Concat(resent.Select(tiles => tiles ? '1' : '0')));
        Assert.That(resent, Has.Count.GreaterThanOrEqualTo(ticksWithoutAcks - 5));
        Assert.That(resent, Has.Some.True);
        Assert.That(resent.TakeLast(20), Is.All.False);
    }
}
