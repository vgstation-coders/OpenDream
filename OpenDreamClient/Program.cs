using Robust.Client;

namespace OpenDreamClient;

/// <summary>
/// Starts a client that was built from source. Players never run this: the launcher has its own way in,
/// which always turns the sandbox on.
/// </summary>
internal static class Program {
    [STAThread]
    public static void Main(string[] args) {
        ContentStart.StartLibrary(args, new GameControllerOptions {
            // With the sandbox on, RT loads content from memory instead of from its file.
            // This executable is content, so that would be a second copy of code that's already loaded, and the
            // types of one copy don't match the other's. SandboxTests checks content against the sandbox instead.
            Sandboxing = false
        });
    }
}
