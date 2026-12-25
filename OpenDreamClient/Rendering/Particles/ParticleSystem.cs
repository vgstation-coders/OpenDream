using OpenDreamClient.Resources;
using OpenDreamClient.Resources.ResourceTypes;
using OpenDreamShared.Dream;
using OpenDreamShared.Rendering;
using Robust.Client.Graphics;
using Robust.Shared.Random;

namespace OpenDreamClient.Rendering.Particles;

/// <summary>
/// The particles of one object. They're drawn as an image of a fixed size that's centered on the object's icon.
/// Their numbers are for ticks of 0.1 seconds. Drift and friction change them in steps shorter than that, and in between
/// steps they carry on smoothly.
/// </summary>
public sealed class ParticleSystem(IDreamResourceManager resources, IRobustRandom random, TimeSpan now) {
    private const float TickSeconds = 0.1f;
    private const float Tolerance = 0.0001f; // In ticks

    /// <summary>
    /// How many ticks a step lasts. BYOND took 30 steps a second with a client.fps of 60, and 10 with one of 10. The shorter
    /// they are the less random drift scatters the particles, as each step has its own random number.
    /// </summary>
    private const float StepTicks = 1 / 3f;

    /// <summary>
    /// How much is made up for at once after not being drawn for a while. Most particles are long gone after this many ticks.
    /// </summary>
    private const float MaxTicksAtOnce = 50;

    /// <summary>
    /// The size of the image the particles are cut off at
    /// </summary>
    public Vector2i RenderSize => new(Math.Max(_data.Width, 0), Math.Max(_data.Height, 0));

    private DreamParticlesComponent.ParticleData _data = new();
    private LoadedIcon[] _icons = [];

    /// <summary>The particles there are, from the first to the last drawn</summary>
    private Particle[] _particles = [];
    private int _count;

    /// <summary>What to draw this frame, see <see cref="Update"/></summary>
    internal readonly List<DrawnParticle> Drawn = new();

    private TimeSpan _updated = now;
    private float _stepProgress; // In ticks
    private float _toSpawn;

    public void SetData(DreamParticlesComponent.ParticleData data) {
        _data = data;

        _icons = new LoadedIcon[data.Icons.Length];
        for (var i = 0; i < _icons.Length; i++) {
            var icon = _icons[i] = new LoadedIcon { State = data.Icons[i].IconState };
            resources.LoadResourceAsync<DMIResource>(data.Icons[i].Icon, dmi => icon.DMI = dmi);
        }
    }

    /// <summary>
    /// Moves the particles on to a time, and works out what they look like
    /// </summary>
    /// <param name="time">The time since the game started</param>
    /// <param name="cutOff">Whether any of them goes past the edges of <see cref="RenderSize"/></param>
    /// <returns>Whether there's anything to draw</returns>
    public bool Update(TimeSpan time, out bool cutOff) {
        var ticksLeft = Math.Min((float)(time - _updated).TotalSeconds / TickSeconds, MaxTicksAtOnce);
        _updated = time;

        while (ticksLeft > 0) {
            var ticks = Math.Min(ticksLeft, StepTicks - _stepProgress);
            ticksLeft -= ticks;
            _stepProgress += ticks;
            Advance(ticks);

            if (_stepProgress > StepTicks - Tolerance) {
                _stepProgress = 0;
                for (var i = 0; i < _count; i++)
                    StartStep(ref _particles[i], StepTicks);
            }
        }

        cutOff = false;
        Drawn.Clear();
        for (var i = 0; i < _count; i++)
            AddDrawn(in _particles[i], ref cutOff);

        return Drawn.Count > 0;
    }

    /// <param name="handle">Draws onto the current render target, with the shader that's in use</param>
    /// <param name="transform">Places the particles' image, with its bottom left at Vector2.Zero, on the render target</param>
    /// <param name="color">Multiplies the particles' colors</param>
    public void Draw(DrawingHandleWorld handle, Matrix3x2 transform, Color color) {
        foreach (var particle in Drawn) {
            handle.SetTransform(particle.Transform * transform);
            handle.DrawTextureRect(particle.Texture, particle.Box, particle.Color * color);
        }
    }

    private void Advance(float ticks) {
        var before = _count;

        // Before the old ones go, so one that's due while there are as many as there can be is left out
        _toSpawn = Math.Max(Math.Min(_toSpawn + _data.Spawning * ticks, _data.Count + 1f), 0);
        while (_toSpawn > 1 - Tolerance) { // So those due at a step's end don't have to wait for the next
            _toSpawn = Math.Max(_toSpawn - 1, 0);
            if (_count < _data.Count)
                Spawn(_toSpawn / _data.Spawning);
        }

        for (var i = 0; i < before; i++)
            Move(ref _particles[i], ticks);

        var kept = 0;
        for (var i = 0; i < _count; i++) {
            ref var particle = ref _particles[i];
            var position = particle.Position;
            if (particle.Age >= particle.Lifespan ||
                position.X < _data.Bound1.X || position.Y < _data.Bound1.Y || position.Z < _data.Bound1.Z ||
                position.X > _data.Bound2.X || position.Y > _data.Bound2.Y || position.Z > _data.Bound2.Z)
                continue;

            // The lower its z the later it's drawn, and otherwise the newer it is
            var index = kept++;
            var current = particle;
            for (; index > 0 && _particles[index - 1].Position.Z < position.Z; index--)
                _particles[index] = _particles[index - 1];
            _particles[index] = current;
        }

        _count = kept;
    }

    private void Move(ref Particle particle, float ticks) {
        var acceleration = particle.Acceleration + _data.Gravity;

        particle.Age += ticks;
        particle.Position += (particle.Velocity + acceleration * (ticks / 2)) * ticks;
        particle.Velocity += acceleration * ticks;
    }

    /// <summary>
    /// Applies the friction and drift of a step, or of what's left of one for a new particle
    /// </summary>
    private void StartStep(ref Particle particle, float ticks) {
        // Drift adds up. Friction slows that down along with the particle.
        var slowdown = MathF.Pow(1 - particle.Friction, ticks);
        particle.Velocity *= slowdown;
        particle.Acceleration *= slowdown;
        if (_data.Drift != null)
            particle.Acceleration += _data.Drift.GenerateVector3(random) * ticks;
    }

    /// <param name="ticksAgo">How long ago it was due</param>
    private void Spawn(float ticksAgo) {
        if (_count == _particles.Length)
            Array.Resize(ref _particles, Math.Max(4, _count * 2));

        // It's the same in every direction, also if it's a vector
        var friction = _data.Friction switch {
            IGeneratorNum number => number.Generate(random),
            { } vector => vector.GenerateVector3(random).Length(),
            null => 0f
        };

        ref var particle = ref _particles[_count++];
        particle = new Particle {
            Icon = PickIcon(),
            Position = _data.SpawnPosition?.GenerateVector3(random) ?? Vector3.Zero,
            Velocity = _data.SpawnVelocity?.GenerateVector3(random) ?? Vector3.Zero,
            Friction = Math.Clamp(friction, 0f, 1f),
            Scale = _data.Scale?.GenerateVector2(random) ?? Vector2.One,
            Growth = _data.Growth?.GenerateVector2(random) ?? Vector2.Zero,
            Rotation = _data.Rotation?.Generate(random) ?? 0f,
            Spin = _data.Spin?.Generate(random) ?? 0f,
            Lifespan = _data.Lifespan?.Generate(random) ?? float.PositiveInfinity,
            FadeIn = _data.FadeIn?.Generate(random) ?? 0f,
            FadeOut = _data.FadeOut?.Generate(random) ?? 0f,
            Color = _data.Color?.Generate(random) ?? Color.White,
            Gradient = _data.Gradient,
            GradientLoops = _data.GradientLoops
        };

        if (_data.ColorNumber != null || _data.Gradient.Length > 0) {
            // A color that isn't a number gives them a random place in the gradient in BYOND
            particle.ColorNumber = _data.ColorNumber?.Generate(random) ?? (_data.Color == null ? 0f : random.NextFloat());
            particle.ColorChange = _data.ColorChange?.Generate(random) ?? 0f;
        }

        StartStep(ref particle, StepTicks - _stepProgress + ticksAgo);
        Move(ref particle, ticksAgo);
    }

    private LoadedIcon? PickIcon() {
        var total = 0f;
        foreach (var icon in _data.Icons)
            total += icon.Weight;

        var left = random.NextFloat() * total;
        for (var i = 0; i < _data.Icons.Length; i++) {
            left -= _data.Icons[i].Weight;
            if (left < 0)
                return _icons[i];
        }

        return _icons.Length > 0 ? _icons[0] : null;
    }

    private void AddDrawn(in Particle particle, ref bool cutOff) {
        if (particle.Position.Z is < -1 or > 250) // Too close or too far away, as if there's a camera. BYOND's limit is 201 to 300.
            return;

        var color = particle.ColorNumber is { } number
            ? GetGradientColor(particle.Gradient, particle.GradientLoops, number + particle.ColorChange * particle.Age)
            : particle.Color;
        var ageLeft = particle.Lifespan - particle.Age;
        if (particle.Age < particle.FadeIn)
            color.A *= particle.Age / particle.FadeIn;
        if (ageLeft < particle.FadeOut)
            color.A *= ageLeft / particle.FadeOut;

        // The image's transform moves the particles too, but its own offset does nothing
        var imageTransform = _data.Transform with { Translation = Vector2.Zero };
        var imageSize = (Vector2)RenderSize;
        var position = Vector2.Transform(new(particle.Position.X, particle.Position.Y), imageTransform) + imageSize / 2;

        Texture texture;
        Matrix3x2 transform;
        Box2 box;
        if (particle.Icon == null) { // A dot is always a pixel, just right of and below its position
            texture = Texture.White;
            transform = Matrix3x2.Identity;
            box = new Box2(0, -1, 1, 0);
        } else {
            var scale = particle.Scale + particle.Growth * particle.Age;
            if (scale.X <= 0 || scale.Y <= 0)
                return;
            if (particle.Icon.DMI?.GetState(particle.Icon.State)?.GetFrames(AtomDirection.South) is not { Length: > 0 } frames)
                return;

            texture = frames[0];
            transform = Matrix3x2.CreateRotation(-MathHelper.DegreesToRadians(particle.Rotation + particle.Spin * particle.Age)) *
                        Matrix3x2.CreateScale(scale) *
                        imageTransform;
            box = Box2.CenteredAround(Vector2.Zero, texture.Size);
        }

        transform.Translation = position;
        var area = transform.TransformBox(box);
        if (area.Left >= imageSize.X || area.Bottom >= imageSize.Y || area.Right <= 0 || area.Top <= 0)
            return;

        cutOff |= area.Left < 0 || area.Bottom < 0 || area.Right > imageSize.X || area.Top > imageSize.Y;
        Drawn.Add(new(texture, transform, box, color));
    }

    private static Color GetGradientColor(DreamParticlesComponent.ParticleGradientColor[] gradient, bool loops, float number) {
        if (gradient.Length == 0)
            return Color.InterpolateBetween(Color.Black, Color.White, Math.Clamp(number, 0f, 1f));

        var last = gradient[^1];
        if (loops && last.Position > 0) {
            number %= last.Position;
            if (number < 0)
                number += last.Position;
        }

        if (number <= gradient[0].Position)
            return gradient[0].Color;

        for (var i = 1; i < gradient.Length; i++) {
            var (from, to) = (gradient[i - 1], gradient[i]);
            if (number < to.Position)
                return Color.InterpolateBetween(from.Color, to.Color, (number - from.Position) / (to.Position - from.Position));
        }

        return last.Color;
    }

    private sealed class LoadedIcon {
        public required string State;
        public DMIResource? DMI;
    }

    private struct Particle {
        public LoadedIcon? Icon; // A dot without one. It stays the same if the object gets other ones.
        public Vector3 Position;
        public Vector3 Velocity;
        public Vector3 Acceleration;
        public float Friction;
        public Vector2 Scale;
        public Vector2 Growth;
        public float Rotation;
        public float Spin;
        public Color Color;
        public float? ColorNumber;
        public float ColorChange;
        public DreamParticlesComponent.ParticleGradientColor[] Gradient;
        public bool GradientLoops;
        public float Age;
        public float Lifespan;
        public float FadeIn;
        public float FadeOut;
    }

    internal readonly record struct DrawnParticle(Texture Texture, Matrix3x2 Transform, Box2 Box, Color Color);
}
