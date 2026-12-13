using System.Text;
using System.Text.Json;
using AutoClicker.Core.Configuration;
using AutoClicker.Core.Diagnostics;

namespace AutoClicker.Infrastructure;

public sealed record ProfileInfo(string Name, DateTimeOffset Modified, string FilePath);

/// <summary>Named profiles stored as one JSON file each.</summary>
public sealed class ProfileManager(AppPaths paths, IAppLogger logger)
{
    private const string Category = "Profiles";
    private const string Extension = ".acprofile.json";

    public IReadOnlyList<ProfileInfo> List()
    {
        if (!Directory.Exists(paths.ProfilesDirectory)) return [];

        var result = new List<ProfileInfo>();
        foreach (var file in Directory.EnumerateFiles(paths.ProfilesDirectory, "*" + Extension))
        {
            try
            {
                var profile = JsonStore.Read<Profile>(file);
                if (profile is null || string.IsNullOrWhiteSpace(profile.Name)) continue;
                result.Add(new ProfileInfo(profile.Name, profile.Modified, file));
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                logger.Warn(Category, $"Skipping unreadable profile {Path.GetFileName(file)}", ex);
            }
        }

        return result.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public Profile? Load(string name)
    {
        var path = PathFor(name);
        if (!File.Exists(path)) return null;
        var profile = JsonStore.Read<Profile>(path);
        profile?.Normalize();
        return profile;
    }

    public void Save(Profile profile)
    {
        ValidateName(profile.Name);
        profile.Name = profile.Name.Trim();
        profile.Modified = DateTimeOffset.Now;
        profile.Normalize();
        JsonStore.Write(PathFor(profile.Name), profile);
        logger.Info(Category, $"Saved profile '{profile.Name}'");
    }

    public bool Delete(string name)
    {
        var path = PathFor(name);
        if (!File.Exists(path)) return false;
        File.Delete(path);
        logger.Info(Category, $"Deleted profile '{name}'");
        return true;
    }

    public bool Exists(string name) => File.Exists(PathFor(name));

    public void Export(string name, string destination)
    {
        var profile = Load(name) ?? throw new FileNotFoundException($"Profile '{name}' not found.");
        JsonStore.Write(destination, profile);
    }

    /// <summary>Imports a profile file. Name collisions get a numeric suffix. Returns the stored name.</summary>
    public string Import(string source)
    {
        var profile = JsonStore.Read<Profile>(source) ?? throw new InvalidDataException("The file does not contain a profile.");
        if (string.IsNullOrWhiteSpace(profile.Name)) profile.Name = Path.GetFileNameWithoutExtension(source).Replace(".acprofile", "");
        profile.Normalize();

        var baseName = profile.Name.Trim();
        var name = baseName;
        for (var i = 2; Exists(name); i++) name = $"{baseName} ({i})";
        profile.Name = name;
        Save(profile);
        return name;
    }

    public static void ValidateName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Profile name must not be empty.");
        if (name.Trim().Length > 64) throw new ArgumentException("Profile name is too long (max. 64 characters).");
    }

    private string PathFor(string name) => Path.Combine(paths.ProfilesDirectory, ToFileName(name.Trim()) + Extension);

    /// <summary>File-system safe, collision-free mapping of arbitrary names.</summary>
    internal static string ToFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(name.Length);
        foreach (var c in name)
        {
            sb.Append(Array.IndexOf(invalid, c) >= 0 || c == '%' ? $"%{(int)c:X2}" : c);
        }

        return sb.ToString().ToLowerInvariant();
    }
}
