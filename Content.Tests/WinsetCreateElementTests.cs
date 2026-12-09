using System.Collections.Generic;
using NUnit.Framework;
using OpenDreamClient.Interface;
using OpenDreamShared.Interface.Descriptors;
using Robust.Shared.IoC;
using Robust.Shared.Serialization.Manager;
using Robust.UnitTesting;

namespace Content.Tests;

/// <summary>
/// Creating a control with winset(), e.g. winset(usr, "newbutton", "parent=mainwindow;type=button")
/// </summary>
[TestFixture]
public sealed class WinsetCreateElementTests : ContentUnitTest {
    public override UnitTestProject Project => UnitTestProject.Client;

    protected override void OverrideIoC() {
        base.OverrideIoC();

        // The real one needs a running client
        IoCManager.Register<IDreamInterfaceManager, DummyDreamInterfaceManager>(overwrite: true);
    }

    [OneTimeSetUp]
    public void InitializeSerialization() {
        // RobustUnitTest leaves it uninitialized
        IoCManager.Resolve<ISerializationManager>().Initialize();
    }

    [TestCase("browser")]
    [TestCase("Browser")]
    [TestCase("BROWSER")]
    public void TypeIsCaseInsensitive(string type) {
        var serializationManager = IoCManager.Resolve<ISerializationManager>();
        var mapWindow = new WindowDescriptor("mapwindow");

        // What vgstation13's tooltips winset on every login, before browse()ing into the new control.
        // A lower-case type used to create nothing, so that browse() opened an empty popup window instead.
        var descriptor = mapWindow.CreateChildDescriptor(serializationManager, new Dictionary<string, string> {
            ["id"] = "tooltip123",
            ["parent"] = "mapwindow",
            ["type"] = type,
            ["pos"] = "0,0",
            ["size"] = "1x1",
            ["is-visible"] = "false",
            ["background-color"] = "#000"
        });

        Assert.That(descriptor, Is.InstanceOf<ControlDescriptorBrowser>());
        Assert.That(mapWindow.ControlDescriptors, Does.Contain(descriptor));

        // The same as a DMF-defined browser, which winexists() reports
        Assert.That(descriptor!.Type.Value, Is.EqualTo("BROWSER"));
    }
}
