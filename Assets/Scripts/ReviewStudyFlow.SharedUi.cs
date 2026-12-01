using System;
using UnityEngine;

// Thin wrappers that let the start menu and the v16 Cedar flow draw with exactly the same
// frost plates, fills and outlined labels as the standard review screens.
public sealed partial class ReviewStudyFlow
{
    internal static void FillRect(Rect rect, Color color) => FillLite(rect, color);

    internal static void DrawLabel(Rect rect, string text, GUIStyle style, Color? color = null, bool outline = true) =>
        LabelLite(rect, text, style, color, outline);

    internal static void DrawFrame(Rect box, Texture2D texture, float cornerSize, Color? tint = null) =>
        DrawFrostFrame(box, texture, cornerSize, tint);

    internal static void DrawTexture(Rect rect, Texture texture, Color color) => TintLiteTexture(rect, texture, color);

    /// <summary>The dispatch panel plate (stepped shoulder, enamel rails).</summary>
    internal static Texture2D CreateDispatchFrame() => CreateFrostFrame(dispatch: true);

    /// <summary>The tooltip glass plate (scalloped corners).</summary>
    internal static Texture2D CreateTooltipFrame() => CreateFrostFrame(dispatch: false);

    internal static Texture2D CreateMask(int width, int height, Func<int, int, byte> opacity) => LiteMask(width, height, opacity);
}
