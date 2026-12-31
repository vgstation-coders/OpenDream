using OpenDreamShared.Dream;
using Robust.Client.Graphics;
using Robust.Shared.Utility;

namespace OpenDreamClient.Rendering;

internal sealed class DreamPlane(IRenderTexture mainRenderTarget) : IDisposable {
    public IRenderTexture RenderTarget => _temporaryRenderTarget ?? mainRenderTarget;

    /// <summary>
    /// The plane's sprites, without what the plane master does to them
    /// </summary>
    public Texture SpritesTexture => mainRenderTarget.Texture;

    public RendererMetaData? Master;
    public bool Enabled = true;

    public readonly List<RendererMetaData> Sprites = new();

    /// <summary>
    /// Whether some of this plane's sprites change the colors of the planes below. They only do without a plane master: what
    /// has one is drawn together first, as in BYOND.
    /// </summary>
    public bool BlendsWithScene => Master == null && Enabled && Sprites.Exists(IsBlendedWithScene);

    private IRenderTexture? _temporaryRenderTarget;

    public void Clear() {
        Master = null;
        Sprites.Clear();
        _temporaryRenderTarget = null;
    }

    public void Dispose() {
        mainRenderTarget.Dispose();
        Clear();
    }

    /// <summary>
    /// Sets this plane's main render target<br/>
    /// Persists through calls to <see cref="Clear()"/>
    /// </summary>
    public void SetMainRenderTarget(IRenderTexture renderTarget) {
        mainRenderTarget.Dispose();
        mainRenderTarget = renderTarget;
    }

    /// <summary>
    /// Sets this plane's render target until the next <see cref="Clear()"/>
    /// </summary>
    public void SetTemporaryRenderTarget(IRenderTexture renderTarget) {
        DebugTools.Assert(_temporaryRenderTarget == null, "Temporary render target has already been set");
        _temporaryRenderTarget = renderTarget;
    }

    /// <summary>
    /// Colors and fades one of this plane's sprites that's drawn somewhere else as the plane master does the plane, and lets
    /// the mouse through it if the plane master does
    /// </summary>
    /// <param name="sprite">The sprite</param>
    /// <param name="masterColor">The colors of <see cref="Master"/>, or null if there's none</param>
    public void ApplyMasterTo(RendererMetaData sprite, PlaneColor? masterColor) {
        masterColor?.ApplyTo(sprite);
        if (Master?.MouseOpacity == MouseOpacity.Transparent)
            sprite.MouseOpacity = MouseOpacity.Transparent;
    }

    /// <summary>
    /// Clears this plane's render target, then draws all the plane's icons onto it
    /// </summary>
    /// <param name="skipShadowMasked">
    /// Draw what shows in line-of-sight shadows (opendream.pixel_shadows): leave out the map sprites they hide
    /// </param>
    public void Draw(DreamViewOverlay overlay, DrawingHandleWorld handle, Box2 worldAABB, bool skipShadowMasked = false) {
        var hasColorMatrix = Master != null && Enabled && !Master.ColorMatrixToApply.Equals(ColorMatrix.Identity);

        // BLEND_ADD multiplies the colors below it by their alpha. With a color matrix, only the colors matter here: how
        // much is covered comes from the second drawing. So they start on black, to stay as they are.
        DrawSprites(overlay, handle, worldAABB, mainRenderTarget, skipShadowMasked, hasColorMatrix ? Color.Black : new Color());

        if (hasColorMatrix) {
            var coverage = overlay.BeginPlaneCoverage(mainRenderTarget.Size);

            DrawSprites(overlay, handle, worldAABB, coverage, skipShadowMasked, new Color());
            overlay.EndPlaneCoverage();
            Master!.PlaneCoverage = coverage.Texture;
        }

        if (_temporaryRenderTarget != null) {
            // Draw again, but with the color applied
            handle.RenderInRenderTarget(_temporaryRenderTarget, () => {
                if (Master == null || !Enabled)
                    return;

                Master.SetRenderedTexture(mainRenderTarget.Texture);
                var texture = Master.GetTexture(overlay, handle);
                Master.TextureOverride = null;
                if (texture == null)
                    return;

                handle.UseShader(overlay.GetBlendAndColorShader(Master, Master.DrawnIsRendered, ignoreColor: true, useOverlayMode: true));
                handle.SetTransform(DreamViewOverlay.CreateRenderTargetFlipMatrix(_temporaryRenderTarget.Size, Master.MainIcon?.TextureRenderOffset ?? Vector2.Zero));
                handle.DrawTextureRect(texture, new Box2(Vector2.Zero, texture.Size),
                    Master.ColorToApply with { A = Master.ColorToApply.A * Master.AlphaToApply });
            }, new Color());
        }
    }

    /// <summary>
    /// Draws a plane that <see cref="BlendsWithScene"/> onto the planes below it, in order. The sprites in between those that
    /// blend are drawn together first, like those of other planes.
    /// </summary>
    /// <param name="scene">The current render target, with the planes below</param>
    public void DrawOntoScene(DreamViewOverlay overlay, DrawingHandleWorld handle, Box2 worldAABB, IRenderTexture scene, bool skipShadowMasked) {
        foreach (var (sprites, blend) in SplitByBlending()) {
            if (blend) {
                DrawSprites(overlay, handle, worldAABB, scene.Size, skipShadowMasked, sprites);
            } else {
                handle.RenderInRenderTarget(mainRenderTarget, () =>
                    DrawSprites(overlay, handle, worldAABB, mainRenderTarget.Size, skipShadowMasked, sprites), new Color());
                overlay.DrawPlaneTexture(handle, mainRenderTarget.Texture, scene.Size);
            }
        }
    }

    /// <summary>
    /// The sprites in order, as runs of those that blend with the planes below and of those that don't
    /// </summary>
    public IEnumerable<(Range Sprites, bool Blend)> SplitByBlending() {
        for (var start = 0; start < Sprites.Count;) {
            var blend = IsBlendedWithScene(Sprites[start]);
            var end = start + 1;
            while (end < Sprites.Count && IsBlendedWithScene(Sprites[end]) == blend)
                end++;

            yield return (start..end, blend);
            start = end;
        }
    }

    private static bool IsBlendedWithScene(RendererMetaData sprite) {
        return sprite.BlendMode is BlendMode.Add or BlendMode.Subtract or BlendMode.Multiply;
    }

    /// <summary>
    /// Clears a render target, then draws all the plane's icons onto it
    /// </summary>
    private void DrawSprites(DreamViewOverlay overlay, DrawingHandleWorld handle, Box2 worldAABB, IRenderTexture target, bool skipShadowMasked, Color background) {
        handle.RenderInRenderTarget(target, () => {
            if (Enabled) // Inside the RenderInRenderTarget() to ensure it gets cleared
                DrawSprites(overlay, handle, worldAABB, target.Size, skipShadowMasked, Range.All);
        }, background);
    }

    /// <summary>
    /// Draws some of the plane's icons onto the current render target
    /// </summary>
    private void DrawSprites(DreamViewOverlay overlay, DrawingHandleWorld handle, Box2 worldAABB, Vector2i targetSize, bool skipShadowMasked, Range sprites) {
        // The render target may have more pixels than the view (see DreamViewOverlay.ViewScale)
        var size = overlay.BeginPlaneDraw(handle, targetSize, this);

        var (start, count) = sprites.GetOffsetAndLength(Sprites.Count);
        for (var i = start; i < start + count; i++) {
            var sprite = Sprites[i];
            if (skipShadowMasked ? sprite.ShadowMasked : sprite.OnlyInShadow)
                continue;

            if (overlay.View3D.IsActive)
                overlay.View3D.DrawBehind(handle, size, sprite);

            var positionOffset = -worldAABB.BottomLeft;

            if (sprite.HasRenderSource && overlay.RenderSourceLookup.TryGetValue(sprite.RenderSource!, out var renderSourceTexture)) {
                sprite.SetRenderedTexture(renderSourceTexture.Texture, overlay.RenderSourceLayers.GetValueOrDefault(sprite.RenderSource!));
            }

            overlay.DrawIcon(handle, size, sprite, positionOffset, project3D: true);
        }

        overlay.EndPlaneDraw(handle, size);
    }

    /// <summary>
    /// Draws what can be clicked on this plane onto the current render target, each sprite in its own color, or puts it on
    /// the click map (DreamViewOverlay.Clicks.cs)
    /// </summary>
    public void DrawClickable(DrawingHandleWorld handle, DreamViewOverlay overlay, Vector2i renderTargetSize, Box2 worldAABB) {
        if (Master?.MouseOpacity == MouseOpacity.Transparent || !Enabled)
            return;

        if (overlay.View3D.IsActive)
            overlay.View3D.BeginMouseMap(handle, renderTargetSize, this);

        foreach (var sprite in Sprites) {
            var letsMouseThrough = overlay.FindsHiddenFromMouse && sprite.IsHiddenFromMouse;
            if (!letsMouseThrough && (sprite.MouseOpacity == MouseOpacity.Transparent || sprite.ClickTarget is null or { MouseOpacity: MouseOpacity.Transparent }))
                continue;

            if ((letsMouseThrough ? sprite.OpaqueClickSize : sprite.ClickSize) is not { } textureSize)
                continue;

            // For mouse_opacity = 2, discard transparency but keep the size.
            var texture = letsMouseThrough || sprite.MouseOpacity == MouseOpacity.Opaque ? Texture.White : sprite.DrawnTexture!;

            var posOffset = -worldAABB.BottomLeft + sprite.RenderPosOffset;

            var pos = overlay.ToWholePixel((sprite.Position + posOffset) * overlay.IconSize + sprite.DrawnOffset, renderTargetSize);

            if (overlay.View3D.IsActive)
                overlay.View3D.DrawBehind(handle, renderTargetSize, sprite);
            overlay.DrawSpriteQuad(handle, texture, textureSize,
                DreamViewOverlay.CalculateDrawingMatrix(sprite.TransformToApply, pos, textureSize, renderTargetSize),
                overlay.GetClickColor(sprite, letsMouseThrough), sprite, renderTargetSize, overlay.GetMouseMapShader(sprite), project3D: true);
        }

        if (overlay.View3D.IsActive)
            overlay.View3D.EndPlane(handle, renderTargetSize);
    }
}
