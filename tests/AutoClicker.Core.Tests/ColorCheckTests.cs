using AutoClicker.Core.Configuration;

namespace AutoClicker.Core.Tests;

public class ColorCheckTests
{
    [Fact]
    public void Channels_are_extracted_from_rrggbb()
    {
        const int color = 0x12AB7F;
        Assert.Equal(0x12, ColorCheck.Red(color));
        Assert.Equal(0xAB, ColorCheck.Green(color));
        Assert.Equal(0x7F, ColorCheck.Blue(color));
        Assert.Equal("#12AB7F", ColorCheck.ToHex(color));
    }

    [Theory]
    [InlineData(0x336699, 0x336699, 0)]
    [InlineData(0x336699, 0x3A6699, 7)]      // red differs most
    [InlineData(0x336699, 0x336680, 25)]     // blue differs most
    [InlineData(0x000000, 0xFFFFFF, 255)]
    public void Max_channel_difference_is_the_largest_single_channel(int a, int b, int expected)
    {
        Assert.Equal(expected, ColorCheck.MaxChannelDifference(a, b));
        Assert.Equal(expected, ColorCheck.MaxChannelDifference(b, a));
    }

    [Fact]
    public void Matches_respects_tolerance_per_channel()
    {
        Assert.True(ColorCheck.Matches(0x336699, 0x336699, 0));
        Assert.False(ColorCheck.Matches(0x336699, 0x34669A, 0));
        Assert.True(ColorCheck.Matches(0x336699, 0x4A66B0, 23));   // differences 23/0/23
        Assert.False(ColorCheck.Matches(0x336699, 0x4B66B0, 23));  // red differs by 24
        Assert.True(ColorCheck.Matches(0x000000, 0xFFFFFF, 999));  // tolerance clamps to 255
        Assert.False(ColorCheck.Matches(0x000000, 0x010000, -5));  // negative tolerance clamps to 0
    }

    [Fact]
    public void Normalize_repairs_color_settings()
    {
        var target = new TargetSettings { ColorCheckRgb = 0x1000000, ColorTolerance = 400 };
        target.Normalize();
        Assert.Null(target.ColorCheckRgb);
        Assert.Equal(255, target.ColorTolerance);

        target = new TargetSettings { ColorCheckRgb = -1, ColorTolerance = -3 };
        target.Normalize();
        Assert.Null(target.ColorCheckRgb);
        Assert.Equal(0, target.ColorTolerance);
    }

    [Fact]
    public void Defaults_and_clone()
    {
        var target = new TargetSettings();
        Assert.False(target.ColorCheckEnabled);
        Assert.Null(target.ColorCheckRgb);
        Assert.Equal(ColorCheck.DefaultTolerance, target.ColorTolerance);

        target.ColorCheckEnabled = true;
        target.ColorCheckRgb = 0x00FF00;
        var copy = target.Clone();
        Assert.True(copy.ColorCheckEnabled);
        Assert.Equal(0x00FF00, copy.ColorCheckRgb);
    }
}
