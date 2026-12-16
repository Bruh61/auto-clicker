namespace AutoClicker.Core.Configuration;

/// <summary>One position of a click sequence (Window Mode, client pixels of the target window). Part of profiles.</summary>
public sealed class ClickSequenceStep
{
    public const int MaxNameLength = 40;
    public const int MaxDelayMs = 3_600_000;

    public string Name { get; set; } = "";

    public int ClientX { get; set; }
    public int ClientY { get; set; }

    /// <summary>Pause after this step's click before the next step; 0 = the normal click interval.</summary>
    public int DelayAfterMs { get; set; }

    /// <summary>Real-cursor method: click this step only while this color (0xRRGGBB) is visible at its point; null = no check.</summary>
    public int? ColorRgb { get; set; }

    public ClickSequenceStep Clone() => (ClickSequenceStep)MemberwiseClone();

    public void Normalize()
    {
        Name = (Name ?? "").Trim();
        if (Name.Length > MaxNameLength) Name = Name[..MaxNameLength];
        ClientX = Math.Clamp(ClientX, -32768, 32767);
        ClientY = Math.Clamp(ClientY, -32768, 32767);
        DelayAfterMs = Math.Clamp(DelayAfterMs, 0, MaxDelayMs);
        if (ColorRgb is < 0 or > 0xFFFFFF) ColorRgb = null;
    }
}
