using OpenDreamShared.Dream;
using Robust.Client.Graphics;

namespace OpenDreamClient.Rendering;

/// <summary>
/// Finished KEEP_TOGETHER groups, so that one is only drawn again once something in it changes. Each takes several render
/// targets to draw, and the footprints of a few people with bloody shoes are hundreds of them.
/// </summary>
/// <remarks>
/// They're found by what's in them, so things that look the same share one.
/// </remarks>
internal sealed class KeepTogetherCache(RenderTargetPool renderTargetPool) {
    /// <summary>
    /// What a group looks like is made of, filled in again for each group that's looked for
    /// </summary>
    public Key Contents { get; private set; } = new();

    private readonly Dictionary<Key, Group> _groups = new();

    /// <returns>The group with <see cref="Contents"/>, if it was drawn in this frame or the last</returns>
    public Group? Find() {
        if (!_groups.TryGetValue(Contents, out var group))
            return null;

        group.Used = true;
        return group;
    }

    /// <summary>
    /// Keeps a group with <see cref="Contents"/>
    /// </summary>
    /// <param name="texture">The finished group, rented from the pool. It goes back once the group isn't drawn any more.</param>
    /// <param name="layers">What the texture is made of</param>
    public void Add(IRenderTexture texture, TextureLayers layers) {
        _groups.Add(Contents, new Group(texture, layers) { Used = true });
        Contents = new Key();
    }

    /// <summary>
    /// Forgets the groups this frame didn't draw
    /// </summary>
    public void EndFrame() {
        foreach (var (contents, group) in _groups) {
            if (!group.Used) {
                renderTargetPool.Return(group.Texture);
                _groups.Remove(contents);
            }

            group.Used = false;
        }
    }

    public sealed class Group(IRenderTexture texture, TextureLayers layers) {
        public readonly IRenderTexture Texture = texture;
        public readonly TextureLayers Layers = layers;
        public bool Used;
    }

    /// <param name="Frame">The frame of its icon. Never a render target, as those get drawn on again.</param>
    /// <param name="Position">On the group's texture, in fractions of a pixel</param>
    public readonly record struct Sprite(Texture Frame, Vector2i Position, Matrix3x2 Transform, Color Color, BlendMode BlendMode);

    public sealed class Key : IEquatable<Key> {
        private readonly List<Sprite> _sprites = new();
        private Vector2i _size;
        private int _hash;

        /// <param name="size">The size of the group's texture</param>
        public void Start(Vector2i size) {
            _sprites.Clear();
            _size = size;
            _hash = size.GetHashCode();
        }

        /// <summary>
        /// Adds the next sprite in the order they're drawn in
        /// </summary>
        public void Add(in Sprite sprite) {
            _sprites.Add(sprite);
            _hash = HashCode.Combine(_hash, sprite.Frame, sprite.Position, sprite.Color);
        }

        public bool Equals(Key? other) {
            if (other == null || _hash != other._hash || _size != other._size || _sprites.Count != other._sprites.Count)
                return false;

            for (var i = 0; i < _sprites.Count; i++) {
                if (!_sprites[i].Equals(other._sprites[i]))
                    return false;
            }

            return true;
        }

        public override bool Equals(object? obj) => Equals(obj as Key);
        public override int GetHashCode() => _hash;
    }
}
