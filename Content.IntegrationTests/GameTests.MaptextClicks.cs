using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenDreamClient.Rendering;
using OpenDreamRuntime;
using OpenDreamRuntime.Map;
using OpenDreamRuntime.Objects.Types;
using Robust.Client.Graphics;
using Robust.Shared;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests;

public sealed partial class GameTests {
    /// <summary>
    /// As in BYOND, clicks go through maptext to what's behind it, unless the atom has mouse_opacity = 2. Then all of the text's
    /// box catches them. See Tests/maptext_clicks.dm.
    /// </summary>
    [TestCase("atom", 1)]
    [TestCase("atom", 2)]
    [TestCase("overlay", 1)]
    [TestCase("overlay", 2)]
    [TestCase("image", 1)] // Such as runechat
    [TestCase("image", 2)]
    [TestCase("overlay in a group", 1)]
    [TestCase("overlay in a group with a filter", 1)]
    [TestCase("vis_contents with its ID", 2)]
    public async Task ClicksGoThroughMaptext(string kind, int mouseOpacity) {
        DreamConnection connection = null;
        DreamObjectMovable holder = null;
        await _server.WaitAssertion(() => {
            connection = _server.ResolveDependency<DreamManager>().Connections.Single(c => c.Session != null);

            Assert.That(_server.ResolveDependency<IDreamMapManager>().TryGetTurfAt((3, 3), 1, out var turf));
            connection.Mob = (DreamObjectMob)CreateMovable("/mob/test", turf);
            connection.Eye = connection.Mob;

            holder = CreateMovable("/obj/maptext_clicks", turf);
            holder.SpawnProc("set_up", null, new DreamValue(kind), new DreamValue(mouseOpacity), new DreamValue(connection.Mob)).Dispose();
        });
        await RunTicksSync(_client, _server, 10);

        var configuration = _client.ResolveDependency<IConfigurationManager>();
        try {
            await _client.WaitAssertion(() => {
                // A headless client has no letters to read back. With this, all of the text's box counts as one.
                configuration.SetCVar(CVars.DisplayCompat, true);

                var entity = _client.ResolveDependency<IEntityManager>().GetEntity(GetNetEntity(holder));
                var overlay = _client.ResolveDependency<IOverlayManager>().GetOverlay<DreamViewOverlay>();

                DrawView();
                int onIcon = 0, onText = 0;
                for (var x = 0; x < ViewTiles * 32; x++) {
                    for (var y = 0; y < ViewTiles * 32; y++) {
                        if (overlay.FindSpriteAt(new Vector2(x, y))?.ClickUid != entity)
                            continue;
                        if (y < ViewTiles / 2 * 32) // Above its turf, which is in the middle
                            onText++;
                        else
                            onIcon++;
                    }
                }

                Assert.Multiple(() => {
                    Assert.That(onText, Is.EqualTo(mouseOpacity == 1 ? 0 : 32 * 32), "Pixels of the text's box that catch clicks");
                    Assert.That(onIcon, Is.EqualTo(mouseOpacity == 1 ? 28 * 28 : 32 * 32), "Pixels of the icon that do"); // It has a see-through edge
                });
            });
        } finally {
            await _client.WaitPost(() => configuration.SetCVar(CVars.DisplayCompat, false));
            await _server.WaitPost(() => {
                connection.Client!.Images.Cut();
                holder.Delete();
            });
            await RunTicksSync(_client, _server, 5);
        }
    }
}
