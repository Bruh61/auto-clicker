namespace AutoClicker.Core.Configuration;

/// <summary>Color comparison for the "click only when the color matches" condition. Colors are 0xRRGGBB.</summary>
public static class ColorCheck
{
    public const int DefaultTolerance = 24;

    public static int Red(int rgb) => (rgb >> 16) & 0xFF;
    public static int Green(int rgb) => (rgb >> 8) & 0xFF;
    public static int Blue(int rgb) => rgb & 0xFF;

    /// <summary>Largest difference of the three channels (0–255).</summary>
    public static int MaxChannelDifference(int a, int b) => Math.Max(
        Math.Abs(Red(a) - Red(b)),
        Math.Max(Math.Abs(Green(a) - Green(b)), Math.Abs(Blue(a) - Blue(b))));

    /// <summary>True when every channel differs by at most <paramref name="tolerance"/>.</summary>
    public static bool Matches(int actual, int reference, int tolerance) =>
        MaxChannelDifference(actual, reference) <= Math.Clamp(tolerance, 0, 255);

    public static string ToHex(int rgb) => $"#{rgb & 0xFFFFFF:X6}";
}
