using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Moq;
using NUnit.Framework;
using OpenDreamClient.Interface;
using OpenDreamClient.Rendering;
using OpenDreamClient.Resources;
using OpenDreamClient.Resources.ResourceTypes;
using OpenDreamShared.Dream;
using Robust.Client.Graphics;
using Robust.Shared.IoC;
using Robust.Shared.Timing;
using Robust.UnitTesting;

namespace Content.Tests;

/// <summary>
/// The textures sprites are drawn with (<see cref="DreamIcon.GetTexture"/>)
/// </summary>
[TestFixture]
public sealed class DreamIconTextureTests : ContentUnitTest {
    public override UnitTestProject Project => UnitTestProject.Client;

    protected override void OverrideIoC() {
        base.OverrideIoC();

        // The real one needs a running client
        IoCManager.Register<IDreamInterfaceManager, DummyDreamInterfaceManager>(overwrite: true);
    }

    /// <summary>
    /// An icon that had a color matrix is drawn plain once it doesn't, and not with the texture it had before
    /// </summary>
    [TestCase(1f)]
    [TestCase(0.5f)]
    public void ColorMatrixDoesNotComeBack(float alpha) {
        var clyde = IoCManager.Resolve<IClyde>();
        var dmi = new DMIResource(1, File.ReadAllBytes(Path.Join(TestContext.CurrentContext.TestDirectory, "DMProject", "Tests", "Icon", "hanoi.dmi")));
        var icon = new DreamIcon(new RenderTargetPool(clyde), IoCManager.Resolve<IDreamInterfaceManager>(), IoCManager.Resolve<IGameTiming>(), clyde, new ClientAppearanceSystem());
        SetMember("Appearance", new ImmutableAppearance(MutableAppearance.Default, null));
        SetMember("DMI", dmi);

        var handle = new Mock<DrawingHandleWorld>(Texture.White).Object;
        var sprite = new RendererMetaData { MainIcon = icon, AlphaToApply = alpha };
        var plain = dmi.GetState("gradient")!.Value.GetFrames(AtomDirection.South)[0];
        SetField("_iconState", "gradient");

        sprite.ColorMatrixToApply = new ColorMatrix(0, 1, 0, 0, 1, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0);
        var tinted = sprite.GetTexture(null!, handle);
        Assert.That(tinted, Is.Not.Null.And.Not.SameAs(plain));
        Assert.That(sprite.GetTexture(null!, handle), Is.SameAs(tinted), "Nothing changed");

        // As at the end of animate(), which has the icon looked at again without changing its appearance
        SetField("_textureDirty", true);
        sprite.ColorMatrixToApply = ColorMatrix.Identity;
        Assert.That(sprite.GetTexture(null!, handle), Is.SameAs(plain));
        Assert.That(sprite.GetTexture(null!, handle), Is.SameAs(plain), "The next frame");

        void SetMember(string name, object value) => typeof(DreamIcon).GetProperty(name)!.SetValue(icon, value);
        void SetField(string name, object value) => DreamIconTextureTests.SetField(icon, name, value);
    }

    /// <summary>
    /// An overlay or underlay that's gone since the last change gives its render target back, and its icon file forgets it
    /// </summary>
    [Test]
    public void OldOverlaysAreLetGo() {
        var clyde = IoCManager.Resolve<IClyde>();
        var dmi = new DMIResource(1, File.ReadAllBytes(Path.Join(TestContext.CurrentContext.TestDirectory, "DMProject", "Tests", "Icon", "hanoi.dmi")));
        SetField(IoCManager.Resolve<IDreamResourceManager>(), "_resourceCache", new Dictionary<int, DreamResource> { { 1, dmi } });

        var overlay = CreateAppearance(1, []);
        var appearances = new Dictionary<uint, ImmutableAppearance> { { 1, overlay } };
        for (uint id = 2; id < 12; id++)
            appearances.Add(id, CreateAppearance(id, [overlay]));
        var appearanceSystem = new ClientAppearanceSystem();
        appearanceSystem.SetAllAppearances(appearances);

        var pool = new RenderTargetPool(clyde);
        var icon = new DreamIcon(pool, IoCManager.Resolve<IDreamInterfaceManager>(), IoCManager.Resolve<IGameTiming>(), clyde, appearanceSystem);
        var handle = new Mock<DrawingHandleWorld>(Texture.White).Object;
        var matrix = new ColorMatrix(0, 1, 0, 0, 1, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0);
        var renderTargets = new HashSet<IRenderTexture>();
        for (uint id = 2; id < 12; id++) {
            icon.SetAppearance(id);

            foreach (var part in new[] { icon.Overlays[0], icon.Underlays[0] }) {
                new RendererMetaData { MainIcon = part, ColorMatrixToApply = matrix }.GetTexture(null!, handle);
                renderTargets.Add(part.CachedTexture!);
            }

            Assert.That(dmi.OnUpdateCallbacks, Has.Count.EqualTo(3), "The icon, its overlay and its underlay");

            // Render targets are only given back once the frame is over
            #pragma warning disable RA0002
            pool.HandleEndOfFrame();
            #pragma warning restore RA0002
        }

        Assert.That(renderTargets, Has.Count.LessThanOrEqualTo(5), "Used again");

        icon.Dispose();
        Assert.That(dmi.OnUpdateCallbacks, Is.Empty);

        static ImmutableAppearance CreateAppearance(uint id, ImmutableAppearance[] overlays) {
            var appearance = MutableAppearance.Get();
            appearance.Name = id.ToString();
            appearance.Icon = 1;
            appearance.IconState = "gradient";
            appearance.Overlays.AddRange(overlays);
            appearance.Underlays.AddRange(overlays);

            // Not by MarkRegistered(), as the server would want it back
            var result = new ImmutableAppearance(appearance, null);
            SetField(result, "_registeredId", id);
            return result;
        }
    }

    private static void SetField(object on, string name, object value) {
        on.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(on, value);
    }
}
