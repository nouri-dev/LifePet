using LifePet.Core;
using Xunit;

namespace LifePet.Core.Tests;

public class IntentProcessorTests
{
    private static readonly DateTimeOffset Now =
        new(2026, 12, 30, 18, 0, 0, TimeSpan.FromHours(3.5));

    private static string Line(string id, string type, int schema = 1) =>
        $$"""{"schemaVersion":{{schema}},"id":"{{id}}","type":"{{type}}","timestamp":"2026-12-30T18:00:00+03:30"}""";

    private static PetState HappyOutside() => new()
    {
        Location = PetLocation.OutsideDesktop,
        Happiness = 70,
        Hunger = 30,
        Energy = 80,
    };

    [Fact]
    public void WhistleHome_AcceptedByCoreRules_MovesPetHome()
    {
        var state = HappyOutside();
        var processed = new List<string>();
        var results = IntentProcessor.Process(
            state, [Line("a1", PetIntent.WhistleHome)], processed, Now);

        var result = Assert.Single(results);
        Assert.True(result.Accepted);
        Assert.Equal("game.whistle.comesHome", result.ReasonKey);
        Assert.Equal(PetLocation.Home, state.Location);
        Assert.Equal(PetLocation.Home, result.Location);
        Assert.Contains("a1", processed);
    }

    [Fact]
    public void WhistleHome_SulkingPet_RefusedByCoreRules()
    {
        var state = HappyOutside();
        state.Happiness = 10;
        var results = IntentProcessor.Process(
            state, [Line("a1", PetIntent.WhistleHome)], new List<string>(), Now);

        var result = Assert.Single(results);
        Assert.False(result.Accepted);
        Assert.Equal("game.whistle.refusesMood", result.ReasonKey);
        Assert.Equal(PetLocation.OutsideDesktop, state.Location);
    }

    [Fact]
    public void SendOutside_FromHome_MovesPetOut()
    {
        var state = HappyOutside();
        state.Location = PetLocation.Home;
        var results = IntentProcessor.Process(
            state, [Line("b1", PetIntent.SendOutside)], new List<string>(), Now);

        Assert.True(Assert.Single(results).Accepted);
        Assert.Equal(PetLocation.OutsideDesktop, state.Location);
    }

    [Fact]
    public void SendOutside_WhileSleepingOnApp_Refused()
    {
        var state = HappyOutside();
        state.Location = PetLocation.SleepingOnApp;
        var results = IntentProcessor.Process(
            state, [Line("b1", PetIntent.SendOutside)], new List<string>(), Now);

        Assert.False(Assert.Single(results).Accepted);
        Assert.Equal(PetLocation.SleepingOnApp, state.Location);
    }

    [Fact]
    public void DuplicateIntent_ProcessedExactlyOnce_AcrossRestarts()
    {
        var state = HappyOutside();
        var processed = new List<string>();
        var lines = new[] { Line("a1", PetIntent.WhistleHome) };

        Assert.Single(IntentProcessor.Process(state, lines, processed, Now));
        // Replay after "restart": same persisted processed ids.
        Assert.Empty(IntentProcessor.Process(state, lines, processed, Now));
        Assert.Equal(PetLocation.Home, state.Location);
    }

    [Fact]
    public void MalformedUnknownAndFutureSchemaLines_AreIgnoredSafely()
    {
        var state = HappyOutside();
        var processed = new List<string>();
        var lines = new[]
        {
            "not json at all",
            "",
            """{"schemaVersion":1,"type":"whistle_home"}""", // no id
            Line("future", PetIntent.WhistleHome, schema: 99),
            Line("unknown", "teleport_to_moon"),
            Line("ok", PetIntent.WhistleHome),
        };
        var results = IntentProcessor.Process(state, lines, processed, Now);

        // Unknown types are refused with a result (v0.1.0), malformed
        // and future-schema lines still produce nothing.
        Assert.Equal(2, results.Count);
        Assert.False(results[0].Accepted);
        Assert.Equal("game.intent.unknown", results[0].ReasonKey);
        Assert.Equal("ok", results[1].IntentId);
        Assert.Equal(PetLocation.Home, state.Location);
        Assert.Contains("unknown", processed); // not retried forever
    }

    [Fact]
    public void ProcessedIds_AreCapped()
    {
        var state = HappyOutside();
        var processed = Enumerable.Range(0, IntentProcessor.MaxRememberedIds)
            .Select(i => $"old-{i}").ToList();
        IntentProcessor.Process(
            state, [Line("new", PetIntent.SendOutside)], processed, Now);
        Assert.Equal(IntentProcessor.MaxRememberedIds, processed.Count);
        Assert.Contains("new", processed);
    }
}

public class HistoryStoreTests : IDisposable
{
    private readonly string _dir =
        Path.Combine(Path.GetTempPath(), "lifepet-history-" + Guid.NewGuid().ToString("N"));

    private string DbPath => Path.Combine(_dir, "history.db");

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    [Fact]
    public void RecordQueryAndCount_RoundTrip()
    {
        using var store = new HistoryStore(DbPath);
        Assert.True(store.Record("activity.commit", "msg.commit",
            new Dictionary<string, string> { ["source"] = "LifePet" }));
        Assert.True(store.Record("lock.started", "diary.lock.title"));
        Assert.Equal(2, store.Count());

        var all = store.Query();
        Assert.Equal(2, all.Count);
        Assert.Equal("lock.started", all[0].Type); // most recent first
        var commits = store.Query(type: "activity.commit");
        Assert.Single(commits);
        Assert.Contains("LifePet", commits[0].ParamsJson);
    }

    [Fact]
    public void DedupeKey_InsertsOnlyOnce()
    {
        using var store = new HistoryStore(DbPath);
        Assert.True(store.Record("intent.whistle_home", "game.whistle.comesHome",
            dedupeKey: "intent:a1"));
        Assert.False(store.Record("intent.whistle_home", "game.whistle.comesHome",
            dedupeKey: "intent:a1"));
        Assert.Equal(1, store.Count());
    }

    [Fact]
    public void ReopeningExistingDatabase_KeepsHistory()
    {
        using (var store = new HistoryStore(DbPath))
            store.Record("activity.focus", "msg.focus");
        using var reopened = new HistoryStore(DbPath);
        Assert.Equal(1, reopened.Count());
    }

    [Fact]
    public void ExportJsonAndMarkdown_WriteFullHistory()
    {
        using var store = new HistoryStore(DbPath);
        store.Record("activity.commit", "msg.commit",
            new Dictionary<string, string> { ["source"] = "LifePet" });
        store.Record("location.changed", "game.wentOutside");

        var jsonPath = store.ExportJson(Path.Combine(_dir, "history-export.json"));
        var mdPath = store.ExportMarkdown(Path.Combine(_dir, "history-export.md"));

        var json = File.ReadAllText(jsonPath);
        Assert.Contains("activity.commit", json);
        Assert.Contains("location.changed", json);
        var md = File.ReadAllText(mdPath);
        Assert.Contains("activity.commit", md);
        Assert.Contains("game.wentOutside", md);
    }
}
