#nullable enable
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenDreamRuntime;
using OpenDreamRuntime.Objects;
using Robust.Client;
using Robust.Shared.Network;

namespace Content.IntegrationTests;

public sealed partial class GameTests {
    /// <summary>
    /// A player plays as the key /world/opendream_key() gives them, which is how a game links an account to an old
    /// BYOND key. The game gets the account's ID, the same one client.opendream_user_id has.
    /// </summary>
    [Test]
    public async Task OpenDreamKeyGivesKey() {
        await CallTestProc("set_test_key", new DreamValue("KeyLinker"), new DreamValue("Linked Key"));
        var client = await ConnectTestClient("KeyLinker");

        try {
            Assert.That(client.InGame && !client.Denied);

            var connection = await GetTestConnection("KeyLinker");
            var userId = await CallTestProc("get_test_key_user_id", new DreamValue("KeyLinker"));
            await _server.WaitAssertion(() => {
                Assert.That(connection, Is.Not.Null);
                Assert.Multiple(() => {
                    Assert.That(connection!.Key, Is.EqualTo("Linked Key"));
                    Assert.That(connection.Mob?.Key, Is.EqualTo("Linked Key"));
                    Assert.That(connection.Client!.GetVariable("ckey"), Is.EqualTo(new DreamValue("linkedkey")));
                    Assert.That(connection.Client.GetVariable("opendream_user_id"),
                        Is.EqualTo(new DreamValue(connection.Session!.UserId.ToString())));
                    Assert.That(userId, Is.EqualTo(new DreamValue(connection.Session.UserId.ToString())));
                });
            });
        } finally {
            await DisconnectTestClient(client);
        }
    }

    /// <summary>
    /// A player /world/opendream_key() gives no key can't join, rather than getting the key of their account's name
    /// </summary>
    [Test]
    public async Task OpenDreamKeyNoKeyRefused() {
        await CallTestProc("set_test_key", new DreamValue("KeyLess"), DreamValue.Null);
        var client = await ConnectTestClient("KeyLess");

        try {
            Assert.That(client.Denied && !client.InGame);
            Assert.That(await GetTestConnection("KeyLess"), Is.Null);
        } finally {
            await DisconnectTestClient(client);
        }
    }

    /// <summary>
    /// Two accounts can't play as the same key at once. The one who's already playing stays.
    /// </summary>
    [Test]
    public async Task OpenDreamKeyInUseRefused() {
        var playing = await GetPlayingConnection();
        await CallTestProc("set_test_key", new DreamValue("KeyTwin"), new DreamValue(playing.Key.ToUpperInvariant())); // The same ckey
        var client = await ConnectTestClient("KeyTwin");

        try {
            Assert.That(client.Denied && !client.InGame);
            Assert.That(await GetTestConnection("KeyTwin"), Is.Null);
            Assert.That(await GetPlayingConnection(), Is.SameAs(playing));
            Assert.That(playing.Session, Is.Not.Null);
        } finally {
            await DisconnectTestClient(client);
        }
    }

    /// <summary>
    /// Someone whose key changed while they were away, such as by linking their account, comes back as their new key
    /// </summary>
    [Test]
    public async Task OpenDreamKeyChangesOnRejoin() {
        var client = await ConnectTestClient("KeyRejoiner");
        DreamConnection? before;
        try {
            before = await GetTestConnection("KeyRejoiner");
            Assert.That(before?.Key, Is.EqualTo("KeyRejoiner"));
        } finally {
            await DisconnectTestClient(client);
        }

        await CallTestProc("set_test_key", new DreamValue("KeyRejoiner"), new DreamValue("Rejoined Key"));
        client = await ConnectTestClient("KeyRejoiner");
        try {
            var after = await GetTestConnection("KeyRejoiner");
            await _server.WaitAssertion(() => {
                Assert.That(after, Is.Not.Null.And.Not.SameAs(before));
                Assert.Multiple(() => {
                    Assert.That(after!.Key, Is.EqualTo("Rejoined Key"));
                    Assert.That(after.Mob?.Key, Is.EqualTo("Rejoined Key"));
                    Assert.That(_server.ResolveDependency<DreamManager>().Connections, Does.Not.Contain(before));
                });
            });
        } finally {
            await DisconnectTestClient(client);
        }
    }

    private async Task<DreamValue> CallTestProc(string procName, params DreamValue[] arguments) {
        var returned = DreamValue.Null;

        await _server.WaitPost(() => {
            Assert.That(_server.ResolveDependency<DreamObjectTree>().TryGetGlobalProc(procName, out var proc));

            DreamThread.Run(procName, async state => {
                returned = await state.Call(proc!, null, null, arguments);
                return DreamValue.Null;
            }).Dispose();
        });

        return returned;
    }

    private sealed class KeyTestClient(ClientIntegrationInstance instance) {
        public readonly ClientIntegrationInstance Instance = instance;
        public bool Denied;

        public bool InGame => Instance.ResolveDependency<IBaseClient>().RunLevel == ClientRunLevel.InGame;
    }

    private async Task<KeyTestClient> ConnectTestClient(string name) {
        var client = new KeyTestClient(StartClient());
        await client.Instance.WaitIdleAsync();
        client.Instance.SetConnectTarget(_server);
        await client.Instance.WaitPost(() => {
            var netManager = client.Instance.ResolveDependency<IClientNetManager>();
            netManager.ConnectFailed += (_, _) => client.Denied = true;
            netManager.ClientConnect(null!, 0, name);
        });

        await RunTicksWithTestClient(client.Instance, 20);
        return client;
    }

    /// <summary>Disconnects a client if it got in, so that the other tests have the only player</summary>
    private async Task DisconnectTestClient(KeyTestClient client) {
        if (!client.Instance.ResolveDependency<IClientNetManager>().IsConnected)
            return;

        await client.Instance.WaitPost(() => client.Instance.ResolveDependency<IBaseClient>().DisconnectFromServer("Test"));
        await RunTicksWithTestClient(client.Instance, 10);
    }

    /// <summary>The other tests' client has to keep up with the server too</summary>
    private async Task RunTicksWithTestClient(ClientIntegrationInstance client, int ticks) {
        for (var i = 0; i < ticks; i++) {
            await RunTicksSync(_client, _server, 1);
            await client.WaitRunTicks(1);
        }
    }

    /// <summary>The connection of the player connected with this account name, if they're in</summary>
    private async Task<DreamConnection?> GetTestConnection(string name) {
        DreamConnection? connection = null;
        await _server.WaitPost(() => connection = _server.ResolveDependency<DreamManager>().Connections
            .SingleOrDefault(c => c.Session?.Name == name));
        return connection;
    }

    /// <summary>The connection of the other tests' client</summary>
    private async Task<DreamConnection> GetPlayingConnection() {
        DreamConnection? connection = null;
        await _server.WaitPost(() => connection = _server.ResolveDependency<DreamManager>().Connections
            .Single(c => c.Session != null));
        return connection!;
    }
}
