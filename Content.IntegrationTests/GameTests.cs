using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenDreamClient.Rendering;
using OpenDreamRuntime;
using OpenDreamRuntime.Map;
using OpenDreamRuntime.Objects;
using OpenDreamRuntime.Objects.Types;
using OpenDreamShared.Rendering;
using Robust.Client.Player;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests;

/// <summary>
/// Tests of a server and a client connected to it
/// </summary>
[TestFixture]
[Parallelizable(ParallelScope.Self)] // The tests share one server, as a process can't start a second
public sealed partial class GameTests : ContentIntegrationTest {
    private ClientIntegrationInstance _client;
    private ServerIntegrationInstance _server;

    [OneTimeSetUp]
    public async Task Connect() {
        (_client, _server) = await StartConnectedServerClientPair();
    }

    /// <summary>
    /// Tests to make sure the IntegrationTest project does not runtime.
    /// </summary>
    [Test]
    public async Task NoRuntimesTest() {
        await RunTicksSync(_client, _server, 1000);
        Assert.That(_server.IsAlive);
        var manager = _server.ResolveDependency<DreamManager>();
        if(manager.LastDMException is not null) {
            Assert.Fail($"Runtime occurred on server boot: {manager.LastDMException}");
        }
    }

    /// <summary>
    /// A client sees with its mob's sight, see_invisible and see_in_dark, wherever client.eye is.
    /// It saw with the eye's, so X-ray vision and mesons went off while crawling through pipes, and an AI had none of its own.
    /// </summary>
    [TestCase(false, TestName = "SeesWithMobsSight_EyeOnObj")]
    [TestCase(true, TestName = "SeesWithMobsSight_EyeOnOtherMob")]
    public async Task SeesWithMobsSight(bool eyeIsMob) {
        var sight = SightFlags.SeeTurfs | (eyeIsMob ? SightFlags.SeeMobs : SightFlags.SeeObjs);
        var seeInvisible = eyeIsMob ? 35 : 25;
        var mobEntity = NetEntity.Invalid;
        var eyeEntity = NetEntity.Invalid;

        var connection = _server.ResolveDependency<DreamManager>().Connections.Single(c => c.Session != null);
        await _server.WaitAssertion(() => {
            var objectTree = _server.ResolveDependency<DreamObjectTree>();
            var entityManager = _server.ResolveDependency<IEntityManager>();

            Assert.That(_server.ResolveDependency<IDreamMapManager>().TryGetTurfAt((3, 3), 1, out var turf));
            var eye = objectTree.CreateObject<DreamObjectMovable>(eyeIsMob ? objectTree.Mob : objectTree.Obj);
            eye.InitSpawn(new(new DreamValue(turf!)));
            connection.Eye = eye;
            connection.Mob!.SetLoc(null);

            mobEntity = entityManager.GetNetEntity(connection.Mob.Entity);
            eyeEntity = entityManager.GetNetEntity(eye.Entity);
        });

        // The mob is nowhere near the eye, so the client only gets changes to it because it's the client's mob
        await RunTicksSync(_client, _server, 10);
        await _server.WaitPost(() => {
            connection.Mob!.SetVariable("sight", new((int)sight));
            connection.Mob.SetVariable("see_invisible", new(seeInvisible));
            connection.Mob.SetVariable("see_in_dark", new(6));
        });

        await RunTicksSync(_client, _server, 10);
        await _client.WaitAssertion(() => {
            var entityManager = _client.ResolveDependency<IEntityManager>();
            var eye = _client.ResolveDependency<IPlayerManager>().LocalEntity;
            var mob = entityManager.System<ClientMobSystem>().Mob;

            Assert.Multiple(() => {
                Assert.That(entityManager.GetNetEntity(eye), Is.EqualTo(eyeEntity));
                Assert.That(entityManager.GetNetEntity(mob), Is.EqualTo(mobEntity));
            });

            Assert.That(entityManager.TryGetComponent(mob, out DreamMobSightComponent mobSight));
            Assert.Multiple(() => {
                Assert.That(mobSight.Sight, Is.EqualTo(sight));
                Assert.That(mobSight.SeeInvisibility, Is.EqualTo(seeInvisible));
                Assert.That(mobSight.SeeInDark, Is.EqualTo(6));
            });
        });
    }
}
