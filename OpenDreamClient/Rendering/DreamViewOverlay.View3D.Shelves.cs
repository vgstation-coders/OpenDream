using OpenDreamClient.Resources.ResourceTypes;
using Robust.Client.Graphics;

namespace OpenDreamClient.Rendering;

// The models of the 3D view that hold others: what's in their vis_contents and has 3D textures of its own stands in or on
// them, such as the crates on a crate shelf
internal sealed partial class DreamViewOverlay {
    /// <summary>
    /// A box of a model that holds others, or of what it holds, to be drawn in order with the rest of them
    /// </summary>
    /// <param name="Sprite">The sprite it's a part of</param>
    /// <param name="Box">The box</param>
    /// <param name="Faces">What to put on it, or null for the sprite's 2D drawing on its front</param>
    /// <param name="Source">The texture the 2D drawing is in</param>
    /// <param name="UV">Where it is in there</param>
    /// <param name="Size">Its size, in icon pixels</param>
    /// <param name="Corner0">Where its corners are on the map</param>
    /// <param name="Corner1"><inheritdoc cref="Corner0"/></param>
    /// <param name="Corner2"><inheritdoc cref="Corner0"/></param>
    /// <param name="Corner3"><inheritdoc cref="Corner0"/></param>
    /// <param name="Color">Multiplies the textures' colors</param>
    /// <param name="Shader">Draws the faces, or null for the default</param>
    private readonly record struct HeldDraw(RendererMetaData Sprite, Icon3DResource.Part Box, Icon3DResource.Part? Faces,
        Texture Source, Box2 UV, Vector2 Size, Vector2 Corner0, Vector2 Corner1, Vector2 Corner2, Vector2 Corner3, Color Color,
        ShaderInstance? Shader);

    private List<HeldDraw> _heldQueue = new(), _heldDrawing = new();
    private Vector2i _heldTargetSize;

    /// <summary>
    /// The atom the queued boxes belong to
    /// </summary>
    private RendererMetaData? _holder;

    /// <summary>
    /// Gives what a model holds its own boxes, and stands it where it's drawn in 2D: as far up as its pixel offset moves it,
    /// or on the shelf at that height
    /// </summary>
    /// <param name="firstSprite">The index of the model's first sprite. The rest of them come after it.</param>
    /// <param name="atom">The model's own sprite</param>
    private void SetupHeld3D(int firstSprite, RendererMetaData atom) {
        for (var i = firstSprite; i < _spriteContainer.Count; i++) {
            var held = _spriteContainer[i];

            // Its overlays have the same entity, and some come before it
            if (!held.IsVisContent || !_spriteQuery.TryGetComponent(held.Uid, out var component) ||
                component.Icon != held.MainIcon || FindIcon3D(held) is not { } boxes)
                continue;

            if (held.Flick is { } flick && FindIcon3D(flick.Icon, flick.IconState) is { } flicked)
                boxes = flicked;
            else
                held.Flick = null;

            atom.ModelHolds = true;
            held.ModelBase = true;
            held.SpriteParts3D = boxes;
            var rise = held.Position.Y - atom.Position.Y;
            var lift = rise;
            var ceiling = float.MaxValue;
            if (atom.ModelRest is { } rest) {
                var level = Math.Clamp((int)(rise * rest.Levels.Length), 0, rest.Levels.Length - 1);

                lift = rest.Levels[level] / IconSize;
                if (level + 1 < rest.Levels.Length)
                    ceiling = rest.Levels[level + 1] - 1;
            }

            for (var j = firstSprite; j < _spriteContainer.Count; j++) {
                var sprite = _spriteContainer[j];
                if (sprite.Uid != held.Uid)
                    continue;

                sprite.ModelParts = boxes;
                sprite.ModelRise = rise;
                sprite.ModelCeiling = ceiling;
                sprite.Lift3D = lift;
            }
        }
    }

    /// <summary>
    /// Queues a sprite of a model that holds others, or of what it holds, until the rest of them have come
    /// </summary>
    private void QueueHeld3D(Texture source, Box2 uv, Vector2 size, Color color, RendererMetaData sprite,
        Vector2i renderTargetSize, ShaderInstance? shader) {
        var camera = CameraInModel(sprite);

        _holder = sprite.Atom3D;
        _heldTargetSize = renderTargetSize;
        if (sprite.SpriteParts3D is { } parts) {
            foreach (var faces in parts)
                Add(sprite.ModelBase ? faces : FindPart(sprite.ModelParts!, faces.Number) ?? faces, faces);
        } else {
            foreach (var box in sprite.ModelParts!) {
                if (camera.Y < box.Footprint.Bottom)
                    Add(box, null);
            }
        }

        return;

        void Add(Icon3DResource.Part box, Icon3DResource.Part? faces) {
            _heldQueue.Add(new HeldDraw(sprite, box, faces, source, uv, size, _quadMap[0], _quadMap[1], _quadMap[2], _quadMap[3],
                color, shader));
        }
    }

    /// <summary>
    /// Draws the queued boxes of a model and what it holds, unless the next sprite to be drawn is another of them
    /// </summary>
    private void FlushHeld3D(DrawingHandleWorld handle, RendererMetaData? next = null) {
        if (_heldQueue.Count == 0 || (next is { Kind3D: View3DKind.Model } && next.Atom3D == _holder))
            return;

        // QueueQuad3D() comes back here if it has to draw what's queued
        (_heldQueue, _heldDrawing) = (_heldDrawing, _heldQueue);
        _holder = null;

        // Each once it can't cover any that's left
        while (_heldDrawing.Count > 0) {
            var first = 0;
            for (var i = 0; i < _heldDrawing.Count; i++) {
                if (HeldCoversOthers(i))
                    continue;

                first = i;
                break;
            }

            var draw = _heldDrawing[first];

            _heldDrawing.RemoveAt(first);
            _quadMap[0] = draw.Corner0;
            _quadMap[1] = draw.Corner1;
            _quadMap[2] = draw.Corner2;
            _quadMap[3] = draw.Corner3;
            _quadUV[0] = draw.UV.BottomLeft;
            _quadUV[1] = draw.UV.BottomRight;
            _quadUV[2] = draw.UV.TopRight;
            _quadUV[3] = draw.UV.TopLeft;
            if (draw.Faces != null) {
                QueueModelPart(handle, draw.Source, draw.UV, draw.Size, draw.Color, draw.Sprite, draw.Box, draw.Faces,
                    CameraInModel(draw.Sprite), _heldTargetSize, draw.Shader);
            } else {
                QueueOnModelFront(handle, draw.Source, draw.Color, draw.Sprite, draw.Box, draw.Sprite.ModelParts!.Count == 1,
                    _heldTargetSize, draw.Shader);
            }
        }
    }

    /// <summary>
    /// Whether a box in <see cref="_heldDrawing"/> could cover some of another one there. Of two that overlap, such as a mech
    /// and the seat in it, the later one does.
    /// </summary>
    private bool HeldCoversOthers(int index) {
        var draw = _heldDrawing[index];
        var (bottom, top) = HeightOf(draw);
        var camera = CameraInModel(draw.Sprite);
        camera.Z += draw.Sprite.Lift3D * IconSize;

        for (var i = 0; i < _heldDrawing.Count; i++) {
            var other = _heldDrawing[i];
            if (other.Box == draw.Box && other.Sprite.Lift3D.Equals(draw.Sprite.Lift3D))
                continue;

            var (otherBottom, otherTop) = HeightOf(other);
            if (!Icon3DResource.Part.CanCover(draw.Box.Footprint, bottom, top, other.Box.Footprint, otherBottom, otherTop, camera))
                continue;
            if (index > i || !Icon3DResource.Part.CanCover(other.Box.Footprint, otherBottom, otherTop, draw.Box.Footprint, bottom, top, camera))
                return true;
        }

        return false;

        // From the ground. What's too high for its shelf still goes under the next one.
        (float Bottom, float Top) HeightOf(HeldDraw held) {
            var lift = held.Sprite.Lift3D * IconSize;

            return (Math.Min(held.Box.Bottom + lift, held.Sprite.ModelCeiling), Math.Min(held.Box.Top + lift, held.Sprite.ModelCeiling));
        }
    }
}
