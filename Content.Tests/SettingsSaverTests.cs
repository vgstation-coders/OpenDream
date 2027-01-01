using System.Reflection;
using Moq;
using NUnit.Framework;
using OpenDreamClient;
using OpenDreamShared;
using Robust.Shared.Configuration;

namespace Content.Tests;

/// <summary>
/// When the client writes the player's settings to their settings file
/// </summary>
[TestFixture]
public sealed class SettingsSaverTests {
    private Mock<IConfigurationManager> _config = default!;
    private SettingsSaver _saver = default!;
    private int _saves;

    [SetUp]
    public void Initialize() {
        _saves = 0;
        _config = new Mock<IConfigurationManager>();
        _config.Setup(config => config.SaveToFile()).Callback(() => _saves++);

        _saver = new SettingsSaver();
        typeof(SettingsSaver).GetField("_configurationManager", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(_saver, _config.Object);
        _saver.Initialize();
    }

    [Test]
    public void SavesOnceTheChangesStop() {
        // As dragging a slider does
        for (var i = 0; i < 10; i++) {
            Change(OpenDreamCVars.View3D);
            _saver.FrameUpdate(0.5f);
        }

        Assert.That(_saves, Is.Zero, "Still changing");

        _saver.FrameUpdate(5f);
        _saver.FrameUpdate(5f);
        Assert.That(_saves, Is.EqualTo(1), "Stopped changing");
    }

    [Test]
    public void LeavesOutWhatServersSet() {
        Change(OpenDreamCVars.PixelShadows); // Not archived
        Change(OpenDreamCVars.LightBounce); // Replicated
        _saver.FrameUpdate(5f);
        _saver.Stop();

        Assert.That(_saves, Is.Zero);
    }

    [Test]
    public void SavesWhatIsWaitingWhenStoppedAndNothingAfter() {
        Change(OpenDreamCVars.View3D);
        _saver.Stop();
        Assert.That(_saves, Is.EqualTo(1), "What was waiting");

        Change(OpenDreamCVars.View3D);
        _saver.FrameUpdate(5f);
        _saver.Stop();
        Assert.That(_saves, Is.EqualTo(1), "What changed after");
    }

    private void Change<T>(CVarDef<T> cvar) where T : notnull {
        // Only the engine can make a CVarChangeInfo with a name in it
        _config.Setup(config => config.GetCVarFlags(It.IsAny<string>())).Returns(cvar.Flags);
        _config.Raise(config => config.OnCVarValueChanged += null, default(CVarChangeInfo));
    }
}
