using System;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenDreamClient.Rendering;
using OpenDreamRuntime;
using OpenDreamRuntime.Map;
using OpenDreamRuntime.Objects.Types;
using OpenDreamShared;
using OpenDreamShared.Dream;
using Robust.Client.Graphics;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests;

public sealed partial class GameTests {
    /// <summary>
    /// An image with override on is drawn instead of its atom's icon, overlays, underlays and maptext. The atom still moves,
    /// colors and fades it like any other image, unless it's a KEEP_TOGETHER group. Its vis_contents and other images stay.
    /// This is what BYOND 516.1689 draws. See Tests/image_override.dm.
    /// </summary>
    [TestCase("no override",
        "underlay 8 #8080ff 128", "atom 8 #8080ff 128", "overlay 8 #8080ff 128",
        "plain's underlay 11 #8040ff 128", "plain 11 #8040ff 128", "plain's overlay 11 #8040ff 128",
        "vis_contents 8 #8080ff 128", "text 8 #8080ff 128")]
    [TestCase("one",
        "first's underlay 11 #8040ff 128", "first 11 #8040ff 128", "first's overlay 11 #8040ff 128",
        "plain's underlay 11 #8040ff 128", "plain 11 #8040ff 128", "plain's overlay 11 #8040ff 128",
        "vis_contents 8 #8080ff 128")]
    [TestCase("render_target",
        "first's underlay 11 #8040ff 128", "first 11 #8040ff 128", "first's overlay 11 #8040ff 128",
        "plain's underlay 11 #8040ff 128", "plain 11 #8040ff 128", "plain's overlay 11 #8040ff 128",
        "vis_contents 8 #8080ff 128")]
    [TestCase("two",
        "plain's underlay 11 #8040ff 128", "plain 11 #8040ff 128", "plain's overlay 11 #8040ff 128",
        "last's underlay 11 #8040ff 128", "last 11 #8040ff 128", "last's overlay 11 #8040ff 128",
        "vis_contents 8 #8080ff 128")]
    [TestCase("group",
        "first's underlay 11 #ff80ff 255", "first 11 #ff80ff 255", "first's overlay 11 #ff80ff 255",
        "plain's underlay 11 #ff80ff 255", "plain 11 #ff80ff 255", "plain's overlay 11 #ff80ff 255",
        "vis_contents 8 #ffffff 255")]
    public async Task ImageOverridesAtom(string kind, params string[] expected) {
        await DrawImageOverride(kind, (left, sprites) => {
            var drawn = sprites
                .Select(sprite => $"{(sprite.Maptext != null ? "text" : sprite.MainIcon!.Appearance!.IconState)} " +
                                  $"{MathF.Round((sprite.Position.X - left) * 32)} {sprite.ColorToApply.ToHexNoAlpha().ToLowerInvariant()} " +
                                  $"{MathF.Round(sprite.AlphaToApply * 255)}");

            Assert.That(drawn, Is.EqualTo(expected));
            Assert.That(sprites.Select(sprite => sprite.BlendMode), Is.All.EqualTo(BlendMode.Default), "The group's blend_mode is BLEND_ADD");
        });
    }

    /// <summary>
    /// An image's FLOAT_PLANE adds to its atom's plane, also if it overrides the atom. In the 3D view, where planes tell what
    /// stands up, it stays on the atom's.
    /// </summary>
    [Test]
    public async Task ImageOverridesAtomOnPlane([Values] bool view3D) {
        var configuration = _client.ResolveDependency<IConfigurationManager>();

        await _client.WaitPost(() => configuration.SetCVar(OpenDreamCVars.View3D, view3D));
        try {
            await DrawImageOverride("plane", (_, sprites) => {
                var image = sprites.Single(sprite => sprite.Maptext == null && sprite.MainIcon!.Appearance!.IconState == "first");

                Assert.That(image.Plane, Is.EqualTo(view3D ? 8 : 16));
            });
        } finally {
            await _client.WaitPost(() => configuration.SetCVar(OpenDreamCVars.View3D, false));
        }
    }

    /// <summary>
    /// With mouse_opacity = 2, an atom catches the mouse even if the image that overrides it has nothing to draw
    /// </summary>
    [Test]
    public async Task OverriddenAtomCatchesMouse() {
        await DrawImageOverride("nothing to draw", (_, sprites) => {
            var overlay = _client.ResolveDependency<IOverlayManager>().GetOverlay<DreamViewOverlay>();

            Assert.That(overlay.FindSpriteAt(new Vector2(ViewTiles * 16))?.ClickUid, Is.EqualTo(sprites[0].RootUid));
        });
    }

    /// <param name="kind">What to draw, see Tests/image_override.dm</param>
    /// <param name="check">Gets where the atom's tile starts, and the sprites drawn for the atom in order</param>
    private async Task DrawImageOverride(string kind, Action<float, RendererMetaData[]> check) {
        DreamObjectMovable atom = null;
        DreamObjectMob viewer = null;
        await _server.WaitAssertion(() => {
            var connection = _server.ResolveDependency<DreamManager>().Connections.Single(c => c.Session != null);

            Assert.That(_server.ResolveDependency<IDreamMapManager>().TryGetTurfAt((3, 3), 1, out var turf));
            viewer = (DreamObjectMob)CreateMovable("/mob/test", turf);
            connection.Mob = viewer;
            connection.Eye = viewer;
            atom = CreateMovable("/obj/image_override", turf);
            atom.SpawnProc("set_up", null, new DreamValue(viewer), new DreamValue(kind)).Dispose();
        });

        try {
            await RunTicksSync(_client, _server, 10);
            await _client.WaitAssertion(() => {
                var (view, _) = DrawView();
                var root = _client.ResolveDependency<IEntityManager>().GetEntity(GetNetEntity(atom));
                var overlay = _client.ResolveDependency<IOverlayManager>().GetOverlay<DreamViewOverlay>();

                check(view.Left + ViewTiles / 2, overlay.Sprites.Where(sprite => sprite.RootUid == root).ToArray());
            });
        } finally {
            await _server.WaitPost(() => {
                atom.SpawnProc("remove_images", null, new DreamValue(viewer)).Dispose();
                atom.Delete();
            });
            await RunTicksSync(_client, _server, 5);
        }
    }
}
