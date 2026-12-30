using System.Text.Json;
using System.Text.Json.Serialization;

namespace LifePet.Core;

/// <summary>Everything persisted to %APPDATA%/LifePet/state.json.</summary>
public sealed class PersistedData
{
    public PetState State { get; set; } = new();
    public LifePetSettings Settings { get; set; } = new();

    /// <summary>Bridge event lines already consumed, per events.jsonl path,
    /// so old events are not rewarded twice after a restart.</summary>
    public Dictionary<string, int> BridgeLinesSeen { get; set; } = new();

    /// <summary>Last commit hash seen per project folder.</summary>
    public Dictionary<string, string> LastCommitSeen { get; set; } = new();

    /// <summary>Intent ids already consumed from intents.jsonl, so each
    /// shell intent is applied exactly once across restarts.</summary>
    public List<string> ProcessedIntentIds { get; set; } = new();

    /// <summary>Outcome of the most recently processed intent; the Godot
    /// game world reads this to display/animate the brain's decision.</summary>
    public IntentResult? LastIntentResult { get; set; }
}

/// <summary>JSON persistence with System.Text.Json. Local file only.</summary>
public static class PetStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string DefaultDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LifePet");

    public static string DefaultStatePath => Path.Combine(DefaultDirectory, "state.json");
    public static string DefaultDiaryPath => Path.Combine(DefaultDirectory, "LifePet-Diary.md");

    /// <summary>Append-only intent lines from presentation shells.</summary>
    public static string DefaultIntentsPath => Path.Combine(DefaultDirectory, "intents.jsonl");

    /// <summary>SQLite activity/event history.</summary>
    public static string DefaultHistoryDbPath => Path.Combine(DefaultDirectory, "history.db");

    /// <summary>Plain-file history exports (data ownership).</summary>
    public static string DefaultHistoryExportJsonPath =>
        Path.Combine(DefaultDirectory, "history-export.json");
    public static string DefaultHistoryExportMarkdownPath =>
        Path.Combine(DefaultDirectory, "history-export.md");

    public static void Save(string path, PersistedData data)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        // Write-then-replace so a crash mid-save cannot corrupt the state.
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(data, Options));
        File.Move(tmp, path, overwrite: true);
    }

    /// <summary>Loads state, or returns fresh data when the file is missing
    /// or unreadable (a corrupt file must never stop the pet from starting).</summary>
    public static PersistedData Load(string path)
    {
        try
        {
            if (!File.Exists(path)) return new PersistedData();
            return JsonSerializer.Deserialize<PersistedData>(File.ReadAllText(path), Options)
                   ?? new PersistedData();
        }
        catch
        {
            return new PersistedData();
        }
    }
}
