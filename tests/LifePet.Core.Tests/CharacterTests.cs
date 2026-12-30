using LifePet.Core;
using Xunit;

namespace LifePet.Core.Tests;

public class CharacterTests
{
    [Fact]
    public void Registry_HasFourValidCharacters_AnimalsAndNonAnimals()
    {
        Assert.Equal(4, CharacterRegistry.All.Count);
        Assert.Contains(CharacterRegistry.All, c => c.Kind == CharacterKind.Animal);
        Assert.Contains(CharacterRegistry.All, c => c.Kind == CharacterKind.NonAnimal);
        Assert.Equal(
            CharacterRegistry.All.Count,
            CharacterRegistry.All.Select(c => c.Id).Distinct().Count());
        foreach (var c in CharacterRegistry.All)
        {
            Assert.False(string.IsNullOrWhiteSpace(c.Id));
            Assert.False(string.IsNullOrWhiteSpace(c.NameKey));
            Assert.False(string.IsNullOrWhiteSpace(c.DescriptionKey));
            Assert.False(string.IsNullOrWhiteSpace(c.PersonalityKey));
            Assert.Equal(5, c.EvolutionStageNameKeys.Count);
            foreach (var hex in new[]
                     {
                         c.Palette.Primary, c.Palette.Secondary,
                         c.Palette.Accent, c.Palette.Outline,
                     })
                Assert.Matches("^#[0-9A-Fa-f]{6}$", hex);
        }
        Assert.True(CharacterRegistry.IsKnown(CharacterRegistry.DefaultId));
    }

    [Fact]
    public void DefaultState_SelectsPixel()
    {
        var state = new PetState();
        Assert.Equal("pixel", state.CharacterId);
        Assert.Equal("pixel", CharacterRegistry.Selected(state).Id);
    }

    [Fact]
    public void Switch_PreservesStatsLocationAndProgress()
    {
        var state = new PetState
        {
            Health = 42, Hunger = 61, Happiness = 33, Energy = 55,
            Xp = 1234, Level = 7, EvolutionStage = EvolutionStage.Teen,
            Location = PetLocation.Home, Hardcore = true,
            CriticalRecoveryRemaining = 2,
        };
        var created = state.CreatedAt;
        var lastActivity = state.LastActivityAt;

        Assert.True(CharacterRegistry.TrySwitch(state, "lux", "fa", out var def));

        Assert.Equal("lux", def.Id);
        Assert.Equal("lux", state.CharacterId);
        Assert.Equal("لوکس", state.Name);
        Assert.Equal(42, state.Health);
        Assert.Equal(61, state.Hunger);
        Assert.Equal(33, state.Happiness);
        Assert.Equal(55, state.Energy);
        Assert.Equal(1234, state.Xp);
        Assert.Equal(7, state.Level);
        Assert.Equal(EvolutionStage.Teen, state.EvolutionStage);
        Assert.Equal(PetLocation.Home, state.Location);
        Assert.True(state.Hardcore);
        Assert.Equal(2, state.CriticalRecoveryRemaining);
        Assert.Equal(created, state.CreatedAt);
        Assert.Equal(lastActivity, state.LastActivityAt);
    }

    [Fact]
    public void Switch_EnglishName_AndBackToAnimal()
    {
        var state = new PetState();
        Assert.True(CharacterRegistry.TrySwitch(state, "bolt", "en", out _));
        Assert.Equal("Bolt", state.Name);
        Assert.True(CharacterRegistry.TrySwitch(state, "ember", "en", out _));
        Assert.Equal("Ember", state.Name);
        Assert.Equal(CharacterKind.Animal, CharacterRegistry.Selected(state).Kind);
    }

    [Fact]
    public void UnknownId_SwitchRefused_NothingChanges()
    {
        var state = new PetState { Xp = 99 };
        Assert.False(CharacterRegistry.TrySwitch(state, "dragon-9000", "fa", out var def));
        Assert.Equal("pixel", def.Id);
        Assert.Equal("pixel", state.CharacterId);
        Assert.Equal(99, state.Xp);
        Assert.False(CharacterRegistry.TrySwitch(state, null, "fa", out _));
        Assert.False(CharacterRegistry.TrySwitch(state, "", "fa", out _));
    }

    [Fact]
    public void UnknownIdInState_FallsBackToDefault()
    {
        var state = new PetState { CharacterId = "from-the-future" };
        Assert.Equal("pixel", CharacterRegistry.Selected(state).Id);
        Assert.Equal("pixel", CharacterRegistry.Find(null).Id);
        Assert.Equal("pixel", CharacterRegistry.Find("").Id);
    }

    [Fact]
    public void Selection_PersistsThroughSaveLoad()
    {
        var dir = Directory.CreateTempSubdirectory("lifepet-char-test");
        try
        {
            var path = Path.Combine(dir.FullName, "state.json");
            var data = new PersistedData();
            CharacterRegistry.TrySwitch(data.State, "lux", "fa", out _);
            data.State.Xp = 777;
            PetStore.Save(path, data);

            var loaded = PetStore.Load(path);
            Assert.Equal("lux", loaded.State.CharacterId);
            Assert.Equal(777, loaded.State.Xp);
            Assert.Contains("\"CharacterId\": \"lux\"", File.ReadAllText(path));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void OldStateFile_WithoutCharacterId_LoadsAsPixel()
    {
        var dir = Directory.CreateTempSubdirectory("lifepet-char-test");
        try
        {
            var path = Path.Combine(dir.FullName, "state.json");
            File.WriteAllText(path,
                """{"State":{"Name":"پیکسل","Xp":5},"Settings":{"Language":"fa"}}""");
            var loaded = PetStore.Load(path);
            Assert.Equal("pixel", loaded.State.CharacterId);
            Assert.Equal(5, loaded.State.Xp);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void SelectCharacterIntent_CoreDecidesAndPersistsChoice()
    {
        var state = new PetState { Xp = 50, Location = PetLocation.Home };
        var processed = new List<string>();
        var lines = new[]
        {
            """{"schemaVersion":1,"id":"c1","type":"select_character","characterId":"lux","timestamp":"2026-12-30T18:00:00+03:30"}""",
        };

        var results = IntentProcessor.Process(
            state, lines, processed, DateTimeOffset.Now, "fa");

        var result = Assert.Single(results);
        Assert.True(result.Accepted);
        Assert.Equal("game.character.selected", result.ReasonKey);
        Assert.Equal("lux", result.CharacterId);
        Assert.Equal("lux", state.CharacterId);
        Assert.Equal(50, state.Xp);
        Assert.Equal(PetLocation.Home, state.Location);

        // Replay after restart: exactly once, no second result.
        var replay = IntentProcessor.Process(
            state, lines, processed, DateTimeOffset.Now, "fa");
        Assert.Empty(replay);
    }

    [Fact]
    public void SelectCharacterIntent_UnknownIdRefused()
    {
        var state = new PetState();
        var processed = new List<string>();
        var lines = new[]
        {
            """{"schemaVersion":1,"id":"c2","type":"select_character","characterId":"nope","timestamp":"2026-12-30T18:00:00+03:30"}""",
            """{"schemaVersion":1,"id":"c3","type":"select_character","timestamp":"2026-12-30T18:00:00+03:30"}""",
        };

        var results = IntentProcessor.Process(
            state, lines, processed, DateTimeOffset.Now);

        Assert.Equal(2, results.Count);
        Assert.All(results, r => Assert.False(r.Accepted));
        Assert.All(results, r =>
            Assert.Equal("game.character.unknown", r.ReasonKey));
        Assert.Equal("pixel", state.CharacterId);
    }
}

public class CharacterFirstRunTests
{
    [Fact]
    public void FreshState_HasNotChosenCharacterYet()
    {
        Assert.False(new PetState().CharacterChosen);
    }

    [Fact]
    public void ChoosingCharacter_SetsFirstRunFlag_AndPersists()
    {
        var dir = Directory.CreateTempSubdirectory("lifepet-char-test");
        try
        {
            var path = Path.Combine(dir.FullName, "state.json");
            var data = new PersistedData();
            Assert.False(data.State.CharacterChosen);
            CharacterRegistry.TrySwitch(data.State, "lux", "fa", out _);
            Assert.True(data.State.CharacterChosen);
            PetStore.Save(path, data);
            var loaded = PetStore.Load(path);
            Assert.True(loaded.State.CharacterChosen);
            Assert.Equal("lux", loaded.State.CharacterId);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void OldInstall_WithoutChoiceFlag_IsAskedOnce()
    {
        var dir = Directory.CreateTempSubdirectory("lifepet-char-test");
        try
        {
            var path = Path.Combine(dir.FullName, "state.json");
            File.WriteAllText(path,
                """{"State":{"Name":"پیکسل","Xp":5},"Settings":{"Language":"fa"}}""");
            var loaded = PetStore.Load(path);
            Assert.False(loaded.State.CharacterChosen);
            CharacterRegistry.TrySwitch(loaded.State, "pixel", "fa", out _);
            Assert.True(loaded.State.CharacterChosen);
            Assert.Equal(5, loaded.State.Xp);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void EveryCharacter_HasAbilitiesTraitsEthicsAndPenaltyFlavor()
    {
        foreach (var c in CharacterRegistry.All)
        {
            Assert.NotEmpty(c.Abilities);
            Assert.All(c.Abilities, a =>
            {
                Assert.False(string.IsNullOrWhiteSpace(a.Id));
                Assert.StartsWith($"character.{c.Id}.ability.", a.NameKey);
                Assert.StartsWith($"character.{c.Id}.ability.", a.DescriptionKey);
            });
            Assert.NotEmpty(c.BehaviorTraitKeys);
            Assert.False(string.IsNullOrWhiteSpace(c.EthicsKey));
            Assert.False(string.IsNullOrWhiteSpace(c.PenaltyFlavorKey));
            Assert.False(string.IsNullOrWhiteSpace(c.MischiefFlavorKey));
            Assert.False(string.IsNullOrWhiteSpace(c.SpeechFlavorKey));
        }
    }

    [Fact]
    public void Lux_HasExclusiveStarMageAbilities()
    {
        var lux = CharacterRegistry.Find("lux");
        Assert.Equal(CharacterKind.NonAnimal, lux.Kind);
        var abilityIds = lux.Abilities.Select(a => a.Id).ToList();
        Assert.Contains("lantern-glow", abilityIds);
        Assert.Contains("magic-sparkles", abilityIds);
        Assert.Contains("hat-magic", abilityIds);
        Assert.Contains("sovereign-lock", abilityIds);
        Assert.Contains("star-core", abilityIds);
        // Exclusive: no other character shares Lux's ability ids.
        foreach (var other in CharacterRegistry.All.Where(c => c.Id != "lux"))
            Assert.Empty(other.Abilities.Select(a => a.Id).Intersect(abilityIds));
    }

    [Fact]
    public void EveryCharacter_HasPaintedSpritePackAndRig()
    {
        var lux = CharacterRegistry.Find("lux");
        Assert.Equal(14, lux.SpriteFrames.Count);
        Assert.All(lux.SpriteFrames, f =>
            Assert.StartsWith("assets/characters/lux/", f));
        Assert.Equal("assets/characters/lux/rig.json", lux.RigPath);
        foreach (var other in CharacterRegistry.All.Where(c => c.Id != "lux"))
        {
            Assert.Equal(12, other.SpriteFrames.Count);
            Assert.All(other.SpriteFrames, f =>
                Assert.StartsWith($"assets/characters/{other.Id}/", f));
            Assert.Contains(other.SpriteFrames,
                f => f.EndsWith("/idle.png"));
            Assert.Contains(other.SpriteFrames,
                f => f.EndsWith("/back.png"));
            Assert.Equal($"assets/characters/{other.Id}/rig.json",
                other.RigPath);
        }
    }
    [Fact]
    public void EveryCharacter_HasItsOwnDistinctHomeTheme()
    {
        // v0.2.0: each home tells its character's story; no two
        // characters share a theme (not a recolor of one room).
        Assert.Equal(
            CharacterRegistry.All.Count,
            CharacterRegistry.All.Select(c => c.HomeThemeId).Distinct().Count());
        foreach (var c in CharacterRegistry.All)
        {
            Assert.False(string.IsNullOrWhiteSpace(c.HomeThemeId));
            Assert.Equal($"home.{c.Id}.name", c.HomeNameKey);
            Assert.True(c.AmbientActivityKeys.Count >= 2,
                $"{c.Id} needs at least two ambient home activities");
            Assert.All(c.AmbientActivityKeys, key =>
                Assert.StartsWith($"ambient.{c.Id}.", key));
        }
        Assert.Equal("star-mage-hideout",
            CharacterRegistry.Find("lux").HomeThemeId);
        Assert.Equal(4, CharacterRegistry.Find("lux").AmbientActivityKeys.Count);
    }
}
