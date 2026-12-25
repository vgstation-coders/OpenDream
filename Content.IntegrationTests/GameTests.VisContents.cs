using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenDreamClient.Rendering;
using OpenDreamRuntime;
using OpenDreamRuntime.Map;
using OpenDreamRuntime.Objects.Types;
using Robust.Client.Graphics;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests;

public sealed partial class GameTests {
    /// <summary>
    /// Clients still draw an object's vis_contents after its appearance is set, and none of what it was set to.
    /// Nor do they draw those of what its overlays, or images on it, are made from.
    /// See Tests/appearance_vis_contents.dm.
    /// </summary>
    [Test]
    public async Task SettingAppearanceKeepsVisContents(
        [Values("atom", "appearance", "mutable_appearance", "image", "type", "initial", "animate", "animate to appearance",
            "overlay", "underlay", "overlays", "appearance overlay", "mutable_appearance overlay", "image overlay",
            "overlay of what shows it", "client image")]
        string kind) {
        DreamObjectMovable source = null, target = null;
        NetEntity sourceShown = default, targetShown = default;
        await _server.WaitAssertion(() => {
            var connection = _server.ResolveDependency<DreamManager>().Connections.Single(c => c.Session != null);

            Assert.That(_server.ResolveDependency<IDreamMapManager>().TryGetTurfAt((3, 3), 1, out var turf));
            connection.Mob = (DreamObjectMob)CreateMovable("/mob/test", turf);
            connection.Eye = connection.Mob;

            source = CreateMovable("/obj/appearance_vis_contents", null);
            target = CreateMovable("/obj/appearance_vis_contents", turf);
            sourceShown = GetNetEntity((DreamObjectMovable)source.GetVariable("shown").MustGetValueAsDreamObject());
            targetShown = GetNetEntity((DreamObjectMovable)target.GetVariable("shown").MustGetValueAsDreamObject());
        });

        try {
            await AssertDrawn();
            await _server.WaitPost(() =>
                target.SpawnProc("set_appearance", null, new DreamValue(kind), new DreamValue(source)).Dispose());
            await AssertDrawn();
        } finally {
            await _server.WaitPost(() => {
                target.Delete();
                source.Delete();
            });
            await RunTicksSync(_client, _server, 5);
        }

        async Task AssertDrawn() {
            await RunTicksSync(_client, _server, 10);
            await _client.WaitAssertion(() => {
                DrawView();
                Assert.Multiple(() => {
                    Assert.That(CountDrawn(targetShown), Is.EqualTo(1), "Its own");
                    Assert.That(CountDrawn(sourceShown), Is.EqualTo(0), "Those of the other");
                });
            });
        }

        int CountDrawn(NetEntity netEntity) {
            var entity = _client.ResolveDependency<IEntityManager>().GetEntity(netEntity);
            var overlay = _client.ResolveDependency<IOverlayManager>().GetOverlay<DreamViewOverlay>();

            return overlay.Planes.Values.Sum(plane => plane.Sprites.Count(sprite => sprite.Uid == entity));
        }
    }
}
