using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenDreamClient.Rendering;
using OpenDreamRuntime;
using OpenDreamRuntime.Map;
using OpenDreamRuntime.Objects;
using OpenDreamRuntime.Objects.Types;
using OpenDreamShared;
using OpenDreamShared.Dream;
using Robust.Client.Graphics;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests;

public sealed partial class GameTests {
    /// <summary>
    /// A plane master hides what's on its plane from the eye and the mouse, also what the 3D view stands up on a plane of its
    /// own. That's how vgstation13 hides ghosts. It also adds a client.color once more. See Tests/plane_master_hides.dm.
    /// </summary>
    [Test]
    public async Task PlaneMasterHidesItsPlane([Values] bool view3D) {
        var config = _client.ResolveDependency<IConfigurationManager>();
        DreamObjectMob viewer = null, hidden = null;
        NetEntity netEntity = default;
        await _server.WaitAssertion(() => {
            var connection = _server.ResolveDependency<DreamManager>().Connections.Single(c => c.Session != null);
            var map = _server.ResolveDependency<IDreamMapManager>();

            Assert.That(map.TryGetTurfAt((3, 3), 1, out var turf));
            Assert.That(map.TryGetTurfAt((4, 3), 1, out var nextTurf));
            viewer = (DreamObjectMob)CreateMovable("/mob/test", turf);
            connection.Mob = viewer;
            connection.Eye = viewer;

            hidden = (DreamObjectMob)CreateMovable("/mob/on_hidden_plane", nextTurf);
            netEntity = GetNetEntity(hidden);
            hidden.SpawnProc("add_plane_masters", viewer, new DreamValue(viewer)).Dispose();
        });
        await _client.WaitPost(() => config.SetCVar(OpenDreamCVars.View3D, view3D));

        try {
            await AssertShows(255, 1, 1f, true);
            await AssertShows(0, 0, 0f, false);
            await AssertShows(51, 1, 0.2f, true);
            await AssertShows(255, 0, 1f, false);
            await AssertShows(255, 1, 1f, true);

            await SetClientColor("plain");
            await AssertShows(255, 1, 1f, true, 0.2f * 0.2f);
            await SetClientColor("alpha to color");
            await AssertShows(0, 0, 0f, false);
            await SetClientColor("none");
            await AssertShows(255, 1, 1f, true);
        } finally {
            await _client.WaitPost(() => config.SetCVar(OpenDreamCVars.View3D, false));
            await _server.WaitPost(() => {
                hidden.SpawnProc("set_client_color", null, new DreamValue(viewer), new DreamValue("none")).Dispose();
                hidden.SpawnProc("remove_plane_masters", viewer, new DreamValue(viewer)).Dispose();
                hidden.Delete();
            });
            await RunTicksSync(_client, _server, 5);
        }

        Task SetClientColor(string kind) {
            return _server.WaitPost(() => hidden.SpawnProc("set_client_color", null, new DreamValue(viewer), new DreamValue(kind)).Dispose());
        }

        async Task AssertShows(int alpha, int mouseOpacity, float opacity, bool clickable, float? red = null) {
            await _server.WaitPost(() => hidden.SpawnProc("set_plane", null, new DreamValue(alpha), new DreamValue(mouseOpacity)).Dispose());
            await RunTicksSync(_client, _server, 10);
            await _client.WaitAssertion(() => {
                var entity = _client.ResolveDependency<IEntityManager>().GetEntity(netEntity);
                var overlay = _client.ResolveDependency<IOverlayManager>().GetOverlay<DreamViewOverlay>();

                DrawView();
                Assert.That(overlay.View3D.IsActive, Is.EqualTo(view3D));

                // Of the sprite on whichever plane it's drawn onto, and then of that plane
                var planes = overlay.Planes.Values.Append(overlay.View3D.World.Plane).Where(plane => plane != null);
                var drawn = planes.SelectMany(plane => plane.Sprites.Where(sprite => sprite.Uid == entity)
                    .Select(sprite => (Opacity: sprite.AlphaToApply * OpacityOf(plane.Master),
                        Red: sprite.ColorToApply.R * (plane.Master?.ColorToApply.R ?? 1f)))).ToList();
                Assert.That(drawn, Has.Count.EqualTo(1));

                var found = false;
                for (var x = 2; x < ViewTiles * 32; x += 4) {
                    for (var y = 2; y < ViewTiles * 32; y += 4)
                        found |= overlay.FindSpriteAt(new Vector2(x, y))?.ClickUid == entity;
                }

                Assert.Multiple(() => {
                    Assert.That(drawn[0].Opacity, Is.EqualTo(opacity).Within(0.001f), $"Opacity with alpha {alpha}");
                    if (red != null)
                        Assert.That(drawn[0].Red, Is.EqualTo(red).Within(0.001f), "What client.color leaves of red, on the sprite and its plane");
                    Assert.That(found, Is.EqualTo(clickable), $"Clickable with mouse_opacity {mouseOpacity}");
                });
            });
        }

        // A client.color can put it in the matrix
        static float OpacityOf(RendererMetaData master) {
            return master == null ? 1f : master.AlphaToApply * master.ColorToApply.A * master.ColorMatrixToApply.c44;
        }
    }

    /// <summary>
    /// The 3D view stands things up just below the lighting plane, also while that adds or subtracts its light: vgstation13's
    /// night vision goggles and mushroom people do that. If it isn't found, the light is stood up with them, over the ground.
    /// A plane master on another map control isn't it. See Tests/plane_master_hides.dm.
    /// </summary>
    [TestCase(BlendMode.Default, BlendMode.Multiply)]
    [TestCase(BlendMode.Default, BlendMode.Add)]
    [TestCase(BlendMode.Default, BlendMode.Subtract)]
    [TestCase(BlendMode.Add, BlendMode.Multiply, Description = "A lower plane that adds isn't it, if one multiplies")]
    public async Task View3DFindsLightingPlane(BlendMode lowerPlane, BlendMode lightingPlane) {
        var config = _client.ResolveDependency<IConfigurationManager>();
        DreamObjectMob viewer = null, helper = null;
        await _server.WaitAssertion(() => {
            var connection = _server.ResolveDependency<DreamManager>().Connections.Single(c => c.Session != null);

            Assert.That(_server.ResolveDependency<IDreamMapManager>().TryGetTurfAt((3, 3), 1, out var turf));
            viewer = (DreamObjectMob)CreateMovable("/mob/test", turf);
            connection.Mob = viewer;
            connection.Eye = viewer;

            helper = (DreamObjectMob)CreateMovable("/mob/on_hidden_plane", turf);
            helper.SpawnProc("add_plane_masters", viewer, new DreamValue(viewer)).Dispose();
            helper.SpawnProc("set_blend_modes", null, new DreamValue((int)lowerPlane), new DreamValue((int)lightingPlane)).Dispose();
        });
        await _client.WaitPost(() => config.SetCVar(OpenDreamCVars.View3D, true));

        try {
            await RunTicksSync(_client, _server, 10);
            await _client.WaitAssertion(() => {
                var overlay = _client.ResolveDependency<IOverlayManager>().GetOverlay<DreamViewOverlay>();

                DrawView();
                Assert.That(overlay.View3D.IsActive);
                Assert.That(overlay.View3D.World.InsertBefore, Is.EqualTo(15), "The plane that what stands up goes below");
            });
        } finally {
            await _client.WaitPost(() => config.SetCVar(OpenDreamCVars.View3D, false));
            await _server.WaitPost(() => {
                helper.SpawnProc("remove_plane_masters", viewer, new DreamValue(viewer)).Dispose();
                helper.Delete();
            });
            await RunTicksSync(_client, _server, 5);
        }
    }
}
