using Robust.Client.Graphics;
using Robust.Shared.Utility;

namespace OpenDreamClient.Rendering;

public sealed class RenderTargetPool(IClyde clyde) {
    /// <summary>
    /// The format of every render target that sprites are drawn onto. They hold sRGB colors times their alpha, but the engine
    /// isn't told that they're sRGB: it'd blend in linear color, and BYOND doesn't. See rendered_colors.swsl.
    /// </summary>
    public const RenderTargetColorFormat ColorFormat = RenderTargetColorFormat.Rgba8;

    private readonly Dictionary<Vector2i, List<IRenderTexture>> _renderTargets = new();
    private readonly Stack<IRenderTexture> _renderTargetsToReturn = new();

    public IRenderTexture Rent(Vector2i size) {
        IRenderTexture result;

        if (!_renderTargets.TryGetValue(size, out var listResult)) {
            result = clyde.CreateRenderTarget(size, new(ColorFormat));
        } else {
            result = listResult.Count > 0
                ? listResult.Pop()
                : clyde.CreateRenderTarget(size, new(ColorFormat));
        }

        return result;
    }

    public void ReturnAtEndOfFrame(IRenderTexture rental) {
        _renderTargetsToReturn.Push(rental);
    }

    public void Return(IRenderTexture rental) {
        if (!_renderTargets.TryGetValue(rental.Size, out var storeList)) {
            storeList = new List<IRenderTexture>(4);
            _renderTargets.Add(rental.Size, storeList);
        }

        storeList.Add(rental);
    }

    [Access(typeof(DreamViewOverlay))]
    public void HandleEndOfFrame() {
        //some render targets need to be kept until the end of the render cycle, so return them here.
        while (_renderTargetsToReturn.TryPop(out var toReturn))
            Return(toReturn);
    }
}
