using System.ComponentModel;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;

namespace LifePet.App.Services;

/// <summary>
/// JSON-file localization. Each language is one embedded file
/// Resources/&lt;code&gt;.json (fa, en in v0.1); adding a third language later
/// means adding one such file only — it is discovered automatically and
/// appears in the language menu. RTL languages flip FlowDirection.
/// </summary>
public interface ILocalizationService : INotifyPropertyChanged
{
    string Language { get; }
    IReadOnlyList<string> AvailableLanguages { get; }
    FlowDirection FlowDirection { get; }
    string this[string key] { get; }
    string Format(string key, IReadOnlyDictionary<string, string>? args = null);
    void SetLanguage(string code);
    event EventHandler? LanguageChanged;
}

public sealed class LocalizationService : ILocalizationService
{
    private static readonly HashSet<string> RtlLanguages = new(StringComparer.OrdinalIgnoreCase)
        { "fa", "ar", "he", "ur" };

    private readonly Dictionary<string, Dictionary<string, string>> _tables = new();
    private Dictionary<string, string> _current = new();

    public string Language { get; private set; } = "fa";
    public IReadOnlyList<string> AvailableLanguages => _tables.Keys.OrderBy(k => k).ToList();
    public FlowDirection FlowDirection =>
        RtlLanguages.Contains(Language) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;

    public event PropertyChangedEventHandler? PropertyChanged;
    public event EventHandler? LanguageChanged;

    public LocalizationService()
    {
        var assembly = Assembly.GetExecutingAssembly();
        foreach (var name in assembly.GetManifestResourceNames())
        {
            // LifePet.App.Resources.<code>.json
            var parts = name.Split('.');
            if (parts.Length < 2 || parts[^1] != "json") continue;
            var code = parts[^2];
            using var stream = assembly.GetManifestResourceStream(name);
            if (stream is null) continue;
            using var reader = new StreamReader(stream);
            var table = JsonSerializer.Deserialize<Dictionary<string, string>>(reader.ReadToEnd());
            if (table is not null) _tables[code] = table;
        }
        SetLanguage(_tables.ContainsKey("fa") ? "fa" : AvailableLanguages.FirstOrDefault() ?? "en");
    }

    public string this[string key] => Format(key);

    public string Format(string key, IReadOnlyDictionary<string, string>? args = null)
    {
        if (!_current.TryGetValue(key, out var text))
        {
            // Fall back to English, then to the key itself: a missing
            // translation must never crash or blank the UI.
            if (_tables.TryGetValue("en", out var en) && en.TryGetValue(key, out var fallback))
                text = fallback;
            else
                return key;
        }
        if (args is null) return text;
        foreach (var (name, value) in args)
        {
            // Parameter values that are themselves keys (stage.baby,
            // condition.sick...) are localized too.
            var rendered = value.Contains('.') && _current.ContainsKey(value)
                ? _current[value] : value;
            text = text.Replace("{" + name + "}", rendered);
        }
        return text;
    }

    public void SetLanguage(string code)
    {
        if (!_tables.TryGetValue(code, out var table)) return;
        Language = code;
        _current = table;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Language)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(FlowDirection)));
        LanguageChanged?.Invoke(this, EventArgs.Empty);
    }
}
