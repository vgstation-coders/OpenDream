using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenDreamClient.Rendering;
using OpenDreamRuntime;
using OpenDreamRuntime.Map;
using OpenDreamRuntime.Objects;
using OpenDreamRuntime.Objects.Types;
using OpenDreamShared.Rendering;
using Robust.Client.Graphics;
using Robust.Shared.GameObjects;
using Robust.Shared.Random;

namespace Content.IntegrationTests;

public sealed partial class GameTests {
    /// <summary>
    /// As in BYOND, clicks go through particles to what's behind them. See Tests/particles_shown.dm.
    /// </summary>
    [TestCase("plain", 1)]
    [TestCase("plain", 2)]
    [TestCase("color", 1)]
    [TestCase("filter", 1)]
    [TestCase("filter", 2)]
    [TestCase("group", 1)]
    [TestCase("filtered group", 1)]
    [TestCase("filter on a plane with a color matrix", 1)] // Which draws it twice
    public async Task ParticlesCantBeClicked(string kind, int mouseOpacity) {
        DreamObjectMovable holder = null;
        await ShowParticles((movable, viewer) => {
            holder = movable;
            holder.SpawnProc("set_up", viewer, new DreamValue(kind), new DreamValue(mouseOpacity), new DreamValue(viewer)).Dispose();
        });

        try {
            await _client.WaitAssertion(() => {
                var entity = _client.ResolveDependency<IEntityManager>().GetEntity(GetNetEntity(holder));
                var overlay = _client.ResolveDependency<IOverlayManager>().GetOverlay<DreamViewOverlay>();

                DrawView();
                var clickable = 0;
                for (var x = 0; x < ViewTiles * 32; x++) {
                    for (var y = 0; y < ViewTiles * 32; y++) {
                        if (overlay.FindSpriteAt(new Vector2(x, y))?.ClickUid == entity)
                            clickable++;
                    }
                }

                Assert.That(clickable, Is.EqualTo(mouseOpacity == 1 ? 28 * 28 : 32 * 32)); // The icon has a see-through edge
            });
        } finally {
            await _server.WaitPost(() => holder.Delete());
            await RunTicksSync(_client, _server, 5);
        }
    }

    /// <summary>
    /// An icon without an icon_state shows its default state, rather than dots
    /// </summary>
    [Test]
    public async Task ParticlesHaveDefaultIconState() {
        DreamObjectMovable holder = null;
        await ShowParticles((movable, _) => holder = movable);

        try {
            await _server.WaitAssertion(() => {
                using var particles = holder.GetVariable("particles");
                using var icon = holder.GetVariable("icon");
                Assert.That(particles.TryGetValueAsDreamObject<DreamObjectParticles>(out var particlesObject));

                particlesObject.SetVariable("icon", icon);
                particlesObject.SetVariable("icon_state", DreamValue.Null);
                var shown = _server.ResolveDependency<IEntityManager>().GetComponent<DreamParticlesComponent>(holder.Entity).Data.Icons;
                Assert.That(shown.Select(state => state.IconState), Is.EqualTo(new[] { string.Empty }));
            });
        } finally {
            await _server.WaitPost(() => holder.Delete());
            await RunTicksSync(_client, _server, 5);
        }
    }

    /// <summary>
    /// A color matrix colors particles with what it makes of white, whatever their icon's colors are
    /// </summary>
    [Test]
    public async Task ParticlesTakeColorMatrix() {
        DreamObjectMovable holder = null;
        await ShowParticles((movable, _) => holder = movable);

        try {
            await _server.WaitAssertion(() => {
                foreach (var kind in new[] { "matrix", "generator" }) {
                    holder.SpawnProc("set_color", null, new DreamValue(kind)).Dispose();
                    var color = _server.ResolveDependency<IEntityManager>().GetComponent<DreamParticlesComponent>(holder.Entity).Data.Color!.Generate(new RobustRandom());
                    Assert.That(new[] { color.R, color.G, color.B, color.A }, Is.EqualTo(new[] { 0.7f, 0.6f, 0f, 0.5f }).Within(0.001f), kind);
                }
            });
        } finally {
            await _server.WaitPost(() => holder.Delete());
            await RunTicksSync(_client, _server, 5);
        }
    }

    private async Task ShowParticles(System.Action<DreamObjectMovable, DreamObjectMob> setUp) {
        await _server.WaitAssertion(() => {
            var connection = _server.ResolveDependency<DreamManager>().Connections.Single(c => c.Session != null);

            Assert.That(_server.ResolveDependency<IDreamMapManager>().TryGetTurfAt((3, 3), 1, out var turf));
            connection.Mob = (DreamObjectMob)CreateMovable("/mob/test", turf);
            connection.Eye = connection.Mob;
            Assert.That(_server.ResolveDependency<IDreamMapManager>().TryGetTurfAt((4, 4), 1, out var holderTurf));
            setUp(CreateMovable("/obj/particle_holder", holderTurf), connection.Mob);
        });
        await RunTicksSync(_client, _server, 40);
    }
}
