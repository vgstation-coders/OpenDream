using System.Collections.Generic;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenDreamClient.Rendering;
using OpenDreamClient.Rendering.Filters;
using OpenDreamClient.Resources;
using OpenDreamShared.Dream;
using Robust.Client.Graphics;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests;

public sealed partial class GameTests {
    /// <summary>
    /// How much bigger a 32x32 picture gets, as BYOND has it: the next filter works on that
    /// </summary>
    private static IEnumerable<TestCaseData> FilterSpaces => [
        new(new DreamFilterAlpha { X = 5 }, new Box2i(0, 0, 32, 32)),
        new(new DreamFilterDisplace { X = 5, Size = 5 }, new Box2i(0, 0, 32, 32)),
        new(new DreamFilterBlur { Size = 1 }, new Box2i(-4, -4, 36, 36)),
        new(new DreamFilterBlur { Size = 2 }, new Box2i(-6, -6, 38, 38)),
        new(new DreamFilterBlur { Size = 3 }, new Box2i(-10, -10, 42, 42)),
        new(new DreamFilterOutline { Size = 1 }, new Box2i(-1, -1, 33, 33)),
        new(new DreamFilterOutline { Size = 3 }, new Box2i(-4, -4, 36, 36)),
        new(new DreamFilterOutline { Size = -3 }, new Box2i(0, 0, 32, 32)),
        new(new DreamFilterDropShadow { X = 5, Y = 0 }, new Box2i(0, 0, 37, 32)),
        new(new DreamFilterDropShadow { X = -5, Y = -3 }, new Box2i(-5, -3, 32, 32)),
        new(new DreamFilterDropShadow { X = 0, Y = 0, Size = 3, Offset = 2 }, new Box2i(-12, -12, 44, 44)), // vg's bar signs
        new(new DreamFilterDropShadow { X = 5, Y = 5, Size = -3 }, new Box2i(0, 0, 32, 32)),
        new(new DreamFilterWave { X = 10, Size = 2.5f }, new Box2i(-3, 0, 35, 32)),
        new(new DreamFilterWave { X = 10, Size = 2.5f, Flags = 1 }, new Box2i(0, -3, 32, 35)), // WAVE_SIDEWAYS
        new(new DreamFilterWave { X = 10, Size = 2.5f, Flags = 2 }, new Box2i(0, 0, 32, 32)), // WAVE_BOUNDED
        new(new DreamFilterRipple { Radius = 5, Size = 1.7f }, new Box2i(-2, -2, 34, 34)),
        new(new DreamFilterBloom { Threshold = Color.Gray, Size = 2, Offset = 2, Alpha = 255 }, new Box2i(0, 0, 32, 32))
    ];

    [TestCaseSource(nameof(FilterSpaces))]
    public async Task FilterMakesRoom(DreamFilter filter, Box2i expected) {
        await _client.WaitAssertion(() => {
            using var passes = new FilterPasses(new FilterGroup([filter]), _client.ResolveDependency<IPrototypeManager>());
            var icon = new Vector2i(32, 32);

            Assert.That(passes.Passes, Is.Not.Empty);
            Assert.That(passes.GetSpace(new Box2i(Vector2i.Zero, icon), icon), Is.EqualTo(expected));
        });
    }

    /// <summary>
    /// A 100x20 layer makes the room bigger by as much as it sticks out. Where it can't be right in the middle, it's
    /// counted from the top left.
    /// </summary>
    [TestCase(0f, 0f, 100, 20, -34, 0, 66, 32)]
    [TestCase(8.9f, -8.9f, 100, 20, -26, -2, 74, 32)]
    [TestCase(0f, 0f, 41, 33, -5, 0, 36, 33)]
    public async Task LayerMakesRoom(float x, float y, int width, int height, int left, int bottom, int right, int top) {
        await _client.WaitAssertion(() => {
            var layer = new DreamFilterLayer { X = x, Y = y, RenderSource = "layer" };
            using var texture = _client.ResolveDependency<IClyde>().CreateRenderTarget((width, height), new(RenderTargetPool.ColorFormat));
            using var passes = new FilterPasses(new FilterGroup([layer]), _client.ResolveDependency<IPrototypeManager>());
            var icon = new Vector2i(32, 32);

            passes.UpdateIcon(_client.ResolveDependency<IDreamResourceManager>(), new() { ["layer"] = texture });
            Assert.That(passes.GetSpace(new Box2i(Vector2i.Zero, icon), icon), Is.EqualTo(new Box2i(left, bottom, right, top)));
        });
    }

    /// <summary>
    /// The clouds of vg's planets: a wide map slides behind a small mask. Drawing all of it would take a big render target
    /// of another size every frame.
    /// </summary>
    [Test]
    public async Task OnlyDrawsWhatIsSeen([Values(-476f, -100.5f, 0f, 476f)] float x) {
        await _client.WaitAssertion(() => {
            var clyde = _client.ResolveDependency<IClyde>();
            var prototypes = _client.ResolveDependency<IPrototypeManager>();
            using var map = clyde.CreateRenderTarget((1434, 480), new(RenderTargetPool.ColorFormat));
            using var mask = clyde.CreateRenderTarget((480, 480), new(RenderTargetPool.ColorFormat));
            DreamFilter[] filters = [
                new DreamFilterLayer { X = x, RenderSource = "map" },
                new DreamFilterDisplace { Size = 10, RenderSource = "mask" },
                new DreamFilterAlpha { RenderSource = "mask" }
            ];

            var steps = FilterStep.Plan(filters, (480, 480), group => {
                var passes = new FilterPasses(group, prototypes);

                passes.UpdateIcon(_client.ResolveDependency<IDreamResourceManager>(), new() { ["map"] = map, ["mask"] = mask });
                return passes;
            }, out var renderSize);

            Assert.That(steps, Has.Count.EqualTo(3));
            Assert.That(renderSize.X, Is.InRange(480, 510));
            Assert.That(renderSize.Y, Is.EqualTo(480));
            foreach (var step in steps)
                step.Passes.Dispose();
        });
    }

    /// <summary>
    /// A displace of size 0 does nothing in BYOND, also with FILTER_OVERLAY. vgstation13's plane masters have one.
    /// </summary>
    [Test]
    public async Task DisplaceOfNothingChangesNothing([Values(0, 1)] int flags) {
        await _client.WaitAssertion(() => {
            var filter = new DreamFilterDisplace { Size = 0, Flags = flags, RenderSource = "map" };
            using var passes = new FilterPasses(new FilterGroup([filter]), _client.ResolveDependency<IPrototypeManager>());
            passes.UpdateIcon(_client.ResolveDependency<IDreamResourceManager>(), new());

            Assert.That(passes.Passes, Is.Empty);
        });
    }
}
