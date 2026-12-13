using System.Text.Json;
using AutoClicker.Core.Configuration;
using AutoClicker.Core.Diagnostics;

namespace AutoClicker.Infrastructure;

/// <summary>Loads and saves the last application state. A corrupt file is kept as <c>.corrupt</c> and replaced by defaults.</summary>
public sealed class SettingsManager(AppPaths paths, IAppLogger logger)
{
    private const string Category = "Settings";
    private readonly object _gate = new();

    public AppSettings Load()
    {
        lock (_gate)
        {
            if (!File.Exists(paths.SettingsFile))
            {
                logger.Info(Category, "No settings file, using defaults");
                return Defaults();
            }

            try
            {
                var settings = JsonStore.Read<AppSettings>(paths.SettingsFile) ?? Defaults();
                settings.Normalize();
                return settings;
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
            {
                logger.Error(Category, "Settings file unreadable, falling back to defaults", ex);
                TryBackupCorrupt();
                return Defaults();
            }
        }
    }

    public bool Save(AppSettings settings)
    {
        lock (_gate)
        {
            try
            {
                JsonStore.Write(paths.SettingsFile, settings);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logger.Error(Category, "Saving settings failed", ex);
                return false;
            }
        }
    }

    public static AppSettings Defaults()
    {
        var settings = new AppSettings();
        var culture = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        settings.Interface.Language = culture == "de" ? "de" : "en";
        settings.Normalize();
        return settings;
    }

    private void TryBackupCorrupt()
    {
        try
        {
            File.Copy(paths.SettingsFile, paths.SettingsFile + ".corrupt", overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.Warn(Category, "Could not back up corrupt settings", ex);
        }
    }
}
