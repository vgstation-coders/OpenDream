using OpenDreamShared.Dream;
using Robust.Server.Player;
using Robust.Shared.Enums;
using System.Diagnostics.CodeAnalysis;
using OpenDreamShared.Network.Messages;
using Robust.Shared.Player;
using System.Diagnostics;
using System.Threading;
using OpenDreamRuntime.Objects;
using OpenDreamRuntime.Objects.Types;
using OpenDreamRuntime.Replays;
using Robust.Shared.Map;
using Robust.Shared.Serialization;
using AnimateCall = OpenDreamShared.Rendering.AnimateCall;
using SharedAppearanceSystem = OpenDreamShared.Rendering.SharedAppearanceSystem;

namespace OpenDreamRuntime.Rendering;

public sealed partial class ServerAppearanceSystem : SharedAppearanceSystem {
    public ImmutableAppearance DefaultAppearance = default!;

    /// <summary>
    /// Each appearance gets a unique ID when marked as registered. Here we store these as a key -> weakref in a weaktable, which does not count
    /// as a hard ref but allows quick lookup. Each object which holds an appearance MUST hold that ImmutableAppearance until it is no longer
    /// needed or it will be GC'd. Overlays & underlays are stored as hard refs on the ImmutableAppearance so you only need to hold the main appearance.
    /// </summary>
    private readonly HashSet<ProxyWeakRef> _appearanceLookup = new(ProxyWeakRefComparer.Instance);

    /// <summary>
    /// This system is used by the PVS thread, we need to be thread-safe
    /// </summary>
    private readonly Lock _lock = new();

    private readonly Queue<uint> _appearanceRemovalQueue = new();
    private readonly List<ImmutableAppearance> _appearanceSendQueue = new();
    private readonly Dictionary<uint, ProxyWeakRef> _idToAppearance = new();
    private uint _counter;

    /// <summary>
    /// The highest luminosity of any appearance made so far. It never goes down, so no atom is ever brighter.
    /// viewers() uses it to stop looking for lights early.
    /// </summary>
    public int MaxLuminosity => _maxLuminosity;

    private volatile int _maxLuminosity;

    private readonly Dictionary<(int X, int Y, int Z), SpriteAnimations> _turfAnimations = new();
    private uint _animateCallCount;

    /// <summary>The screen objects and images to flick() once this tick's DM code has run</summary>
    private readonly List<(DreamObject Target, FlickEvent Event)> _queuedFlicks = new();

    [Dependency] private DreamManager _dreamManager = default!;
    [Dependency] private AtomManager _atomManager = default!;
    [Dependency] private IPlayerManager _playerManager = default!;
    [Dependency] private IRobustSerializer _serializer = default!;
    [Dependency] private DreamReplayRecorder _replayRecorder = default!;

    public override void Initialize() {
        UpdatesOutsidePrediction = true;

        DefaultAppearance = new ImmutableAppearance(MutableAppearance.Default, this);
        DefaultAppearance.MarkRegistered(_counter++); //first appearance registered gets id 0, this is the blank default appearance
        ProxyWeakRef proxyWeakRef = new(DefaultAppearance);
        _appearanceLookup.Add(proxyWeakRef);
        _idToAppearance.Add(DefaultAppearance.MustGetId(), proxyWeakRef);
        //leaving this in as a sanity check for mutable and immutable appearance hashcodes covering all the same vars
        //if this debug assert fails, you've probably changed appearance var and not updated its counterpart
        Debug.Assert(DefaultAppearance.GetHashCode() == MutableAppearance.Default.GetHashCode());

        _playerManager.PlayerStatusChanged += OnPlayerStatusChanged;
    }

    public override void Shutdown() {
        _playerManager.PlayerStatusChanged -= OnPlayerStatusChanged;

        lock (_lock) {
            _appearanceLookup.Clear();
            _idToAppearance.Clear();
        }
    }

    public override void Update(float frameTime) {
        SendQueuedAppearances();

        base.Update(frameTime);
    }

    /// <summary>
    /// Sends clients the appearances registered and removed since the last call.
    /// </summary>
    /// <remarks>
    /// Also called after DM code runs each tick, which is after this system's Update().
    /// Otherwise a new appearance would reach clients a tick after the entity states that use it,
    /// and they'd show the change a tick late (an atom's new glide_size would only apply after its move started).
    /// </remarks>
    public void SendQueuedAppearances() {
        lock (_lock) {
            if (_appearanceSendQueue.Count > 0) {
                RaiseNetworkEvent(MakeNewAppearancesEvent(_appearanceSendQueue, _appearanceSendQueue.Count));
                _appearanceSendQueue.Clear();
            }

            if (_appearanceRemovalQueue.Count > 0) {
                var removalEvent = new RemoveAppearancesEvent(_appearanceRemovalQueue.ToArray());
                RaiseNetworkEvent(removalEvent);

                while (_appearanceRemovalQueue.TryDequeue(out var appearanceId)) {
                    var proxyWeakRef = _idToAppearance[appearanceId];

                    proxyWeakRef.TryGetTarget(out var appearance);
                    if (_appearanceLookup.TryGetValue(proxyWeakRef, out var weakRef)) {
                        //it is possible that a new appearance was created with the same hash before the GC got around to cleaning up the old one
                        if (weakRef.TryGetTarget(out var target) && !ReferenceEquals(target, appearance))
                            continue;

                        _appearanceLookup.Remove(proxyWeakRef);
                        _idToAppearance.Remove(appearanceId);
                    }
                }
            }
        }
    }

    private void OnPlayerStatusChanged(object? sender, SessionStatusEventArgs e) {
        if (e.NewStatus == SessionStatus.InGame) {
            //todo this is probably stupid slow
            var sendData = GetAllAppearances();

            Logger.GetSawmill("appearance").Debug($"Sending {sendData.Count} appearances to new player {e.Session.Name}");
            e.Session.Channel.SendMessage(new MsgAllAppearances(sendData));
        }
    }

    /// <summary>
    /// Every appearance that currently exists, by ID
    /// </summary>
    public Dictionary<uint, ImmutableAppearance> GetAllAppearances() {
        lock (_lock) {
            Dictionary<uint, ImmutableAppearance> appearances = new(_appearanceLookup.Count);

            foreach(ProxyWeakRef proxyWeakRef in _appearanceLookup){
                if(proxyWeakRef.TryGetTarget(out var immutable))
                    appearances.Add(immutable.MustGetId(), immutable);
            }

            return appearances;
        }
    }

    /// <summary>
    /// The event that sends clients these appearances
    /// </summary>
    public NewAppearancesEvent MakeNewAppearancesEvent(IEnumerable<ImmutableAppearance> appearances, int count) {
        using var compressed = MsgAllAppearances.CompressAppearances(appearances, count, _serializer);

        return new NewAppearancesEvent(compressed.ToArray());
    }

    private void RegisterAppearance(ImmutableAppearance immutableAppearance) {
        immutableAppearance.MarkRegistered(_counter++); //lets this appearance know it needs to do GC finaliser & get an ID

        ProxyWeakRef proxyWeakRef = new(immutableAppearance);
        _appearanceLookup.Add(proxyWeakRef);
        _idToAppearance.Add(immutableAppearance.MustGetId(), proxyWeakRef);
        _appearanceSendQueue.Add(immutableAppearance);
        _replayRecorder.AddAppearanceResources(immutableAppearance);
    }

    public ImmutableAppearance AddAppearance(MutableAppearance appearance, bool registerAppearance = true) {
        lock (_lock) {
            // Look for an existing appearance before making an ImmutableAppearance that would only be thrown away
            if (_appearanceLookup.GetAlternateLookup<MutableAppearance>().TryGetValue(appearance, out var weakReference) &&
                weakReference.TryGetTarget(out var originalImmutable)) {
                return originalImmutable;
            }

            ImmutableAppearance immutableAppearance = new(appearance, this);
            if (immutableAppearance.Luminosity > _maxLuminosity)
                _maxLuminosity = immutableAppearance.Luminosity;

            if (registerAppearance)
                RegisterAppearance(immutableAppearance);

            return immutableAppearance;
        }
    }

    public ImmutableAppearance AddAppearance(ImmutableAppearance appearance, bool registerAppearance = true) {
        lock (_lock) {
            if(_appearanceLookup.GetAlternateLookup<ImmutableAppearance>().TryGetValue(appearance, out var weakReference) && weakReference.TryGetTarget(out var originalImmutable)) {
                return originalImmutable;
            } else if (registerAppearance) {
                RegisterAppearance(appearance);
                return appearance;
            } else {
                return appearance;
            }
        }
    }

    //this should only be called by the ImmutableAppearance's finalizer
    [Access(typeof(ImmutableAppearance))]
    public override void RemoveAppearance(ImmutableAppearance appearance) {
        lock (_lock) {
            _appearanceRemovalQueue.Enqueue(appearance.MustGetId());
        }
    }

    public override ImmutableAppearance MustGetAppearanceById(uint appearanceId) {
        lock (_lock) {
            if(!_idToAppearance[appearanceId].TryGetTarget(out var result))
                throw new Exception($"Attempted to access deleted appearance ID ${appearanceId} in MustGetAppearanceByID()");
            return result;
        }
    }

    public bool TryGetAppearanceById(uint appearanceId, [NotNullWhen(true)] out ImmutableAppearance? appearance) {
        lock (_lock) {
            appearance = null;
            return _idToAppearance.TryGetValue(appearanceId, out var appearanceRef) && appearanceRef.TryGetTarget(out appearance);
        }
    }

    /// <summary>
    /// Registers an animate() call and its appearances
    /// </summary>
    /// <returns>The call for clients</returns>
    public AnimateCall AddAnimation(SpriteAnimations animations, AnimateCall call, ImmutableAppearance start, ImmutableAppearance end) {
        start = AddAppearance(start);
        end = AddAppearance(end);

        return animations.Add(call with {
            Number = ++_animateCallCount,
            StartAppearanceId = start.MustGetId(),
            EndAppearanceId = end.MustGetId()
        }, start, end);
    }

    /// <summary>
    /// Has clients near a turf animate it
    /// </summary>
    public void AnimateTurf(DreamObjectTurf turf, AnimateCall call, ImmutableAppearance start, ImmutableAppearance end) {
        foreach (var (position, otherAnimations) in _turfAnimations) {
            if (!otherAnimations.Prune(call.Time))
                _turfAnimations.Remove(position);
        }

        if (!_turfAnimations.TryGetValue((turf.X, turf.Y, turf.Z), out var animations)) {
            animations = new();
            _turfAnimations.Add((turf.X, turf.Y, turf.Z), animations);
        }

        var animateEvent = new TurfAnimationEvent(_dreamManager.GetClientReference(turf), AddAnimation(animations, call, start, end));

        RaiseNetworkEvent(animateEvent, Filter.Pvs(new MapCoordinates(turf.X, turf.Y, new(turf.Z))));
    }

    /// <summary>
    /// Has clients that see an atom or image show an icon's animation on it once
    /// </summary>
    public void Flick(DreamObject target, int iconId, string? iconState) {
        var clientRef = target is DreamObjectImage image
            ? new ClientObjectReference(GetNetEntity(image.Entity))
            : _dreamManager.GetClientReference((DreamObjectAtom)target);
        var flickEvent = new FlickEvent(clientRef, iconId, iconState);
        _replayRecorder.AddResource(iconId);

        // A screen object may only be added to client.screen after the flick(), and an image to client.images
        if (target is DreamObjectImage or DreamObjectMovable { SpriteComponent.ScreenLocation: not null })
            _queuedFlicks.Add((target, flickEvent));
        else
            RaiseNetworkEvent(flickEvent, FilterNear((DreamObjectAtom)target));
    }

    /// <summary>
    /// Sends the flicks of images to the clients that have them in client.images, and those of screen objects to the
    /// clients that have them in client.screen, or see them on the map. Called after DM code runs each tick.
    /// </summary>
    public void SendQueuedFlicks() {
        foreach (var (target, flickEvent) in _queuedFlicks) {
            if (target.Deleted)
                continue;

            var filter = target is DreamObjectAtom atom ? FilterNear(atom) : Filter.Empty();
            foreach (var connection in _dreamManager.Connections) {
                DreamList? shown = target is DreamObjectImage ? connection.Client?.Images : connection.Client?.Screen;

                if (connection.Session != null && shown?.ContainsKey(new(target)) is true)
                    filter.AddPlayer(connection.Session);
            }

            RaiseNetworkEvent(flickEvent, filter);
        }

        _queuedFlicks.Clear();
    }

    private Filter FilterNear(DreamObjectAtom atom) {
        var position = _atomManager.GetAtomPosition(atom);

        return Filter.Pvs(new MapCoordinates(position.X, position.Y, new(position.Z)));
    }
}

//this class lets us hold a weakref and also do quick lookups in hash tables
internal sealed class ProxyWeakRef: IEquatable<ProxyWeakRef> {
    private readonly uint? _registeredId;
    private readonly int _hashCode;
    public bool TryGetTarget([NotNullWhen(true)] out ImmutableAppearance? target) => _weakRef.TryGetTarget(out target);
    public uint? RegisteredId => _registeredId;

    private readonly WeakReference<ImmutableAppearance> _weakRef;

    public ProxyWeakRef(ImmutableAppearance appearance) {
        appearance.TryGetId(out _registeredId);
        _weakRef = new(appearance);
        _hashCode = appearance.GetHashCode();
    }

    public override int GetHashCode() {
        return _hashCode;
    }

    public override bool Equals(object? obj) => obj is ProxyWeakRef proxy && Equals(proxy);

    public bool Equals(ProxyWeakRef? proxy) {
        if(proxy is null)
            return false;
        if(_registeredId is not null && _registeredId == proxy._registeredId)
            return true;
        if(_weakRef.TryGetTarget(out ImmutableAppearance? thisRef) && proxy._weakRef.TryGetTarget(out ImmutableAppearance? thatRef))
            return thisRef.Equals(thatRef);
        return false;
    }
}

/// <summary>
/// Lets the appearance lookup be searched with an appearance directly,
/// instead of with a new <see cref="ProxyWeakRef"/> (and its WeakReference) every time.
/// A lookup by appearance matches what a lookup by <c>new ProxyWeakRef(appearance)</c> would.
/// </summary>
internal sealed class ProxyWeakRefComparer : IEqualityComparer<ProxyWeakRef>,
    IAlternateEqualityComparer<ImmutableAppearance, ProxyWeakRef>,
    IAlternateEqualityComparer<MutableAppearance, ProxyWeakRef> {
    public static readonly ProxyWeakRefComparer Instance = new();

    // Same as the default comparer
    public bool Equals(ProxyWeakRef? x, ProxyWeakRef? y) {
        if (x is null)
            return y is null;
        return y is not null && x.Equals(y);
    }

    public int GetHashCode(ProxyWeakRef obj) => obj.GetHashCode();

    public bool Equals(ImmutableAppearance alternate, ProxyWeakRef other) {
        if (other.RegisteredId is { } otherId && alternate.TryGetId(out var id) && otherId == id)
            return true;
        return other.TryGetTarget(out var target) && target.Equals(alternate);
    }

    public int GetHashCode(ImmutableAppearance alternate) => alternate.GetHashCode();

    public ProxyWeakRef Create(ImmutableAppearance alternate) => new(alternate);

    // A MutableAppearance's hash code matches the ImmutableAppearance made from it
    public bool Equals(MutableAppearance alternate, ProxyWeakRef other) {
        return other.TryGetTarget(out var target) && target.EqualsMutable(alternate);
    }

    public int GetHashCode(MutableAppearance alternate) => alternate.GetHashCode();

    public ProxyWeakRef Create(MutableAppearance alternate) =>
        throw new NotSupportedException("Make an ImmutableAppearance to add to the lookup");
}
