using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenDreamClient.Rendering;
using OpenDreamRuntime;
using OpenDreamRuntime.Map;
using OpenDreamRuntime.Objects;
using OpenDreamRuntime.Objects.Types;
using OpenDreamShared.Dream;
using Robust.Client.Graphics;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests;

public sealed partial class GameTests {
    /// <summary>
    /// flick() shows on an image in client.images, and on nothing else. An image with override on takes the place of its atom's
    /// looks, so it doesn't show a flick() of the atom. See Tests/image_flick.dm.
    /// </summary>
    [Test]
    public async Task FlickShowsOnImage([Values] bool isOverride) {
        const string noFlick = "still", flicked = "flash 0, flash 1, still";

        DreamConnection connection = null;
        DreamObjectMovable holder = null;
        DreamObjectImage image = null, otherImage = null;
        NetEntity netHolder = default, netImage = default, netOtherImage = default;
        await _server.WaitAssertion(() => {
            var entityManager = _server.ResolveDependency<IEntityManager>();
            connection = _server.ResolveDependency<DreamManager>().Connections.Single(c => c.Session != null);

            Assert.That(_server.ResolveDependency<IDreamMapManager>().TryGetTurfAt((3, 3), 1, out var turf));
            connection.Mob = (DreamObjectMob)CreateMovable("/mob/test", turf);
            connection.Eye = connection.Mob;

            holder = CreateMovable("/obj/image_flick", turf);
            netHolder = GetNetEntity(holder);
            image = MakeImage(isOverride, out netImage);
            otherImage = MakeImage(false, out netOtherImage);
            connection.Client!.Images.Add(new(otherImage));

            DreamObjectImage MakeImage(bool overrides, out NetEntity netEntity) {
                // This keeps the reference that the proc returns, until it's deleted
                var made = (DreamObjectImage)holder.SpawnProc("make_image", null, new DreamValue(overrides ? 1 : 0)).MustGetValueAsDreamObject();
                netEntity = entityManager.GetNetEntity(made.Entity);
                return made;
            }
        });

        try {
            await RunTicksSync(_client, _server, 10);

            await _server.WaitAssertion(() => {
                using var iconState = holder.SpawnProc("flick_image", null, new(connection.Client), new(image));
                Assert.That(iconState, Is.EqualTo(new DreamValue("still")));
            });
            await AssertShown(flicked, noFlick, "The first flick() of the image");

            await _server.WaitPost(() => holder.SpawnProc("flick_again", null, new(connection.Client), new(image)).Dispose());
            await AssertShown(flicked, noFlick, "The second flick() of the image");

            await _server.WaitPost(() => holder.SpawnProc("flick_self").Dispose());
            await AssertShown(noFlick, flicked, "The flick() of the atom under the image");
        } finally {
            await _server.WaitPost(() => {
                connection.Client!.Images.Cut();
                image?.Delete();
                otherImage?.Delete();
                holder.Delete();
            });
            await RunTicksSync(_client, _server, 5);
        }

        async Task AssertShown(string expectedOnImage, string expectedOnHolder, string message) {
            List<string> onImage = [], onOtherImage = [], onHolder = [];
            for (var tick = 0; tick < 40; tick++) {
                await RunTicksSync(_client, _server, 1);
                await _client.WaitPost(() => {
                    DrawView();
                    onImage.Add(GetShown(netImage));
                    onOtherImage.Add(GetShown(netOtherImage));
                    onHolder.Add(GetShown(netHolder));
                });
            }

            Assert.Multiple(() => {
                Assert.That(GetChanges(onImage), Is.EqualTo(expectedOnImage), message);
                Assert.That(GetChanges(onOtherImage), Is.EqualTo(noFlick), message + ": the other image");
                if (!isOverride) // Otherwise the image is drawn in its place
                    Assert.That(GetChanges(onHolder), Is.EqualTo(expectedOnHolder), message + ": the atom");
            });
        }

        string GetShown(NetEntity netEntity) {
            var entityManager = _client.ResolveDependency<IEntityManager>();
            var overlay = _client.ResolveDependency<IOverlayManager>().GetOverlay<DreamViewOverlay>();
            if (!entityManager.TryGetComponent(entityManager.GetEntity(netEntity), out DMISpriteComponent sprite))
                return "nothing";

            var shown = overlay.Sprites.Find(drawn => drawn.MainIcon == sprite.Icon)?.DrawnTexture;
            if (shown == null)
                return "nothing";

            var frame = Array.IndexOf(sprite.Icon.DMI!.GetState("flash")!.Value.GetFrames(AtomDirection.South), shown);
            return frame == -1 ? "still" : $"flash {frame}";
        }

        // Without what's shown until the client hears of it
        static string GetChanges(List<string> shown) {
            var changes = shown.Where((state, i) => i == 0 || state != shown[i - 1]).ToList();
            if (changes.Count > 1 && changes[0] is "still" or "nothing" && changes[1].StartsWith("flash"))
                changes.RemoveAt(0);
            return string.Join(", ", changes);
        }
    }
}
