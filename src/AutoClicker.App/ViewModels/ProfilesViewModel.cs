using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows.Input;
using AutoClicker.App.Localization;
using AutoClicker.App.Mvvm;
using AutoClicker.App.Services;
using AutoClicker.Core.Configuration;
using AutoClicker.Core.Diagnostics;
using AutoClicker.Infrastructure;

namespace AutoClicker.App.ViewModels;

public sealed class ProfileItem(ProfileInfo info, bool isActive) : ObservableObject
{
    public ProfileInfo Info { get; } = info;
    public string Name => Info.Name;
    public string Modified => Loc.Instance.Format("Profiles.Modified", Info.Modified.LocalDateTime);
    public bool IsActive { get; } = isActive;
}

public sealed class ProfilesViewModel : ObservableObject
{
    private const string Category = "Profiles";
    private const string FileFilter = "Auto Clicker Profile (*.acprofile.json)|*.acprofile.json|JSON (*.json)|*.json";

    private readonly SettingsService _settings;
    private readonly ProfileManager _profiles;
    private readonly ClickerService _clicker;
    private readonly DialogService _dialogs;
    private readonly AppPaths _paths;
    private readonly IAppLogger _log;
    private ProfileItem? _selected;
    private string _newName = "";

    public ProfilesViewModel(SettingsService settings, ProfileManager profiles, ClickerService clicker, DialogService dialogs, AppPaths paths, IAppLogger log)
    {
        _settings = settings;
        _profiles = profiles;
        _clicker = clicker;
        _dialogs = dialogs;
        _paths = paths;
        _log = log;

        SaveCommand = new RelayCommand(SaveNew, () => !string.IsNullOrWhiteSpace(NewName));
        OverwriteCommand = new RelayCommand(Overwrite, () => Selected is not null);
        LoadCommand = new RelayCommand(Load, () => Selected is not null && !_clicker.Engine.IsActive);
        DeleteCommand = new RelayCommand(Delete, () => Selected is not null);
        ImportCommand = new RelayCommand(Import);
        ExportCommand = new RelayCommand(Export, () => Selected is not null);
        OpenFolderCommand = new RelayCommand(() => OpenFolder(_paths.ProfilesDirectory));
        Reload();
    }

    /// <summary>Raised after a profile replaced the click/target settings.</summary>
    public event EventHandler? ProfileApplied;

    public ObservableCollection<ProfileItem> Profiles { get; } = [];

    public ICommand SaveCommand { get; }
    public ICommand OverwriteCommand { get; }
    public ICommand LoadCommand { get; }
    public ICommand DeleteCommand { get; }
    public ICommand ImportCommand { get; }
    public ICommand ExportCommand { get; }
    public ICommand OpenFolderCommand { get; }

    public string ActiveProfile => _settings.Settings.ActiveProfile ?? Loc.Instance["Profiles.NoneActive"];

    public bool IsEmpty => Profiles.Count == 0;

    public ProfileItem? Selected
    {
        get => _selected;
        set => SetField(ref _selected, value);
    }

    public string NewName
    {
        get => _newName;
        set => SetField(ref _newName, value);
    }

    public void Reload()
    {
        var selectedName = Selected?.Name;
        Profiles.Clear();
        foreach (var info in _profiles.List())
        {
            Profiles.Add(new ProfileItem(info, info.Name == _settings.Settings.ActiveProfile));
        }

        Selected = Profiles.FirstOrDefault(p => p.Name == selectedName);
        RefreshAll();
    }

    private void SaveNew()
    {
        var name = NewName.Trim();
        if (_profiles.Exists(name) && !_dialogs.Confirm(Loc.Instance["Profiles.OverwriteTitle"], Loc.Instance.Format("Profiles.OverwriteText", name), Loc.Instance["Common.Overwrite"]))
        {
            return;
        }

        if (Store(name))
        {
            NewName = "";
            Reload();
            Selected = Profiles.FirstOrDefault(p => p.Name == name);
        }
    }

    private void Overwrite()
    {
        if (Selected is null) return;
        if (!_dialogs.Confirm(Loc.Instance["Profiles.OverwriteTitle"], Loc.Instance.Format("Profiles.OverwriteText", Selected.Name), Loc.Instance["Common.Overwrite"])) return;
        var name = Selected.Name;
        if (Store(name)) Reload();
    }

    private bool Store(string name)
    {
        try
        {
            _profiles.Save(new Profile { Name = name, Click = _settings.Settings.Click.Clone(), Target = _settings.Settings.Target.Clone() });
            _settings.Settings.ActiveProfile = name;
            _settings.MarkDirty();
            _clicker.Raise(MessageSeverity.Info, Loc.Instance.Format("Profiles.SavedMsg", name));
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            _log.Error(Category, "Saving profile failed", ex);
            _clicker.Raise(MessageSeverity.Error, Loc.Instance.Format("Profiles.SaveFailed", ex.Message));
            return false;
        }
    }

    private void Load()
    {
        if (Selected is null) return;
        try
        {
            var profile = _profiles.Load(Selected.Name);
            if (profile is null)
            {
                Reload();
                return;
            }

            Apply(profile);
            _clicker.Raise(MessageSeverity.Info, Loc.Instance.Format("Profiles.Loaded", profile.Name));
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            _log.Error(Category, "Loading profile failed", ex);
            _clicker.Raise(MessageSeverity.Error, Loc.Instance.Format("Profiles.LoadFailed", ex.Message));
        }
    }

    public void Apply(Profile profile)
    {
        _settings.Settings.Click = profile.Click.Clone();
        _settings.Settings.Target = profile.Target.Clone();
        _settings.Settings.ActiveProfile = profile.Name;
        _settings.MarkDirty();
        _clicker.ReloadTargetFromSettings();
        _ = _clicker.ApplyHotkeysAsync(); // activation mode may have changed
        Reload();
        ProfileApplied?.Invoke(this, EventArgs.Empty);
    }

    private void Delete()
    {
        if (Selected is null) return;
        var name = Selected.Name;
        if (!_dialogs.Confirm(Loc.Instance["Profiles.DeleteTitle"], Loc.Instance.Format("Profiles.DeleteText", name), Loc.Instance["Common.Delete"], danger: true)) return;
        try
        {
            _profiles.Delete(name);
            if (_settings.Settings.ActiveProfile == name)
            {
                _settings.Settings.ActiveProfile = null;
                _settings.MarkDirty();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _clicker.Raise(MessageSeverity.Error, ex.Message);
        }

        Reload();
    }

    private void Import()
    {
        var file = _dialogs.OpenFile(FileFilter);
        if (file is null) return;
        try
        {
            var name = _profiles.Import(file);
            Reload();
            Selected = Profiles.FirstOrDefault(p => p.Name == name);
            _clicker.Raise(MessageSeverity.Info, Loc.Instance.Format("Profiles.Imported", name));
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            _log.Error(Category, "Import failed", ex);
            _clicker.Raise(MessageSeverity.Error, Loc.Instance.Format("Profiles.ImportFailed", ex.Message));
        }
    }

    private void Export()
    {
        if (Selected is null) return;
        var file = _dialogs.SaveFile(FileFilter, ProfileFileName(Selected.Name));
        if (file is null) return;
        try
        {
            _profiles.Export(Selected.Name, file);
            _clicker.Raise(MessageSeverity.Info, Loc.Instance.Format("Profiles.Exported", Path.GetFileName(file)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FileNotFoundException)
        {
            _clicker.Raise(MessageSeverity.Error, ex.Message);
        }
    }

    private static string ProfileFileName(string name)
        => string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)) + ".acprofile.json";

    public static void OpenFolder(string path)
    {
        Directory.CreateDirectory(path);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
    }
}
