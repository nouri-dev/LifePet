using LifePet.Core;
using Xunit;

namespace LifePet.Core.Tests;

public class PersistenceAndBridgeTests
{
    [Fact]
    public void PersistenceRoundTripKeepsStateAndSettings()
    {
        var dir = Directory.CreateDirectory(
            Path.Combine(Path.GetTempPath(), "lifepet-test-" + Guid.NewGuid().ToString("N")));
        try
        {
            var path = Path.Combine(dir.FullName, "state.json");
            var data = new PersistedData();
            data.State.Name = "پیکسل";
            data.State.Xp = 123;
            data.State.Level = 2;
            data.State.EvolutionStage = EvolutionStage.Baby;
            data.State.Hardcore = true;
            data.Settings.ProjectFolders.Add(@"D:\AmirPortfolio");
            data.Settings.SoundEnabled = false;
            data.BridgeLinesSeen[@"D:\ChatAgentBridge"] = 7;
            data.LastCommitSeen[@"D:\AmirPortfolio"] = "abc123";

            PetStore.Save(path, data);
            var loaded = PetStore.Load(path);

            Assert.Equal(123, loaded.State.Xp);
            Assert.Equal(EvolutionStage.Baby, loaded.State.EvolutionStage);
            Assert.True(loaded.State.Hardcore);
            Assert.Contains(@"D:\AmirPortfolio", loaded.Settings.ProjectFolders);
            Assert.False(loaded.Settings.SoundEnabled);
            Assert.Equal(7, loaded.BridgeLinesSeen[@"D:\ChatAgentBridge"]);
            Assert.Equal("abc123", loaded.LastCommitSeen[@"D:\AmirPortfolio"]);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void MissingOrCorruptStateFileReturnsFreshData()
    {
        var missing = PetStore.Load(Path.Combine(Path.GetTempPath(),
            "lifepet-missing-" + Guid.NewGuid().ToString("N"), "state.json"));
        Assert.Equal(1, missing.State.Level);

        var corruptPath = Path.Combine(Path.GetTempPath(),
            "lifepet-corrupt-" + Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(corruptPath, "{ this is not json");
        try
        {
            var loaded = PetStore.Load(corruptPath);
            Assert.Equal(1, loaded.State.Level);
        }
        finally
        {
            File.Delete(corruptPath);
        }
    }

    [Fact]
    public void BridgeEventsAreParsedTolerantly()
    {
        var lines = new[]
        {
            """{"type":"patch","status":"applied","timestamp":"2026-12-30T10:00:00+03:30"}""",
            """{"event":"build","result":"ok"}""",
            """{"kind":"build","status":"failed","message":"CS1002"}""",
            """{"type":"something-unknown","status":"ok"}""",
            "this line is not json at all",
            "",
        };
        var events = BridgeEventReader.ParseLines(lines, "ChatAgentBridge");
        Assert.Equal(3, events.Count);
        Assert.Equal("patch", events[0].Tag);
        Assert.Equal("build-success", events[1].Tag);
        Assert.Equal("build-failed", events[2].Tag);
        Assert.Equal(ActivityOutcome.Failure, events[2].Outcome);
    }

    [Fact]
    public void MissingBridgeFileMeansNoEvents()
    {
        var folder = Path.Combine(Path.GetTempPath(),
            "lifepet-nobridge-" + Guid.NewGuid().ToString("N"));
        var (events, total) = BridgeEventReader.ReadNew(folder, skipLines: 0);
        Assert.Empty(events);
        Assert.Equal(0, total);
    }

    [Fact]
    public void BridgeReadNewSkipsAlreadySeenLines()
    {
        var dir = Directory.CreateDirectory(
            Path.Combine(Path.GetTempPath(), "lifepet-bridge-" + Guid.NewGuid().ToString("N")));
        try
        {
            var bridgeDir = Directory.CreateDirectory(Path.Combine(dir.FullName, ".chatbridge"));
            File.WriteAllLines(Path.Combine(bridgeDir.FullName, "events.jsonl"), new[]
            {
                """{"type":"patch","status":"applied"}""",
                """{"type":"build","status":"ok"}""",
            });
            var (first, total) = BridgeEventReader.ReadNew(dir.FullName, skipLines: 0);
            Assert.Equal(2, first.Count);
            Assert.Equal(2, total);
            var (second, _) = BridgeEventReader.ReadNew(dir.FullName, skipLines: total);
            Assert.Empty(second);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void GitProbeOnMissingFolderIsGraceful()
    {
        var info = GitProjectProbe.Probe(Path.Combine(Path.GetTempPath(),
            "lifepet-nofolder-" + Guid.NewGuid().ToString("N")));
        Assert.False(info.IsGitRepo);
        Assert.Equal("error.folderMissing", info.ErrorKey);
    }

    [Fact]
    public void DiaryWriterCreatesAndAppendsMarkdown()
    {
        var dir = Directory.CreateDirectory(
            Path.Combine(Path.GetTempPath(), "lifepet-diary-" + Guid.NewGuid().ToString("N")));
        try
        {
            var path = Path.Combine(dir.FullName, "LifePet-Diary.md");
            // The app renders localized markdown; the writer just appends it.
            DiaryWriter.Append(path, "## امروز — به دنیا اومد\n\nاولین روز زندگی پیکسله.\n\n",
                "# دفتر خاطرات حیوان من 🐾\n\n");
            DiaryWriter.Append(path, "## امروز — کامیت جدید\n\nاولین غذا رو خورد.\n\n",
                "# دفتر خاطرات حیوان من 🐾\n\n");
            var text = File.ReadAllText(path);
            Assert.Contains("دفتر خاطرات", text);
            Assert.Contains("به دنیا اومد", text);
            Assert.Contains("کامیت جدید", text);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }
}
