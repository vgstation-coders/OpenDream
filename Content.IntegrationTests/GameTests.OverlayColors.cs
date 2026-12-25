using System;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenDreamClient.Rendering;
using OpenDreamRuntime;
using OpenDreamRuntime.Map;
using OpenDreamRuntime.Objects.Types;
using Robust.Client.Graphics;

namespace Content.IntegrationTests;

public sealed partial class GameTests {
    /// <summary>
    /// What's on something gets its own color first, and then that of what it's on. The expected colors are what BYOND 516.1689
    /// makes of 255, 40, 0. See Tests/overlay_colors.dm.
    /// </summary>
    [Test]
    public async Task OverlayColors() {
        DreamObjectMovable parent = null;
        DreamObjectMob viewer = null;
        await _server.WaitAssertion(() => {
            var connection = _server.ResolveDependency<DreamManager>().Connections.Single(c => c.Session != null);

            Assert.That(_server.ResolveDependency<IDreamMapManager>().TryGetTurfAt((3, 3), 1, out var turf));
            viewer = (DreamObjectMob)CreateMovable("/mob/test", turf);
            connection.Mob = viewer;
            connection.Eye = viewer;
            parent = CreateMovable("/obj/overlay_colors", turf);
        });

        try {
            foreach (var kind in new[] { "overlay", "underlay", "image", "vis_contents" }) {
                await AssertColor(kind, null, null, null, [255, 40, 0]);
                await AssertColor(kind, "inverted", null, null, [0, 215, 255]);
                await AssertColor(kind, null, null, "inverted", [0, 215, 255]);
                await AssertColor(kind, "inverted", null, "#80ff80", [127, 215, 255]);
                await AssertColor(kind, "#ff8080", null, "less green, more blue", [255, 10, 25]);
                await AssertColor(kind, "red and green swapped", null, "less green, more blue", [20, 255, 51]);
                await AssertColor(kind, "less green, more blue", null, "red and green swapped", [40, 127, 51]);
                await AssertColor(kind, "inverted", null, "inverted", [255, 40, 0]);
                await AssertColor(kind, "#80ff80", null, "doubled", [255, 80, 0]); // More than 255 is only cut off at the end
                await AssertColor(kind, "inverted", "red and green swapped", "less green, more blue", [235, 0, 204]);
                await AssertColor(kind, "#80ff80", "inverted", "#ff8080", [0, 234, 128]);
                await AssertColor(kind, "inverted", null, "less green, more blue", [255, 20, 51], resetColor: true);
                await AssertColor(kind, "inverted", null, "#80ff80", [128, 40, 0], resetColor: true);
            }
        } finally {
            await _server.WaitPost(() => {
                parent.SpawnProc("remove_shown", null, new DreamValue(viewer)).Dispose();
                parent.Delete();
            });
            await RunTicksSync(_client, _server, 5);
        }

        async Task AssertColor(string kind, string parentColor, string middleColor, string ownColor, int[] expected, bool resetColor = false) {
            await _server.WaitPost(() => parent.SpawnProc("set_colors", null, new DreamValue(kind), new DreamValue(parentColor),
                new DreamValue(middleColor), new DreamValue(ownColor), new DreamValue(resetColor ? 1 : 0), new DreamValue(viewer)).Dispose());
            await RunTicksSync(_client, _server, 10);
            await _client.WaitAssertion(() => {
                DrawView();

                var sprite = _client.ResolveDependency<IOverlayManager>().GetOverlay<DreamViewOverlay>().Planes.Values
                    .SelectMany(plane => plane.Sprites).Single(sprite => sprite.MainIcon?.Appearance?.IconState == "still");
                Assert.That(DrawnColor(sprite), Is.EqualTo(expected).Within(1), $"{kind} with {ownColor} on {middleColor} on {parentColor}");
            });
        }

        // As the shaders do it: the matrix, and then the color
        static float[] DrawnColor(RendererMetaData sprite) {
            var matrix = sprite.ColorMatrixToApply;
            const float red = 1f, green = 40 / 255f;

            return [
                ToByte((red * matrix.c11 + green * matrix.c21 + matrix.c41 + matrix.c51) * sprite.ColorToApply.R),
                ToByte((red * matrix.c12 + green * matrix.c22 + matrix.c42 + matrix.c52) * sprite.ColorToApply.G),
                ToByte((red * matrix.c13 + green * matrix.c23 + matrix.c43 + matrix.c53) * sprite.ColorToApply.B)
            ];
        }

        static float ToByte(float value) => Math.Clamp(value, 0f, 1f) * 255;
    }
}
