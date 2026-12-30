using LifePet.Core;
using Xunit;

namespace LifePet.Core.Tests;

/// <summary>v0.1.0 shop + playground: coins only from real activity,
/// daily cap, buy/use decisions, decoration ownership, playground
/// effect + cooldown, invalid intent/item rejection.</summary>
public class EconomyTests
{
    private static readonly DateTimeOffset Now =
        new(2026, 12, 30, 12, 0, 0, TimeSpan.FromHours(3.5));

    private static PetState Fresh() => new()
    {
        CharacterId = "lux",
        CharacterChosen = true,
        Location = PetLocation.Home,
        LastActivityAt = Now,
        LastTickAt = Now,
    };

    private static string Line(string id, string type, string payload = "") =>
        $$"""{"schemaVersion":1,"id":"{{id}}","type":"{{type}}"{{payload}},"timestamp":"2026-12-30T12:00:00+03:30"}""";

    [Fact]
    public void StartingBalance_AllowsOneTestPurchase()
    {
        var state = Fresh();
        Assert.Equal(Economy.StartingCoins, state.Coins);
        var (accepted, _) = Economy.Buy(state, "apple", Now);
        Assert.True(accepted);
        Assert.Equal(Economy.StartingCoins - 10, state.Coins);
        Assert.Equal(1, state.Inventory["apple"]);
    }

    [Fact]
    public void RealActivity_EarnsCoins_SimulationAndFailureDoNot()
    {
        var state = Fresh();
        var engine = new PetEngine(state);
        var commit = engine.ApplyActivity(
            ActivityEvent.Commit("proj", "feat", Now));
        Assert.Equal(10, commit.CoinsGained);
        Assert.Equal(Economy.StartingCoins + 10, state.Coins);

        var simulated = engine.ApplyActivity(ActivityEvent.Commit(
            "simulation", "simulated commit", Now.AddMinutes(30)));
        Assert.Equal(0, simulated.CoinsGained);

        var failed = engine.ApplyActivity(
            ActivityEvent.BuildFailed("proj", Now.AddMinutes(40)));
        Assert.Equal(0, failed.CoinsGained);
        Assert.Equal(Economy.StartingCoins + 10, state.Coins);
    }

    [Fact]
    public void CommitSpam_BlockedByRewardCooldown_EarnsNoCoins()
    {
        var state = Fresh();
        var engine = new PetEngine(state);
        engine.ApplyActivity(ActivityEvent.Commit("proj", "a", Now));
        var spam = engine.ApplyActivity(
            ActivityEvent.Commit("proj", "b", Now.AddMinutes(2)));
        Assert.True(spam.BlockedByCooldown);
        Assert.Equal(0, spam.CoinsGained);
        Assert.Equal(Economy.StartingCoins + 10, state.Coins);
    }

    [Fact]
    public void DailyCap_StopsEarning_AndResetsNextDay()
    {
        var state = Fresh();
        var engine = new PetEngine(state);
        // Alternate tags to pass the per-tag reward cooldown.
        for (var i = 0; i < 12; i++)
        {
            var at = Now.AddMinutes(i * 11);
            engine.ApplyActivity(i % 2 == 0
                ? ActivityEvent.BuildSucceeded("proj", at)
                : ActivityEvent.Commit("proj", "c", at));
        }
        Assert.Equal(Economy.DailyCoinCap, state.CoinsEarnedToday);
        Assert.Equal(Economy.StartingCoins + Economy.DailyCoinCap, state.Coins);

        var nextDay = engine.ApplyActivity(
            ActivityEvent.Commit("proj", "tomorrow", Now.AddDays(1)));
        Assert.Equal(10, nextDay.CoinsGained);
        Assert.Equal(10, state.CoinsEarnedToday);
    }

    [Fact]
    public void FocusSession_EarnsCoinsScaledByIntensity()
    {
        var state = Fresh();
        var engine = new PetEngine(state);
        var result = engine.ApplyActivity(ActivityEvent.FocusSession(50, Now));
        Assert.Equal(24, result.CoinsGained); // 12 * (50/25)
    }

    [Fact]
    public void Buy_WithoutEnoughCoins_RefusedAndBalanceUntouched()
    {
        var state = Fresh();
        state.Coins = 5;
        var (accepted, reason) = Economy.Buy(state, "cake", Now);
        Assert.False(accepted);
        Assert.Equal("shop.notEnoughCoins", reason);
        Assert.Equal(5, state.Coins);
        Assert.Empty(state.Inventory);
    }

    [Fact]
    public void Buy_UnknownItem_Refused()
    {
        var state = Fresh();
        var (accepted, reason) = Economy.Buy(state, "rocket", Now);
        Assert.False(accepted);
        Assert.Equal("shop.unknownItem", reason);
        Assert.Equal(Economy.StartingCoins, state.Coins);
    }

    [Fact]
    public void UseFood_ReducesHungerAndConsumesItem()
    {
        var state = Fresh();
        state.Hunger = 60;
        Economy.Buy(state, "apple", Now);
        var (accepted, _) = Economy.Use(state, "apple", Now);
        Assert.True(accepted);
        Assert.Equal(40, state.Hunger);
        Assert.False(state.Inventory.ContainsKey("apple"));

        var again = Economy.Use(state, "apple", Now);
        Assert.False(again.Accepted);
        Assert.Equal("shop.notInInventory", again.ReasonKey);
    }

    [Fact]
    public void UseFood_WhenFull_RefusedAndItemKept()
    {
        var state = Fresh();
        state.Hunger = 0;
        Economy.Buy(state, "apple", Now);
        var (accepted, reason) = Economy.Use(state, "apple", Now);
        Assert.False(accepted);
        Assert.Equal("shop.alreadyFull", reason);
        Assert.Equal(1, state.Inventory["apple"]);
    }

    [Fact]
    public void FavoriteTreat_GivesBonusOnlyToItsCharacter()
    {
        var lux = Fresh();
        lux.Hunger = 50;
        lux.Happiness = 50;
        Economy.Buy(lux, "star-candy", Now);
        Economy.Use(lux, "star-candy", Now);
        Assert.Equal(50 + 6 + 10, lux.Happiness); // base + favorite bonus

        var pixel = Fresh();
        pixel.CharacterId = "pixel";
        pixel.Hunger = 50;
        pixel.Happiness = 50;
        Economy.Buy(pixel, "star-candy", Now);
        Economy.Use(pixel, "star-candy", Now);
        Assert.Equal(50 + 6, pixel.Happiness);
    }

    [Fact]
    public void Decoration_OwnedOnce_ShownInState_SecondBuyRefused()
    {
        var state = Fresh();
        state.Coins = 200;
        var first = Economy.Buy(state, "moon-lamp", Now);
        Assert.True(first.Accepted);
        Assert.Contains("moon-lamp", state.OwnedDecorations);
        Assert.Equal(150, state.Coins);

        var second = Economy.Buy(state, "moon-lamp", Now);
        Assert.False(second.Accepted);
        Assert.Equal("shop.alreadyOwned", second.ReasonKey);
        Assert.Equal(150, state.Coins);
        Assert.Single(state.OwnedDecorations);
    }

    [Fact]
    public void Toy_Permanent_UseHasCooldown()
    {
        var state = Fresh();
        state.Happiness = 50;
        Assert.True(Economy.Buy(state, "toy-ball", Now).Accepted);
        Assert.True(Economy.Use(state, "toy-ball", Now).Accepted);
        Assert.Equal(62, state.Happiness);
        Assert.Equal(1, state.Inventory["toy-ball"]); // not consumed

        var tooSoon = Economy.Use(state, "toy-ball", Now.AddMinutes(5));
        Assert.False(tooSoon.Accepted);
        Assert.Equal("shop.toyCooldown", tooSoon.ReasonKey);

        Assert.True(Economy.Use(state, "toy-ball",
            Now.AddMinutes(31)).Accepted);
    }

    [Fact]
    public void Playground_RaisesHappinessCostsEnergy_ThenCooldown()
    {
        var state = Fresh();
        state.Happiness = 50;
        state.Energy = 80;
        state.Hunger = 30;
        var (accepted, reason) = Economy.Play(state, "swing", Now);
        Assert.True(accepted);
        Assert.Equal("playground.swing.done", reason);
        Assert.Equal(60, state.Happiness);
        Assert.Equal(75, state.Energy);
        Assert.Equal(32, state.Hunger);

        var again = Economy.Play(state, "swing", Now.AddMinutes(5));
        Assert.False(again.Accepted);
        Assert.Equal("playground.cooldown", again.ReasonKey);
        Assert.Equal(60, state.Happiness); // unchanged

        // A different activity is not on the swing's cooldown.
        Assert.True(Economy.Play(state, "slide", Now.AddMinutes(5)).Accepted);
        // After the cooldown the swing works again.
        Assert.True(Economy.Play(state, "swing", Now.AddMinutes(21)).Accepted);
    }

    [Fact]
    public void Playground_DailyCapAndTiredAndSickRefusals()
    {
        var tired = Fresh();
        tired.Energy = 10;
        Assert.Equal("playground.tooTired",
            Economy.Play(tired, "ball", Now).ReasonKey);

        var sick = Fresh();
        sick.LastActivityAt = Now.AddDays(-4);
        Assert.Equal("playground.tooSick",
            Economy.Play(sick, "ball", Now).ReasonKey);

        var state = Fresh();
        state.Energy = 100;
        for (var i = 0; i < Economy.DailyPlayCap; i++)
        {
            // Rotate activities and jump past each cooldown.
            var id = Economy.Playground[i % Economy.Playground.Count].Id;
            Assert.True(Economy.Play(state, id,
                Now.AddMinutes(i * 46)).Accepted);
            state.Energy = 100;
        }
        var over = Economy.Play(state, "swing", Now.AddHours(6));
        Assert.False(over.Accepted);
        Assert.Equal("playground.dailyCap", over.ReasonKey);
    }

    [Fact]
    public void Playground_UnknownActivity_Refused()
    {
        var state = Fresh();
        var (accepted, reason) = Economy.Play(state, "rocket", Now);
        Assert.False(accepted);
        Assert.Equal("playground.unknown", reason);
    }

    [Fact]
    public void Intents_BuyUsePlay_AppliedOnceWithResultEcho()
    {
        var state = Fresh();
        state.Hunger = 60;
        var processed = new List<string>();
        var lines = new[]
        {
            Line("b1", PetIntent.BuyItem, ",\"itemId\":\"apple\""),
            Line("u1", PetIntent.UseItem, ",\"itemId\":\"apple\""),
            Line("p1", PetIntent.Play, ",\"activityId\":\"swing\""),
            Line("b1", PetIntent.BuyItem, ",\"itemId\":\"apple\""), // replay
        };
        var results = IntentProcessor.Process(state, lines, processed, Now);

        Assert.Equal(3, results.Count); // duplicate id skipped
        Assert.All(results, r => Assert.True(r.Accepted));
        Assert.Equal("apple", results[0].ItemId);
        Assert.Equal(Economy.StartingCoins - 10, results[0].Coins);
        Assert.Equal("swing", results[2].ActivityId);
        Assert.Equal(42, state.Hunger); // 60 - 20 apple + 2 swing
    }

    [Fact]
    public void Intents_InvalidItemAndUnknownType_RefusedWithResult()
    {
        var state = Fresh();
        var processed = new List<string>();
        var lines = new[]
        {
            Line("x1", PetIntent.BuyItem, ",\"itemId\":\"rocket\""),
            Line("x2", "teleport_to_moon"),
            Line("x3", PetIntent.Play), // missing activityId
        };
        var results = IntentProcessor.Process(state, lines, processed, Now);

        Assert.Equal(3, results.Count);
        Assert.All(results, r => Assert.False(r.Accepted));
        Assert.Equal("shop.unknownItem", results[0].ReasonKey);
        Assert.Equal("game.intent.unknown", results[1].ReasonKey);
        Assert.Equal("playground.unknown", results[2].ReasonKey);
        Assert.Equal(Economy.StartingCoins, state.Coins);
    }

    [Fact]
    public void Catalog_IsDataDrivenWithTranslationKeys()
    {
        Assert.All(Economy.Catalog, item =>
        {
            Assert.True(item.Price > 0);
            Assert.Equal($"shop.item.{item.Id}.name", item.NameKey);
        });
        Assert.Contains(Economy.Catalog, i => i.Category == ShopCategory.Food);
        Assert.Contains(Economy.Catalog, i => i.Category == ShopCategory.Toy);
        Assert.Contains(Economy.Catalog,
            i => i.Category == ShopCategory.Decoration);
        Assert.Equal(3, Economy.Playground.Count);
    }

    [Fact]
    public void OldStateJson_WithoutEconomyFields_LoadsWithDefaults()
    {
        var path = Path.Combine(Path.GetTempPath(),
            $"lifepet-old-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path,
                """{"State":{"Name":"لوکس","Coins":null},"Settings":{}}"""
                    .Replace(",\"Coins\":null", ""));
            var data = PetStore.Load(path);
            Assert.Equal(Economy.StartingCoins, data.State.Coins);
            Assert.Empty(data.State.Inventory);
            Assert.Empty(data.State.OwnedDecorations);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
