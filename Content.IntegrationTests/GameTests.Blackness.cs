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
using OpenDreamShared;
using OpenDreamShared.Rendering;
using Robust.Client.Graphics;
using Robust.Shared.Configuration;
using Robust.Shared.Maths;

namespace Content.IntegrationTests;

public sealed partial class GameTests {
    /// <summary>
    /// SEE_BLACKNESS draws black over the tiles that can't be seen, on plane 0. In BYOND only seeing turfs, objs and mobs
    /// everywhere turns it off: SEE_TURFS by itself shows a turf, but under the blackness.
    /// </summary>
    [TestCase(SightFlags.SeeBlackness, true)]
    [TestCase(SightFlags.SeeBlackness | SightFlags.SeeTurfs, true)]
    [TestCase(SightFlags.SeeBlackness | SightFlags.SeeTurfs | SightFlags.SeeObjs | SightFlags.SeeMobs, false)]
    [TestCase(SightFlags.SeeBlackness | SightFlags.Blind, true)]
    [TestCase((SightFlags)0, false)]
    public async Task BlacknessCoversUnseenTiles(SightFlags sight, bool isDrawn) {
        DreamObjectMovable wall = null;
        await _server.WaitAssertion(() => {
            var connection = _server.ResolveDependency<DreamManager>().Connections.Single(c => c.Session != null);
            var map = _server.ResolveDependency<IDreamMapManager>();

            Assert.That(map.TryGetTurfAt((3, 3), 1, out var turf));
            Assert.That(map.TryGetTurfAt((4, 3), 1, out var nextTurf));
            var viewer = (DreamObjectMob)CreateMovable("/mob/test", turf);
            viewer.SetVariable("sight", new DreamValue((int)sight));
            connection.Mob = viewer;
            connection.Eye = viewer;

            wall = CreateMovable("/obj", nextTurf);
            wall.SetVariable("opacity", new DreamValue(1));
        });

        try {
            await RunTicksSync(_client, _server, 10);
            await _client.WaitAssertion(() => {
                var (view, _) = DrawView();
                var blackness = _client.ResolveDependency<IOverlayManager>().GetOverlay<DreamViewOverlay>().Sprites
                    .Where(sprite => sprite.BlacknessSize != null).ToList();

                // Of the tiles in the view, from the mob's
                var black = new HashSet<Vector2i>();
                foreach (var sprite in blackness) {
                    var first = (sprite.Position + Vector2.One - view.Center).Floored(); // From its corner to its tile
                    for (var x = 0; x < sprite.BlacknessSize!.Value.X / 32; x++) {
                        var tile = first + new Vector2i(x, 0);
                        if (view.Contains(view.Center + (Vector2)tile))
                            black.Add(tile);
                    }
                }

                // The map is 5x5 tiles, with the mob in the middle. The wall hides the last tile on its right.
                var expected = new HashSet<Vector2i>();
                for (var x = -ViewTiles / 2; isDrawn && x <= ViewTiles / 2; x++) {
                    for (var y = -ViewTiles / 2; y <= ViewTiles / 2; y++) {
                        var isSeen = x is >= -2 and <= 2 && y is >= -2 and <= 2 && (x, y) != (2, 0);
                        if (!isSeen || (sight & SightFlags.Blind) != 0)
                            expected.Add((x, y));
                    }
                }

                Assert.Multiple(() => {
                    Assert.That(black, Is.EquivalentTo(expected), "Tiles covered in black, from the mob's");
                    Assert.That(blackness.Select(sprite => sprite.Plane), Has.All.EqualTo(0));
                });
            });
        } finally {
            await _server.WaitPost(() => wall.Delete());
            await RunTicksSync(_client, _server, 5);
        }
    }

    /// <summary>
    /// In the 3D view the blackness lies on the ground. Everything that stands up is drawn after it, just below the lighting,
    /// which some games have on a negative plane.
    /// </summary>
    [TestCase(15)]
    [TestCase(-10)]
    public async Task BlacknessIsUnderWhatStandsUp(int lightingPlane) {
        var config = _client.ResolveDependency<IConfigurationManager>();
        DreamConnection connection = null;
        DreamObjectMovable lighting = null;
        await _server.WaitAssertion(() => {
            connection = _server.ResolveDependency<DreamManager>().Connections.Single(c => c.Session != null);

            Assert.That(_server.ResolveDependency<IDreamMapManager>().TryGetTurfAt((3, 3), 1, out var turf));
            var viewer = (DreamObjectMob)CreateMovable("/mob/test", turf);
            viewer.SetVariable("sight", new DreamValue((int)SightFlags.SeeBlackness));
            viewer.SetVariable("plane", new DreamValue(lightingPlane - 1)); // Only what's above it can be its lighting
            connection.Mob = viewer;
            connection.Eye = viewer;

            lighting = CreateMovable("/obj/test_plane_master/lighting", null);
            lighting.SetVariable("plane", new DreamValue(lightingPlane));
            connection.Client!.Screen.Add(new DreamValue(lighting));
        });
        await _client.WaitPost(() => config.SetCVar(OpenDreamCVars.View3D, true));

        try {
            await RunTicksSync(_client, _server, 10);
            await _client.WaitAssertion(() => {
                DrawView();
                var overlay = _client.ResolveDependency<IOverlayManager>().GetOverlay<DreamViewOverlay>();
                var planes = overlay.Sprites.Where(sprite => sprite.BlacknessSize != null).Select(sprite => sprite.Plane).ToList();

                Assert.Multiple(() => {
                    Assert.That(overlay.View3D.World.InsertBefore, Is.EqualTo(lightingPlane), "What stands up is drawn before this plane");
                    Assert.That(planes, Is.Not.Empty.And.All.LessThan(lightingPlane), "The blackness is on these planes");
                });
            });
        } finally {
            await _client.WaitPost(() => config.SetCVar(OpenDreamCVars.View3D, false));
            await _server.WaitPost(() => {
                connection.Client!.Screen.Remove(new DreamValue(lighting));
                lighting.Delete();
            });
            await RunTicksSync(_client, _server, 5);
        }
    }
}
