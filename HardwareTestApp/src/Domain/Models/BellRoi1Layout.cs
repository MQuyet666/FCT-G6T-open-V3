using System.Drawing;

namespace FCT.G6T.Domain.Models;

internal static class BellRoi1Layout
{
    public const int LED_COUNT = 6;

    public static string GetName(int index) => $"ROI1.{index + 1}";

    public static Rectangle[] GetWindows(Rectangle parent, IReadOnlyDictionary<string, Region>? configured = null)
    {
        var windows = new Rectangle[LED_COUNT];
        for (var i = 0; i < windows.Length; i++)
        {
            var region = configured is not null && configured.TryGetValue(GetName(i), out var value)
                ? value
                : new Region((i + 0.5) / LED_COUNT - 0.06, 0.22, 0.12, 0.56);
            windows[i] = Rectangle.FromLTRB(
                parent.Left + (int)Math.Round(region.X * parent.Width),
                parent.Top + (int)Math.Round(region.Y * parent.Height),
                parent.Left + (int)Math.Round((region.X + region.Width) * parent.Width),
                parent.Top + (int)Math.Round((region.Y + region.Height) * parent.Height));
        }

        return windows;
    }

    public readonly record struct Region(double X, double Y, double Width, double Height)
    {
        public bool IsValid => X >= 0 && Y >= 0 && Width > 0 && Height > 0 &&
            X + Width <= 1 && Y + Height <= 1;
    }
}
