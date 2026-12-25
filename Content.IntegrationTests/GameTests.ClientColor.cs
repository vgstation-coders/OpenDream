using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenDreamClient.Rendering;
using OpenDreamRuntime;
using OpenDreamRuntime.Map;
using OpenDreamRuntime.Objects.Types;
using OpenDreamShared.Dream;
using Robust.Client.Graphics;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;

namespace Content.IntegrationTests;

public sealed partial class GameTests {
    private static readonly string[] ClientColored =
        ["sprite", "sprite overlay", "own color", "own color overlay", "own matrix overlay", "group", "screen", "screen overlay"];

    /// <summary>
    /// client.color is added once to everything on the map, but to nothing with NO_CLIENT_COLOR or on something with it.
    /// See Tests/client_color.dm.
    /// </summary>
    [Test]
    public async Task ClientColorIsAdded() {
        var (test, client) = await StartClientColorTest();
        try {
            await _server.WaitAssertion(() => {
                using var read = test.SpawnProc("read_back", null, new DreamValue(client));

                Assert.That(read.MustGetValueAsString(), Is.EqualTo(
                    """null "#33ff33" "#0000ff" "#8080ff" null null null [0,1,0,0,1,0,0,0,0,0,1,0,0,0,0,1,0,0,0,0] "#ff33ff" """ +
                    "[1,0,0,0,0,1,0,0,0,0,1,0,0,0,0,1,0.25,0,0,0] null null"));
            });

            var sprites = await Draw("none");
            Assert.That(sprites.Values.Select(sprite => sprite.ClientColor), Is.All.Null);
            Assert.That(sprites["sprite"].Color, Is.EqualTo(Color.White));
            Assert.That(sprites["own matrix"].IsRendered, Is.True);

            var plain = Color.FromHex("#33FF33");
            sprites = await Draw("plain");
            Assert.Multiple(() => {
                foreach (var name in ClientColored)
                    AssertColor(sprites[name].Color, name.StartsWith("own color") && !name.EndsWith("overlay") ? Color.FromHex("#80ff00") * plain : plain, name);

                AssertColor(sprites["no client color"].Color, Color.White, "no client color");
                AssertColor(sprites["no client color overlay"].Color, Color.White, "no client color overlay");
                AssertColor(sprites["plane master"].Color, Color.FromHex("#ff8080") * plain, "plane master");
                Assert.That(sprites.Where(sprite => sprite.Value.ClientColor != null).Select(sprite => sprite.Key), Is.EqualTo(new[] { "own matrix" }));
                Assert.That(sprites["own matrix"].IsRendered, Is.False, "Its own matrix is applied together with client.color"); // And not before
            });

            sprites = await Draw("matrix");
            Assert.Multiple(() => {
                Assert.That(sprites.Where(sprite => sprite.Value.ClientColor != null).Select(sprite => sprite.Key),
                    Is.EquivalentTo(ClientColored.Append("own matrix")));
                Assert.That(sprites["sprite"].ClientColor!.Apply(Color.Red), Is.EqualTo(Color.Lime));

                // The plane as a whole is drawn with its plane master's matrix
                var master = sprites["plane master"];
                Assert.That(master.Color, Is.EqualTo(Color.White));
                Assert.That(master.Matrix.c12, Is.EqualTo(1f));
                Assert.That(master.Matrix.c21, Is.EqualTo(0x80 / 255f).Within(0.001f));
            });

            Assert.That((await Draw("none"))["sprite"].Color, Is.EqualTo(Color.White));
        } finally {
            await EndClientColorTest(test, client);
        }

        async Task<Dictionary<string, (Color Color, ColorMatrix Matrix, ClientColorMatrix ClientColor, bool IsRendered)>> Draw(string kind) {
            await _server.WaitPost(() => test.SpawnProc("set_color", null, new DreamValue(client), new DreamValue(kind)).Dispose());
            return await DrawClientColored();
        }

        static void AssertColor(Color color, Color expected, string name) {
            Assert.That(color.ToHex(), Is.EqualTo(expected.ToHex()), name);
        }
    }

    /// <summary>
    /// animate() shows client.color on its way, and goes to the color itself with ANIMATION_RELATIVE too
    /// </summary>
    [Test]
    public async Task ClientColorIsAnimated([Values] bool relative) {
        var (test, client) = await StartClientColorTest();
        try {
            await _server.WaitAssertion(() => {
                const int animationRelative = 256;
                using var read = test.SpawnProc("animate_color", null, new DreamValue(client), new DreamValue(relative ? animationRelative : 0));

                // BYOND leaves it out with ANIMATION_RELATIVE
                Assert.That(read.MustGetValueAsString(), Is.EqualTo(relative ? "#ff0000" : "#0000ff"));
            });

            var color = (await DrawClientColored())["sprite"].Color;
            Assert.Multiple(() => {
                Assert.That(color.R, Is.EqualTo(relative ? 1f : 0.5f).Within(0.05f));
                Assert.That(color.B, Is.EqualTo(relative ? 0f : 0.5f).Within(0.05f));
            });
        } finally {
            await EndClientColorTest(test, client);
        }
    }

    private async Task<(DreamObjectMovable Test, DreamObjectClient Client)> StartClientColorTest() {
        DreamObjectMovable test = null;
        DreamObjectClient client = null;
        await _server.WaitAssertion(() => {
            var connection = _server.ResolveDependency<DreamManager>().Connections.Single(c => c.Session != null);

            Assert.That(_server.ResolveDependency<IDreamMapManager>().TryGetTurfAt((3, 3), 1, out var turf));
            connection.Mob = (DreamObjectMob)CreateMovable("/mob/test", turf);
            connection.Eye = connection.Mob;
            client = connection.Client;

            test = CreateMovable("/obj/client_color", turf);
            test.SpawnProc("show", null, new DreamValue(client)).Dispose();
        });

        return (test, client);
    }

    private async Task EndClientColorTest(DreamObjectMovable test, DreamObjectClient client) {
        await _server.WaitPost(() => test.SpawnProc("end", null, new DreamValue(client)).Dispose());
        await RunTicksSync(_client, _server, 5);
    }

    /// <returns>What each of the test's sprites is drawn with, by its name</returns>
    private async Task<Dictionary<string, (Color Color, ColorMatrix Matrix, ClientColorMatrix ClientColor, bool IsRendered)>> DrawClientColored() {
        Dictionary<string, (Color, ColorMatrix, ClientColorMatrix, bool)> sprites = null;
        await RunTicksSync(_client, _server, 10);
        await _client.WaitPost(() => {
            DrawView();
            sprites = _client.ResolveDependency<IOverlayManager>().GetOverlay<DreamViewOverlay>().Sprites
                .Where(sprite => ClientColored.Append("own matrix").Append("no client color").Append("no client color overlay").Append("plane master")
                    .Contains(sprite.MainIcon!.Appearance!.Name))
                .ToDictionary(sprite => sprite.MainIcon!.Appearance!.Name, sprite => (sprite.ColorToApply, sprite.ColorMatrixToApply, sprite.ClientColor, sprite.MainIcon!.CachedTexture != null));
        });

        return sprites;
    }
}
