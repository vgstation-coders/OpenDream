using System.Collections.Generic;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenDreamClient.Rendering.Filters;
using OpenDreamClient.Resources;
using OpenDreamShared.Dream;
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
        new(new DreamFilterDropShadow { X = 5, Y = 5, Size = -3 }, new Box2i(0, 0, 32, 32))
    ];

    [TestCaseSource(nameof(FilterSpaces))]
    public async Task FilterMakesRoom(DreamFilter filter, Box2i expected) {
        await _client.WaitAssertion(() => {
            using var passes = new FilterPasses(filter, _client.ResolveDependency<IPrototypeManager>());
            var icon = new Vector2i(32, 32);

            Assert.That(passes.Passes, Is.Not.Empty);
            Assert.That(passes.GetSpace(new Box2i(Vector2i.Zero, icon), icon), Is.EqualTo(expected));
        });
    }

    /// <summary>
    /// A displace of size 0 does nothing in BYOND, also with FILTER_OVERLAY. vgstation13's plane masters have one.
    /// </summary>
    [Test]
    public async Task DisplaceOfNothingChangesNothing([Values(0, 1)] int flags) {
        await _client.WaitAssertion(() => {
            var filter = new DreamFilterDisplace { Size = 0, Flags = flags, RenderSource = "map" };
            using var passes = new FilterPasses(filter, _client.ResolveDependency<IPrototypeManager>());
            passes.UpdateIcon(_client.ResolveDependency<IDreamResourceManager>(), new());

            Assert.That(passes.Passes, Is.Empty);
        });
    }
}
