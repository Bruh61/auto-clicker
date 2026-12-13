using System.ComponentModel;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Markup;

namespace AutoClicker.App.Localization;

/// <summary>
/// Runtime-switchable translations. XAML binds to the indexer (<c>{l:Tr Key}</c>); switching the language raises
/// "Item[]" so every bound text updates immediately without restarting.
/// </summary>
public sealed class Loc : INotifyPropertyChanged
{
    public static Loc Instance { get; } = new();

    private IReadOnlyDictionary<string, string> _current = Strings.German;

    public event PropertyChangedEventHandler? PropertyChanged;

    public event EventHandler? LanguageChanged;

    public string Language { get; private set; } = "de";

    public CultureInfo Culture { get; private set; } = CultureInfo.GetCultureInfo("de-DE");

    public string this[string key] => _current.TryGetValue(key, out var value)
        ? value
        : Strings.English.TryGetValue(key, out var fallback) ? fallback : $"[{key}]";

    public string Format(string key, params object?[] args) => string.Format(Culture, this[key], args);

    public void SetLanguage(string language)
    {
        language = language == "en" ? "en" : "de";
        if (language == Language && _current.Count > 0 && ReferenceEquals(_current, language == "en" ? Strings.English : Strings.German)) return;
        Language = language;
        _current = language == "en" ? Strings.English : Strings.German;
        Culture = CultureInfo.GetCultureInfo(language == "en" ? "en-US" : "de-DE");
        CultureInfo.DefaultThreadCurrentUICulture = Culture;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Language)));
        LanguageChanged?.Invoke(this, EventArgs.Empty);
    }
}

/// <summary><c>Text="{l:Tr Dashboard.Title}"</c> – live-updating translated text.</summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class TrExtension(string key) : MarkupExtension
{
    public string Key { get; set; } = key;

    public override object ProvideValue(IServiceProvider serviceProvider)
    {
        var binding = new Binding($"[{Key}]") { Source = Loc.Instance, Mode = BindingMode.OneWay };
        return binding.ProvideValue(serviceProvider);
    }
}
