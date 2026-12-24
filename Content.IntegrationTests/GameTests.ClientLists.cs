using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenDreamClient.Rendering;
using OpenDreamRuntime;
using OpenDreamRuntime.Map;
using OpenDreamRuntime.Objects;
using OpenDreamRuntime.Objects.Types;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests;

public sealed partial class GameTests {
    /// <summary>
    /// client.screen and client.images hold everything once however often it's added, let go of what's deleted, and the client
    /// draws what they hold. A HUD that was added again without being removed stayed in the list when it was. See Tests/client_lists.dm.
    /// </summary>
    [Test]
    public async Task ClientListsHoldEverythingOnce([Values] bool images) {
        DreamConnection connection = null;
        DreamObjectMovable test = null;
        DreamObjectTurf turf = null, otherTurf = null;
        await _server.WaitAssertion(() => {
            var mapManager = _server.ResolveDependency<IDreamMapManager>();
            connection = _server.ResolveDependency<DreamManager>().Connections.Single(c => c.Session != null);

            Assert.That(mapManager.TryGetTurfAt((3, 3), 1, out turf));
            Assert.That(mapManager.TryGetTurfAt((2, 3), 1, out otherTurf));
            connection.Mob = (DreamObjectMob)CreateMovable("/mob/test", turf);
            connection.Eye = connection.Mob;

            test = CreateMovable("/obj/client_lists", null);
            using var steps = test.SpawnProc("do_steps", null, new(connection.Client), images ? DreamValue.True : DreamValue.False, new(turf));
            Assert.That(steps.MustGetValueAsString().Split('\n'), Is.EqualTo(new[] {
                "add twice: a",
                "add a list: a,b,c",
                "combine: a,b,c,d",
                "remove: b,c,d",
                "add again: b,c,d,a",
                "insert: c,d,a,b",
                "cut: ",
                "assign: a,b,c",
                "delete: a,c"
            }));
        });

        try {
            await AssertDrawn(turf, 2);

            // Something added twice is gone from both once it's removed
            await _server.WaitPost(() => test.SpawnProc("remove", null, new(connection.Client), new("a")).Dispose());
            await AssertDrawn(turf, 1);

            if (images) {
                await _server.WaitPost(() => test.SpawnProc("move_images", null, new(connection.Client), new(otherTurf)).Dispose());
                await AssertDrawn(otherTurf, 1);
                await _client.WaitAssertion(() => Assert.That(GetClientImages(turf), Is.Empty, "Images on the turf they were moved from"));
            }
        } finally {
            await _server.WaitPost(() => {
                connection.Client!.Screen.Cut();
                connection.Client.Images.Cut();
                test.Delete();
            });
            await RunTicksSync(_client, _server, 5);
        }

        async Task AssertDrawn(DreamObjectTurf imagesTurf, int count) {
            await RunTicksSync(_client, _server, 5);

            NetEntity[] held = null;
            await _server.WaitPost(() => {
                DreamList list = images ? connection.Client!.Images : connection.Client!.Screen;
                var entityManager = _server.ResolveDependency<IEntityManager>();
                held = list.Enumerate().Select(value => value.MustGetValueAsDreamObject())
                    .Select(held => entityManager.GetNetEntity(held is DreamObjectImage image ? image.Entity : ((DreamObjectMovable)held).Entity))
                    .ToArray();
            });
            await _client.WaitAssertion(() => {
                var entityManager = _client.ResolveDependency<IEntityManager>();
                var drawn = images
                    ? GetClientImages(imagesTurf)
                    : entityManager.System<ClientScreenOverlaySystem>().ScreenObjects
                        .Where(uid => entityManager.EntityExists(uid)).Select(uid => entityManager.GetNetEntity(uid));

                Assert.That(held, Has.Length.EqualTo(count));
                Assert.That(drawn, Is.EquivalentTo(held));
            });
        }

        IEnumerable<NetEntity> GetClientImages(DreamObjectTurf imagesTurf) {
            var imagesSystem = _client.ResolveDependency<IEntityManager>().System<ClientImagesSystem>();
            return imagesSystem.TryGetClientImages(EntityUid.Invalid, new Vector3(imagesTurf.X, imagesTurf.Y, imagesTurf.Z), out var result) ? result : [];
        }
    }
}
