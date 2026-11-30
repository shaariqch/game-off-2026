#if UNITY_WEBGL && !UNITY_EDITOR
using System.Runtime.InteropServices;
#endif

/// <summary>
/// How many pixels the browser build renders. The page template starts at about 1080p, stretched to fill the window
/// (a large window's full size made battles too slow); this changes that budget while the game runs, so the map can
/// render at the screen's own resolution and battles can keep the cheaper one. The page's <c>?scale=</c> override
/// wins over both. Does nothing outside WebGL.
/// </summary>
public static class WebResolution
{
#if UNITY_WEBGL && !UNITY_EDITOR
    [DllImport("__Internal")] static extern void WebPage_SetPixelBudget(int pixels);
#endif

    /// <summary>Renders at most this many pixels, and never more than the screen's own (the window at its device
    /// pixel ratio).</summary>
    public static void SetBudget(int pixels)
    {
#if UNITY_WEBGL && !UNITY_EDITOR
        WebPage_SetPixelBudget(pixels);
#endif
    }
}
