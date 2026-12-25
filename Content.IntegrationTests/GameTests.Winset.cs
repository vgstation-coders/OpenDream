using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenDreamClient.Interface;
using Robust.Shared.IoC;
using Robust.Shared.Log;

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
        var client = StartClient(new ClientContentIntegrationOption {
            FailureLogLevel = LogLevel.Fatal, // What can't be read is logged as an error
            ContentBeforeIoC = () => IoCManager.Register<IDreamInterfaceManager, DreamInterfaceManager>(true)
        });
        await client.WaitIdleAsync();

        await client.WaitPost(() => {
            var interfaceManager = client.ResolveDependency<IDreamInterfaceManager>();
            interfaceManager.LoadInterfaceFromSource(WinsetSkin);
            interfaceManager.WinSet(id, winsetParams);

            var got = expected.Split(' ').Select(setting => {
                var name = setting.Substring(0, setting.IndexOf('=')).Split('.');
                return $"{name[0]}.{name[1]}={interfaceManager.WinGet(name[0], name[1])}";
            });
            Assert.That(string.Join(' ', got), Is.EqualTo(expected));
        });
        await client.WaitIdleAsync();
    }
}
