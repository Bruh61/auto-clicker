namespace AutoClicker.Infrastructure;

/// <summary>
/// Storage locations. Portable mode (a file named <c>portable.txt</c> next to the executable) keeps all data in a
/// <c>Data</c> folder beside the program; otherwise %APPDATA%\AdvancedAutoClicker is used.
/// </summary>
public sealed class AppPaths
{
    public const string AppFolderName = "AdvancedAutoClicker";
    public const string PortableMarker = "portable.txt";

    public AppPaths(string root, bool isPortable)
    {
        Root = root;
        IsPortable = isPortable;
        SettingsFile = Path.Combine(root, "settings.json");
        ProfilesDirectory = Path.Combine(root, "profiles");
        LogsDirectory = Path.Combine(root, "logs");
    }

    public string Root { get; }
    public bool IsPortable { get; }
    public string SettingsFile { get; }
    public string ProfilesDirectory { get; }
    public string LogsDirectory { get; }

    public static AppPaths Detect()
    {
        var baseDir = AppContext.BaseDirectory;
        if (File.Exists(Path.Combine(baseDir, PortableMarker)))
        {
            return new AppPaths(Path.Combine(baseDir, "Data"), isPortable: true);
        }

        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return new AppPaths(Path.Combine(appData, AppFolderName), isPortable: false);
    }

    public void EnsureCreated()
    {
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(ProfilesDirectory);
        Directory.CreateDirectory(LogsDirectory);
    }
}
