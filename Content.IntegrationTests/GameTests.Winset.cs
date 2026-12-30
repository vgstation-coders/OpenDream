using System;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenDreamClient.Interface;
using OpenDreamShared.Interface.DMF;
using Robust.Client.UserInterface;
using Robust.Shared.IoC;
using Robust.Shared.Log;
using Robust.Shared.Map;

namespace Content.IntegrationTests;

public sealed partial class GameTests {
    private const string WinsetSkin =
        """
        macro "macro"

        window "main"
        	elem "main"
        		type = MAIN
        		size = 640x480
        		is-default = true
        		macro = "macro"
        	elem "lab1"
        		type = LABEL
        		size = 200x20
        		text = "one"
        	elem "lab2"
        		type = LABEL
        		size = 200x20
        		text = "two"
        	elem "lab3"
        		type = LABEL
        		size = 200x20
        		text = "three"
        	elem "lab4"
        		type = LABEL
        		size = 200x20
        		text = "four"
        	elem "btn"
        		type = BUTTON
        		size = 200x20
        	elem "input"
        		type = INPUT
        		size = 200x20
        """;

    /// <summary>
    /// A winset() on real controls, in a client of its own
    /// </summary>
    /// <param name="expected">What winget() gives after it</param>
    // Words after an unquoted value don't stop the rest
    [TestCase(null, "lab1.text=HP [100/100];lab2.text=x", "lab1.text=HP lab2.text=x")]
    [TestCase(null, "lab1.text=[Captain] Bob", "lab1.text=[Captain]")]
    // They only do something if they're settings of the element, which they empty
    [TestCase("input", "text=a b", "input.text=a")]
    [TestCase("lab1", "text=my parent", "lab1.text=my")]
    [TestCase("lab1", "text=my id", "lab1.text=my")]
    [TestCase("lab1", "text=a lab2.text", "lab1.text=a lab2.text=two")]
    [TestCase("lab1", "text=a is-visible", "lab1.text=a lab1.is-visible=0")]
    [TestCase("lab1", "text;is-visible=false", "lab1.text= lab1.is-visible=0")]
    [TestCase(null, "id=lab1;text=my parent", "lab1.text=my")]
    [TestCase(null, "id=lab1;text=my id", "lab1.text=my")]
    [TestCase(null, "lab1.text=a text;lab2.text", "lab1.text=a lab2.text=")]
    // A condition that can't be read is false
    [TestCase(null, "id=lab1;elem=a?text=b;lab2.text=x", "lab1.text=one lab2.text=x")]
    [TestCase(null, "lab1.text=one?lab2.text=a:lab2.text=b", "lab2.text=a")]
    [TestCase(null, "lab1.text!=one?lab2.text=a:lab2.text=b", "lab2.text=b")]
    public async Task WinsetSetsControls(string id, string winsetParams, string expected) {
        await OnInterface(interfaceManager => {
            interfaceManager.WinSet(id, winsetParams);

            var got = expected.Split(' ').Select(setting => {
                var name = setting.Substring(0, setting.IndexOf('=')).Split('.');
                return $"{name[0]}.{name[1]}={interfaceManager.WinGet(name[0], name[1])}";
            });
            Assert.That(string.Join(' ', got), Is.EqualTo(expected));
        });
    }

    /// <summary>
    /// A value only loses the quotes around it once. Those that are part of the text stay, also after another winset.
    /// </summary>
    [TestCase("\"")]
    [TestCase("\"hi\"")]
    [TestCase("\"a\" and \"b\"")]
    [TestCase("a\\\"b")]
    public async Task QuotesInTextStay(string text) {
        await OnInterface(interfaceManager => {
            var asArg = $"\"{text.Replace("\\", "\\\\").Replace("\"", "\\\"")}\"";

            interfaceManager.WinSet("lab1", $"text={asArg}");
            interfaceManager.WinSet(null, $"lab2.text={asArg}");
            interfaceManager.WinSet("input", $"text={asArg}");
            interfaceManager.WinSet("lab1", "is-visible=false");
            interfaceManager.WinSet("lab2", "is-visible=false");

            Assert.Multiple(() => {
                Assert.That(interfaceManager.WinGet("lab1", "text"), Is.EqualTo(text));
                Assert.That(interfaceManager.WinGet("lab2", "text"), Is.EqualTo(text));
                Assert.That(interfaceManager.WinGet("input", "text"), Is.EqualTo(text));
            });
        });
    }

    /// <summary>
    /// The mouse goes to what's under a disabled control, as when a tooltip covers the button it's about
    /// </summary>
    [TestCase("browser")]
    [TestCase("child")]
    public async Task DisabledControlLeavesTheMouseToWhatsUnderIt(string type) {
        await OnInterface(interfaceManager => {
            interfaceManager.WinSet("cover", $"parent=main;type={type};size=200x20;is-disabled=true");

            // The skin's last control, on top of the others until now
            var input = interfaceManager.Windows["main"].ChildControls.Single(control => control.Id.Value == "input").UIElement;
            Assert.That(ControlUnderMouse(), Is.SameAs(input));

            interfaceManager.WinSet("cover", "is-disabled=false");
            Assert.That(ControlUnderMouse(), Is.Not.Null.And.Not.SameAs(input));

            interfaceManager.WinSet("cover", "is-disabled=true");
            Assert.That(ControlUnderMouse(), Is.SameAs(input));

            Control ControlUnderMouse() {
                interfaceManager.WinGet("cover", "size"); // Lays the window out
                var middle = input.GlobalPixelPosition + input.PixelSize / 2;
                return IoCManager.Resolve<IUserInterfaceManager>().MouseGetControl(new ScreenCoordinates(middle, input.Window.Id));
            }
        });
    }

    [Test]
    public async Task MacroNamesUsePlusSigns() {
        await OnInterface(interfaceManager => {
            interfaceManager.WinSet("anyUp", "parent=macro;name=\"Any UP\";command=\"say \\\"hi\\\"\"");

            Assert.That(interfaceManager.WinGet("anyUp", "name"), Is.EqualTo("Any+UP"));
            Assert.That(interfaceManager.WinGet("anyUp", "command"), Is.EqualTo("say \"hi\""));
        });
    }

    /// <summary>
    /// The text of another control, such as what a player wrote, can't set anything else or run a command
    /// where a .winset fills it in
    /// </summary>
    [Test]
    public async Task LookedUpTextStaysText(
        [Values(
            "lab1.text=[[lab2.text]]",
            "lab1.text=\"[[lab2.text]]\"",
            "lab1.text='[[lab2.text]]'",
            "lab1.text=x[[lab2.text]]",
            "lab1.text=\"x[[lab2.text]]\"",
            "lab3.text=three?lab1.text=x[[lab2.text]]:lab1.text=no",
            "lab3.text=three?lab1.text=[[lab2.text]]",
            "lab3.text=three?lab1.text=\"[[lab2.text]]\":lab1.text=no",
            "lab3.text=x?lab1.text=no:lab1.text=[[lab2.text]]",
            "lab2.text=[[lab2.text]]?lab1.text=[[lab2.text]]",
            "lab2.text=\"[[lab2.text]]\"?lab1.text=\"[[lab2.text]]\"")] string winset,
        [Values] bool fromWinset) {
        string[] starts = ["a", "a;", "a:", "a?", "a&", "a ", "a\"", "a\";", "a\":", "a\"?", "a\" ", "a';", "a\\\";", "a\\;", "\";", "%22;"];
        string[] ends = ["lab3.text=set", "command=.winset+lab4.text=ran", "command=\".winset lab4.text=ran\""];

        await OnInterface(interfaceManager => {
            Assert.Multiple(() => {
                foreach (var text in from start in starts from end in ends select start + end) {
                    interfaceManager.WinSet(null, $"lab2.text={new DMFPropertyString(text).AsArg()};lab3.text=three;lab4.text=four");
                    RunSkinCommand(interfaceManager, $".winset \"{winset}\"", fromWinset);

                    var expected = winset.Contains("x[[") ? $"x{text}" : text;
                    Assert.That(interfaceManager.WinGet("lab1", "text"), Is.EqualTo(expected));
                    Assert.That(interfaceManager.WinGet("lab3", "text"), Is.EqualTo("three"), text);
                    Assert.That(interfaceManager.WinGet("lab4", "text"), Is.EqualTo("four"), text);
                }
            });
        });
    }

    [TestCase(".winset lab1.text=[[lab2.size]]", "200x20")] // How vgstation13 notes the size of its window
    [TestCase(".winset \"lab1.text=[[lab2.size]]\"", "200x20")]
    [TestCase(".winset \"lab1.text=\"[[lab2.size]]\"\"", "200x20")]
    [TestCase(".winset \"lab1.text=x[[lab2.text]]y[[lab3.text as raw]]\"", "xtwoythree")]
    [TestCase(".winset \"lab1.text=x+[[lab2.text]]%2By\"", "x two+y")]
    [TestCase(".winset \"lab1.text=%5B%5Blab2.text%5D%5D\"", "[[lab2.text]]")] // An encoded one is text
    [TestCase(".winset \"lab2.text=x;lab1.text=[[lab2.text]]\"", "two")] // From before anything is set
    [TestCase(".winset \"command=\".winset lab1.text=[[lab2.text]]\"\"", "two")]
    [TestCase(".winset \"lab1.text=[[lab2.text as arg]]\"", "two")] // The quotes are for the winset to read
    [TestCase(".winset \"lab1.text=[[lab2.text as string]]\"", "two")]
    [TestCase(".winset \"lab1.text=\"[[lab2.text as json]]\"\"", "two")]
    public async Task WinsetCommandFillsInLookups(string command, string expected) {
        await OnInterface(interfaceManager => {
            RunSkinCommand(interfaceManager, command, fromWinset: false);
            Assert.That(interfaceManager.WinGet("lab1", "text"), Is.EqualTo(expected));

            interfaceManager.LoadInterfaceFromSource(WinsetSkin);
            RunSkinCommand(interfaceManager, command, fromWinset: true);

            Assert.That(interfaceManager.WinGet("lab1", "text"), Is.EqualTo(expected));
        });
    }

    /// <summary>
    /// A command that's only set gets what's filled in when it runs, so that can't become more of the command
    /// </summary>
    [TestCase("btn.command")]
    [TestCase("btn.%20command")]
    [TestCase("main.on-size")]
    public async Task CommandOfAnElementFillsInItsLookupsWhenItRuns(string setting) {
        await OnInterface(interfaceManager => {
            interfaceManager.WinSet(null, "lab2.text=\"x;lab3.text=set\"");
            interfaceManager.RunCommand($".winset \"{setting}=\".winset lab1.text=[[lab2.text]]\"\"");

            var command = interfaceManager.WinGet(setting.Split('.')[0], setting.Split('.')[1].Replace("%20", ""));
            Assert.That(command, Is.EqualTo(".winset lab1.text=[[lab2.text]]"));

            interfaceManager.RunCommand(command);
            Assert.That(interfaceManager.WinGet("lab1", "text"), Is.EqualTo("x;lab3.text=set"));
            Assert.That(interfaceManager.WinGet("lab3", "text"), Is.EqualTo("three"));
        });
    }

    [TestCase("lab2.text")]
    [TestCase("lab2.text as raw")]
    public async Task LookupOfItselfStaysText(string lookup) {
        await OnInterface(interfaceManager => {
            interfaceManager.WinSet("lab2", $"text=\"[[{lookup}]]\"");
            RunSkinCommand(interfaceManager, $".winset \"lab1.text=[[{lookup}]]\"", fromWinset: false);
            Assert.That(interfaceManager.WinGet("lab1", "text"), Is.EqualTo($"[[{lookup}]]"));
        });
    }

    /// <summary>
    /// Runs a command as a button does, or as winset(usr, null, "command=...") does
    /// </summary>
    private static void RunSkinCommand(IDreamInterfaceManager interfaceManager, string command, bool fromWinset) {
        if (fromWinset)
            interfaceManager.WinSet(null, $"command={new DMFPropertyString(command).AsArg()}");
        else
            interfaceManager.RunCommand(command);
    }

    private async Task OnInterface(Action<IDreamInterfaceManager> action) {
        var client = StartClient(new ClientContentIntegrationOption {
            FailureLogLevel = LogLevel.Fatal, // What can't be read is logged as an error
            ContentBeforeIoC = () => IoCManager.Register<IDreamInterfaceManager, DreamInterfaceManager>(true)
        });
        await client.WaitIdleAsync();

        await client.WaitPost(() => {
            var interfaceManager = client.ResolveDependency<IDreamInterfaceManager>();
            interfaceManager.LoadInterfaceFromSource(WinsetSkin);
            action(interfaceManager);
        });
        await client.WaitIdleAsync();
    }
}
