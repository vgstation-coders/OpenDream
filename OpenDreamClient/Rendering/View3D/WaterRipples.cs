namespace OpenDreamClient.Rendering.View3D;

/// <summary>
/// The rings that spread over the water from whoever stands or walks in it
/// </summary>
internal sealed class WaterRipples {
    /// <summary>The most there are at once, as in water.swsl</summary>
    public const int Most = 16;

    /// <summary>How long one lasts, in seconds, as in water.swsl</summary>
    private const float Life = 1.8f;

    /// <summary>How far someone walks before they make another, in tiles</summary>
    private const float Stride = 0.45f;

    /// <summary>How long someone stands still before they make another, in seconds</summary>
    private const float Pause = 1.5f;

    private const float WalkingStrength = 1f, StandingStrength = 0.4f;

    private struct Wader {
        public Vector2 At;
        public double Since;
        public double Seen;
    }

    /// <summary>Where each is, in tiles from the corner given to <see cref="Update"/></summary>
    public readonly Vector2[] Middles = new Vector2[Most];

    /// <summary>How long ago each started, in seconds, and how strong it is</summary>
    public readonly Vector2[] States = new Vector2[Most];

    public int Count { get; private set; }

    private readonly (Vector2 At, double Start, float Strength)[] _ripples = new (Vector2, double, float)[Most];
    private readonly Dictionary<EntityUid, Wader> _waders = new();
    private readonly List<EntityUid> _gone = new();

    /// <summary>
    /// Notes someone in the water, who may make a ripple
    /// </summary>
    /// <param name="who">Who it is</param>
    /// <param name="at">Where, in map coordinates</param>
    /// <param name="now">The time, in seconds</param>
    public void Note(EntityUid who, Vector2 at, double now) {
        // Those who come into view together don't make their ripples together
        if (!_waders.TryGetValue(who, out var wader))
            wader = new Wader { At = at, Since = now - Pause * ((uint)who.GetHashCode() % 8 / 8f) };

        wader.Seen = now;
        var walked = (at - wader.At).LengthSquared() > Stride * Stride;
        if ((walked || now - wader.Since > Pause) && TryAdd(at, now, walked ? WalkingStrength : StandingStrength)) {
            wader.At = at;
            wader.Since = now;
        }

        _waders[who] = wader;
    }

    /// <summary>
    /// Works out where the ripples are now
    /// </summary>
    /// <param name="now">The time, in seconds</param>
    /// <param name="corner">What <see cref="Middles"/> are measured from, in map coordinates</param>
    public void Update(double now, Vector2 corner) {
        Count = 0;
        foreach (var (at, start, strength) in _ripples) {
            var age = (float)(now - start);
            if (strength <= 0 || age < 0 || age > Life)
                continue;

            Middles[Count] = at - corner;
            States[Count++] = new Vector2(age, strength);
        }

        _gone.Clear();
        foreach (var (who, wader) in _waders) {
            if (now - wader.Seen > 1)
                _gone.Add(who);
        }

        foreach (var who in _gone)
            _waders.Remove(who);
    }

    public void Clear() {
        Array.Clear(_ripples);
        _waders.Clear();
        Count = 0;
    }

    /// <summary>
    /// Starts a ripple. If there are as many as there can be, one from walking replaces the oldest of the weakest, and others
    /// have to wait.
    /// </summary>
    private bool TryAdd(Vector2 at, double now, float strength) {
        var replaced = 0;
        for (var i = 0; i < Most; i++) {
            var (_, start, other) = _ripples[i];
            if (other <= 0 || now - start > Life) {
                _ripples[i] = (at, now, strength);
                return true;
            }

            if ((other, start).CompareTo((_ripples[replaced].Strength, _ripples[replaced].Start)) < 0)
                replaced = i;
        }

        if (strength < WalkingStrength)
            return false;

        _ripples[replaced] = (at, now, strength);
        return true;
    }
}
