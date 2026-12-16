using AutoClicker.Core.Configuration;
using AutoClicker.Core.Diagnostics;
using AutoClicker.Infrastructure;

namespace AutoClicker.Core.Tests;

public sealed class InfrastructureTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ac-tests-" + Guid.NewGuid().ToString("N"));
    private readonly AppPaths _paths;

    public InfrastructureTests()
    {
        _paths = new AppPaths(_root, isPortable: false);
        _paths.EnsureCreated();
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    [Fact]
    public void Settings_round_trip()
    {
        var manager = new SettingsManager(_paths, NullLogger.Instance);
        var settings = SettingsManager.Defaults();
        settings.Click.Tier = SpeedTier.Insane;
        settings.Click.TierCps = 222;
        settings.Hotkeys.StartStop = new Hotkey(0x41, HotkeyModifiers.Control | HotkeyModifiers.Shift);
        settings.Target.Window = new TargetWindowDescriptor { ProcessName = "notepad", ClassName = "Notepad", Title = "x" };
        settings.Interface.Language = "en";
        settings.Target.Delivery = AutoClicker.Core.Abstractions.WindowDeliveryMethod.RealCursor;
        settings.Target.ColorCheckEnabled = true;
        settings.Target.ColorCheckRgb = 0x2E7D32;
        settings.Target.ColorTolerance = 40;
        settings.Target.SequenceEnabled = true;
        settings.Target.Sequence =
        [
            new() { Name = "Weiter", ClientX = 10, ClientY = 20, DelayAfterMs = 1500, ColorRgb = 0x00FF00 },
            new() { ClientX = 30, ClientY = 40 },
        ];
        Assert.True(manager.Save(settings));

        var loaded = manager.Load();
        Assert.Equal(SpeedTier.Insane, loaded.Click.Tier);
        Assert.Equal(222, loaded.Click.TierCps);
        Assert.Equal(settings.Hotkeys.StartStop, loaded.Hotkeys.StartStop);
        Assert.Equal("notepad", loaded.Target.Window!.ProcessName);
        Assert.Equal("en", loaded.Interface.Language);
        Assert.Equal(AutoClicker.Core.Abstractions.WindowDeliveryMethod.RealCursor, loaded.Target.Delivery);
        Assert.True(loaded.Target.ColorCheckEnabled);
        Assert.Equal(0x2E7D32, loaded.Target.ColorCheckRgb);
        Assert.Equal(40, loaded.Target.ColorTolerance);
        Assert.True(loaded.Target.UsesSequence);
        Assert.Equal(2, loaded.Target.Sequence.Count);
        Assert.Equal(("Weiter", 10, 20, 1500, (int?)0x00FF00),
            (loaded.Target.Sequence[0].Name, loaded.Target.Sequence[0].ClientX, loaded.Target.Sequence[0].ClientY,
             loaded.Target.Sequence[0].DelayAfterMs, loaded.Target.Sequence[0].ColorRgb));
        Assert.Null(loaded.Target.Sequence[1].ColorRgb);
        Assert.DoesNotContain("UsesSequence", File.ReadAllText(_paths.SettingsFile));
        Assert.Contains("\"Insane\"", File.ReadAllText(_paths.SettingsFile)); // enums stored readable
    }

    [Fact]
    public void Corrupt_settings_fall_back_to_defaults_and_are_backed_up()
    {
        File.WriteAllText(_paths.SettingsFile, "{ this is not json");
        var loaded = new SettingsManager(_paths, NullLogger.Instance).Load();
        Assert.Equal(SpeedTier.Normal, loaded.Click.Tier);
        Assert.True(File.Exists(_paths.SettingsFile + ".corrupt"));
    }

    [Fact]
    public void Out_of_range_values_in_file_are_normalized()
    {
        File.WriteAllText(_paths.SettingsFile, """{ "click": { "maxCps": 99999, "jitterPercent": -4 }, "interface": { "language": "xx" } }""");
        var loaded = new SettingsManager(_paths, NullLogger.Instance).Load();
        Assert.Equal(SpeedTiers.HardMaxCps, loaded.Click.MaxCps);
        Assert.Equal(0, loaded.Click.JitterPercent);
        Assert.Equal("de", loaded.Interface.Language);
        Assert.NotNull(loaded.Hotkeys);
    }

    [Fact]
    public void Profiles_save_list_load_delete()
    {
        var profiles = new ProfileManager(_paths, NullLogger.Instance);
        profiles.Save(new Profile { Name = "Farm: fast/slow?", Click = new ClickSettings { Tier = SpeedTier.Fast, TierCps = 25 } });
        profiles.Save(new Profile { Name = "alpha" });

        var list = profiles.List();
        Assert.Equal(["alpha", "Farm: fast/slow?"], list.Select(p => p.Name));

        var loaded = profiles.Load("Farm: fast/slow?");
        Assert.NotNull(loaded);
        Assert.Equal(25, loaded!.Click.TierCps);

        Assert.True(profiles.Delete("alpha"));
        Assert.Single(profiles.List());
        Assert.False(profiles.Delete("alpha"));
    }

    [Fact]
    public void Profile_import_resolves_name_collisions()
    {
        var profiles = new ProfileManager(_paths, NullLogger.Instance);
        profiles.Save(new Profile { Name = "Game" });
        var export = Path.Combine(_root, "export.json");
        profiles.Export("Game", export);

        Assert.Equal("Game (2)", profiles.Import(export));
        Assert.Equal("Game (3)", profiles.Import(export));
        Assert.Equal(3, profiles.List().Count);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Empty_profile_names_are_rejected(string name)
        => Assert.Throws<ArgumentException>(() => new ProfileManager(_paths, NullLogger.Instance).Save(new Profile { Name = name }));

    [Fact]
    public void File_names_are_safe_and_distinct()
    {
        var a = ProfileManager.ToFileName("a/b");
        var b = ProfileManager.ToFileName("a:b");
        Assert.NotEqual(a, b);
        Assert.DoesNotContain('/', a);
        Assert.DoesNotContain(':', b);
    }

    [Fact]
    public async Task File_logger_writes_json_lines()
    {
        var logs = Path.Combine(_root, "logs");
        string file;
        using (var logger = new FileLogger(logs, LogLevel.Debug))
        {
            logger.Info("Test", "hello", new Dictionary<string, object?> { ["cps"] = 42 });
            logger.Error("Test", "failure", new InvalidOperationException("x"));
            file = logger.CurrentFile;
        }

        await Task.Yield();
        var lines = File.ReadAllLines(file);
        Assert.Equal(2, lines.Length);
        Assert.Contains("\"msg\":\"hello\"", lines[0]);
        Assert.Contains("\"cps\":42", lines[0]);
        Assert.Contains("InvalidOperationException", lines[1]);
    }
}
