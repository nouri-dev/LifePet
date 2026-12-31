using System.Text.Json;

namespace LifePet.Core;

/// <summary>
/// Versioned intent contract between presentation shells (Godot game
/// world, future Android companion) and the one central brain
/// (LifePet.Core, hosted by the WPF desktop shell).
///
/// Shells NEVER compute pet rules. They append one JSON line per intent
/// to intents.jsonl next to state.json:
///   {"schemaVersion":1,"id":"unique-id","type":"whistle_home",
///    "timestamp":"2026-12-30T18:00:00+03:30"}
/// The brain consumes each intent exactly once (dedupe by id, persisted),
/// applies Core rules, and writes the outcome into state.json as
/// LastIntentResult for the shell to display/animate. Malformed lines and
/// unknown types/schema versions are ignored (but marked processed when
/// they carry an id, so they are not retried forever).
/// Full contract: docs/api-contracts-fa.md.
/// </summary>
public sealed record PetIntent(
    int SchemaVersion,
    string Id,
    string Type,
    DateTimeOffset Timestamp,
    string? CharacterId = null,
    string? ItemId = null,
    string? ActivityId = null)
{
    public const int CurrentSchemaVersion = 1;
    public const string WhistleHome = "whistle_home";
    public const string SendOutside = "send_outside";

    /// <summary>Select a character pack; payload: "characterId".
    /// The brain validates the id against CharacterRegistry and
    /// persists the choice; shells only render the result.</summary>
    public const string SelectCharacter = "select_character";

    /// <summary>Buy a shop item; payload: "itemId". Core decides
    /// balance/ownership (see Economy.Buy).</summary>
    public const string BuyItem = "buy_item";

    /// <summary>Use an inventory item; payload: "itemId".</summary>
    public const string UseItem = "use_item";

    /// <summary>Playground activity; payload: "activityId"
    /// (swing / slide / ball). Core decides effect + cooldown.</summary>
    public const string Play = "play";
}

/// <summary>Outcome of one processed intent, written into state.json.</summary>
public sealed class IntentResult
{
    public string IntentId { get; set; } = "";
    public string Type { get; set; } = "";
    public bool Accepted { get; set; }

    /// <summary>Localization key explaining the outcome; shells render it.</summary>
    public string ReasonKey { get; set; } = "";

    /// <summary>Pet location after the intent was applied.</summary>
    public PetLocation Location { get; set; }

    /// <summary>Selected character id after the intent was applied.</summary>
    public string CharacterId { get; set; } = CharacterRegistry.DefaultId;

    /// <summary>Coin balance after the intent was applied.</summary>
    public int Coins { get; set; }

    /// <summary>Echo of the shop item id, for buy/use results.</summary>
    public string? ItemId { get; set; }

    /// <summary>Echo of the playground activity id, for play results.</summary>
    public string? ActivityId { get; set; }

    public DateTimeOffset ProcessedAt { get; set; }
}

public static class IntentProcessor
{
    /// <summary>Cap on remembered intent ids; oldest are forgotten first.
    /// Intents are user-paced, so this covers a very long history.</summary>
    public const int MaxRememberedIds = 500;

    /// <summary>
    /// Processes intent JSON lines in order against the pet state.
    /// Mutates <paramref name="state"/> (location) and
    /// <paramref name="processedIds"/> (dedupe set, persisted by caller).
    /// Returns one result per newly processed intent; already-seen ids and
    /// unparseable lines produce no result and no state change, so replaying
    /// the whole file after a restart is safe.
    /// </summary>
    public static IReadOnlyList<IntentResult> Process(
        PetState state,
        IEnumerable<string> lines,
        List<string> processedIds,
        DateTimeOffset now,
        string language = "fa")
    {
        var results = new List<IntentResult>();
        var seen = new HashSet<string>(processedIds, StringComparer.Ordinal);

        foreach (var line in lines)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            var intent = TryParse(line);
            if (intent is null) continue;               // malformed: ignore
            if (!seen.Add(intent.Id)) continue;         // duplicate: skip
            processedIds.Add(intent.Id);

            var result = Apply(state, intent, now, language);
            if (result is not null) results.Add(result);
        }

        if (processedIds.Count > MaxRememberedIds)
            processedIds.RemoveRange(0, processedIds.Count - MaxRememberedIds);
        return results;
    }

    private static IntentResult? Apply(PetState state, PetIntent intent, DateTimeOffset now, string language)
    {
        bool accepted;
        string reasonKey;
        switch (intent.Type)
        {
            case PetIntent.WhistleHome:
            {
                var outcome = LocationRules.WhistleHome(state);
                accepted = outcome is WhistleHomeOutcome.ComesHome
                    or WhistleHomeOutcome.AlreadyHome;
                if (outcome == WhistleHomeOutcome.ComesHome)
                    state.Location = PetLocation.Home;
                // Lux answers a whistle with sparkles in the house too
                // (Core-timed burst persisted for the Godot shell).
                if (accepted)
                    LuxAbilities.Evaluate(state, now,
                        new LuxAbilityContext(Sparkle: LuxSparkleEvent.Whistle));
                reasonKey = LocationRules.MessageKey(outcome);
                break;
            }
            case PetIntent.SendOutside:
            {
                if (state.IsDead)
                {
                    accepted = false;
                    reasonKey = "game.whistle.dead";
                }
                else if (state.Location == PetLocation.SleepingOnApp)
                {
                    // Sleeping on (locking) an app: only the lock rules /
                    // whistle / real activity end that, not a game button.
                    accepted = false;
                    reasonKey = "game.sleepingOnApp";
                }
                else if (state.Location == PetLocation.OutsideDesktop)
                {
                    accepted = true;
                    reasonKey = "game.outside";
                }
                else
                {
                    state.Location = PetLocation.OutsideDesktop;
                    accepted = true;
                    reasonKey = "game.wentOutside";
                }
                break;
            }
            case PetIntent.SelectCharacter:
            {
                // Core decides: unknown pack ids are refused, a known
                // switch preserves every stat (see CharacterRegistry).
                accepted = CharacterRegistry.TrySwitch(
                    state, intent.CharacterId, language, out _);
                if (accepted) LuxAbilities.Evaluate(state, now);
                reasonKey = accepted
                    ? "game.character.selected"
                    : "game.character.unknown";
                break;
            }
            case PetIntent.BuyItem:
                (accepted, reasonKey) = Economy.Buy(state, intent.ItemId, now);
                break;
            case PetIntent.UseItem:
                (accepted, reasonKey) = Economy.Use(state, intent.ItemId, now);
                break;
            case PetIntent.Play:
                (accepted, reasonKey) = Economy.Play(state, intent.ActivityId, now);
                break;
            default:
                // Unknown type: refused with a result (never silently
                // dropped), still marked processed so it is not retried.
                accepted = false;
                reasonKey = "game.intent.unknown";
                break;
        }

        return new IntentResult
        {
            IntentId = intent.Id,
            Type = intent.Type,
            Accepted = accepted,
            ReasonKey = reasonKey,
            Location = state.Location,
            CharacterId = CharacterRegistry.Selected(state).Id,
            Coins = state.Coins,
            ItemId = intent.ItemId,
            ActivityId = intent.ActivityId,
            ProcessedAt = now,
        };
    }

    /// <summary>Parses one intent line; null when malformed, missing an id,
    /// or from an unsupported (future) schema version.</summary>
    public static PetIntent? TryParse(string line)
    {
        try
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;

            var schema = root.TryGetProperty("schemaVersion", out var s)
                && s.TryGetInt32(out var v) ? v : 0;
            if (schema != PetIntent.CurrentSchemaVersion) return null;

            var id = root.TryGetProperty("id", out var idEl)
                ? idEl.GetString() : null;
            var type = root.TryGetProperty("type", out var typeEl)
                ? typeEl.GetString() : null;
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(type))
                return null;

            var timestamp = root.TryGetProperty("timestamp", out var tsEl)
                && tsEl.ValueKind == JsonValueKind.String
                && DateTimeOffset.TryParse(tsEl.GetString(), out var parsed)
                    ? parsed
                    : DateTimeOffset.MinValue;
            string? Payload(string name) =>
                root.TryGetProperty(name, out var el)
                && el.ValueKind == JsonValueKind.String ? el.GetString() : null;
            return new PetIntent(schema, id, type, timestamp,
                Payload("characterId"), Payload("itemId"), Payload("activityId"));
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
