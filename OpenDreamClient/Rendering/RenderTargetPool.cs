using Robust.Client.Graphics;
using Robust.Shared.Utility;

namespace OpenDreamClient.Rendering;

public sealed class RenderTargetPool(IClyde clyde) {
    /// <summary>
    /// The format of every render target that sprites are drawn onto. They hold sRGB colors times their alpha, but the engine
    /// isn't told that they're sRGB: it'd blend in linear color, and BYOND doesn't. See rendered_colors.swsl.
    /// </summary>
    public const RenderTargetColorFormat ColorFormat = RenderTargetColorFormat.Rgba8;

    /// <summary>
    /// How many frames one can go unused before it's freed. Without that, something that changes size all the time would leave
    /// one behind for every size it had.
    /// </summary>
    public const int MaxUnusedFrames = 1000;

    // The ones that were returned last are at the end, and are also the first to be used again
    private readonly Dictionary<Vector2i, List<(IRenderTexture Target, long Returned)>> _renderTargets = new();
    private readonly Stack<IRenderTexture> _renderTargetsToReturn = new();
    private long _frame;

    public IRenderTexture Rent(Vector2i size) {
        IRenderTexture result;

        if (!_renderTargets.TryGetValue(size, out var listResult)) {
            result = clyde.CreateRenderTarget(size, new(ColorFormat));
        } else {
            result = listResult.Count > 0
                ? listResult.Pop().Target
                : clyde.CreateRenderTarget(size, new(ColorFormat));
        }

        return result;
    }

    public void ReturnAtEndOfFrame(IRenderTexture rental) {
        _renderTargetsToReturn.Push(rental);
    }

    public void Return(IRenderTexture rental) {
        if (!_renderTargets.TryGetValue(rental.Size, out var storeList)) {
            storeList = new List<(IRenderTexture, long)>(4);
            _renderTargets.Add(rental.Size, storeList);
        }

        storeList.Add((rental, _frame));
    }

    [Access(typeof(DreamViewOverlay))]
    public void HandleEndOfFrame() {
        //some render targets need to be kept until the end of the render cycle, so return them here.
        while (_renderTargetsToReturn.TryPop(out var toReturn))
            Return(toReturn);

        if (++_frame % MaxUnusedFrames == 0)
            FreeUnused();
    }

    private void FreeUnused() {
        foreach (var (size, targets) in _renderTargets) {
            var unused = 0;
            while (unused < targets.Count && targets[unused].Returned <= _frame - MaxUnusedFrames)
                targets[unused++].Target.Dispose();

            targets.RemoveRange(0, unused);
            if (targets.Count == 0)
                _renderTargets.Remove(size);
        }
    }
}
