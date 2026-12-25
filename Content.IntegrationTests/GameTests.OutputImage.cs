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
    /// client &lt;&lt; image adds the image to client.images, which keeps it and has the client draw it.
    /// It printed the image's name instead. See Tests/output_image.dm.
    /// </summary>
    [Test]
    public async Task OutputImageIsShown() {
        DreamConnection connection = null;
        DreamObjectMovable test = null;
        DreamObjectTurf turf = null;
        await _server.WaitAssertion(() => {
            connection = _server.ResolveDependency<DreamManager>().Connections.Single(c => c.Session != null);

            Assert.That(_server.ResolveDependency<IDreamMapManager>().TryGetTurfAt((3, 3), 1, out turf));
            connection.Mob = (DreamObjectMob)CreateMovable("/mob/test", turf);
            connection.Eye = connection.Mob;

            test = CreateMovable("/obj/output_image", null);
            using var steps = test.SpawnProc("do_steps", null, new(connection.Client), new(turf));
            Assert.That(steps.MustGetValueAsString().Split('\n'), Is.EqualTo(new[] {
                "client, mob: first,a,b",
                "twice: first,a,b",
                "remove: first,b",
                "delete: first",
                "list, world, turf, area: first,c,d,e,f",
                "output(): first,c,d,e,f,g,h",
                "nobody, list of images: first,c,d,e,f,g,h",
                "alist, text, file: first,c,d,e,f,g,h",
                "assign: l"
            }));
        });

        try {
            await AssertDrawn("l", "m");

            await _server.WaitPost(() => connection.Client!.Images.Cut());
            await AssertDrawn();
        } finally {
            await _server.WaitPost(() => {
                connection.Client!.Images.Cut();
                test.Delete();
            });
            await RunTicksSync(_client, _server, 5);
        }

        async Task AssertDrawn(params string[] names) {
            await RunTicksSync(_client, _server, 5);

            NetEntity[] held = null;
            await _server.WaitAssertion(() => {
                var entityManager = _server.ResolveDependency<IEntityManager>();
                var images = connection.Client!.Images.Enumerate()
                    .Select(value => (DreamObjectImage)value.MustGetValueAsDreamObject()).ToArray();

                Assert.That(images.Select(image => image.GetVariable("name").MustGetValueAsString()), Is.EqualTo(names));
                held = images.Select(image => entityManager.GetNetEntity(image.Entity)).ToArray();
            });
            await _client.WaitAssertion(() => {
                _client.ResolveDependency<IEntityManager>().System<ClientImagesSystem>()
                    .TryGetClientImages(EntityUid.Invalid, new Vector3(turf.X, turf.Y, turf.Z), out var drawn);
                Assert.That(drawn ?? [], Is.EquivalentTo(held));
            });
        }
    }

    /// <summary>
    /// Nothing keeps an image that's sent to a player's mob, or its turf, after their client was deleted.
    /// </summary>
    [Test]
    public async Task OutputImageAfterDeletingClient() {
        await _server.WaitAssertion(() => {
            // Not where the other tests put their player, who would get an image sent to the turf
            Assert.That(_server.ResolveDependency<IDreamMapManager>().TryGetTurfAt((1, 5), 1, out var turf));
            var mob = (DreamObjectMob)CreateMovable("/mob/test", turf);
            var test = CreateMovable("/obj/output_image", null);

            // What DreamConnection.HandleConnection() does, without a session that would be disconnected
            var connection = new DreamConnection("Leaver");
            var client = new DreamObjectClient(_server.ResolveDependency<DreamObjectTree>().Client.ObjectDefinition, connection, null, null);
            typeof(DreamConnection).GetProperty(nameof(DreamConnection.Client))!.SetValue(connection, client);
            connection.Mob = mob;

            try {
                using var left = test.SpawnProc("send_after_del", null, new DreamValue(client));
                Assert.That(left.MustGetValueAsInteger(), Is.Zero);
            } finally {
                connection.Mob = null;
                mob.Delete();
                test.Delete();
            }
        });
    }
}
