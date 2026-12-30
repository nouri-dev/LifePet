namespace LifePet.Core;

/// <summary>
/// Coin economy, shop catalog and playground rules (v0.1.0).
/// One central brain: every rule lives here in Core. Shells (Godot game
/// world) only display catalog/state and send intents (buy_item /
/// use_item / play); they never decide prices, effects or cooldowns.
///
/// Coins come ONLY from real activity (commit, focus session, agent
/// patch, successful build) through the same anti-spam reward path as
/// XP, with a daily cap. There is no real-money economy and no way to
/// buy coins. A small starting balance lets a new user test one
/// purchase before the first real activity.
/// </summary>
public enum ShopCategory
{
    Food,
    Toy,
    Decoration,
}

/// <summary>One data-driven catalog item. Name/description are
/// localization keys ("shop.item.{Id}.name" / ".description").</summary>
public sealed record ShopItem(
    string Id,
    int Price,
    ShopCategory Category,
    bool Consumable,
    double HungerDelta = 0,
    double HappinessDelta = 0,
    double EnergyDelta = 0,
    double HealthDelta = 0,
    string? FavoriteCharacterId = null,
    double FavoriteHappinessBonus = 0)
{
    public string NameKey => $"shop.item.{Id}.name";
    public string DescriptionKey => $"shop.item.{Id}.description";
}

/// <summary>One playground activity with its effect and cooldown.</summary>
public sealed record PlaygroundActivity(
    string Id,
    double HappinessDelta,
    double EnergyDelta,
    double HungerDelta,
    int CooldownMinutes)
{
    public string NameKey => $"playground.{Id}.name";
}

public static class Economy
{
    /// <summary>Starting balance so the first purchase can be tested
    /// before any real activity. Never refilled.</summary>
    public const int StartingCoins = 30;

    /// <summary>Hard daily cap on earned coins (anti-farm).</summary>
    public const int DailyCoinCap = 60;

    /// <summary>Max playground plays per day, all activities combined.</summary>
    public const int DailyPlayCap = 6;

    /// <summary>Below this energy the pet is too tired to play.</summary>
    public const double MinEnergyToPlay = 15;

    /// <summary>Cooldown between uses of a permanent toy.</summary>
    public static readonly TimeSpan ToyUseCooldown = TimeSpan.FromMinutes(30);

    public static readonly IReadOnlyList<ShopItem> Catalog = new[]
    {
        // Food (consumable): lowers hunger.
        new ShopItem("apple", 10, ShopCategory.Food, Consumable: true,
            HungerDelta: -20, HealthDelta: 2),
        new ShopItem("cake", 25, ShopCategory.Food, Consumable: true,
            HungerDelta: -45, HappinessDelta: 8),
        // Character favorite treat: extra happiness for its character.
        new ShopItem("star-candy", 15, ShopCategory.Food, Consumable: true,
            HungerDelta: -10, HappinessDelta: 6,
            FavoriteCharacterId: "lux", FavoriteHappinessBonus: 10),
        new ShopItem("sprout-snack", 15, ShopCategory.Food, Consumable: true,
            HungerDelta: -10, HappinessDelta: 6,
            FavoriteCharacterId: "pixel", FavoriteHappinessBonus: 10),
        // Toy (permanent, reusable with cooldown): happiness.
        new ShopItem("toy-ball", 30, ShopCategory.Toy, Consumable: false,
            HappinessDelta: 12, EnergyDelta: -4),
        // Decorations (permanent, shown in the house).
        new ShopItem("moon-lamp", 50, ShopCategory.Decoration, Consumable: false,
            HappinessDelta: 4),
        new ShopItem("star-rug", 40, ShopCategory.Decoration, Consumable: false,
            HappinessDelta: 3),
        new ShopItem("plant-pot", 35, ShopCategory.Decoration, Consumable: false,
            HappinessDelta: 3),
    };

    public static readonly IReadOnlyList<PlaygroundActivity> Playground = new[]
    {
        new PlaygroundActivity("swing", HappinessDelta: 10, EnergyDelta: -5,
            HungerDelta: 2, CooldownMinutes: 20),
        new PlaygroundActivity("slide", HappinessDelta: 12, EnergyDelta: -7,
            HungerDelta: 3, CooldownMinutes: 30),
        new PlaygroundActivity("ball", HappinessDelta: 14, EnergyDelta: -9,
            HungerDelta: 4, CooldownMinutes: 45),
    };

    public static ShopItem? FindItem(string? id) =>
        id is null ? null : Catalog.FirstOrDefault(
            i => string.Equals(i.Id, id, StringComparison.Ordinal));

    public static PlaygroundActivity? FindPlayground(string? id) =>
        id is null ? null : Playground.FirstOrDefault(
            a => string.Equals(a.Id, id, StringComparison.Ordinal));

    /// <summary>Coins one rewarded real activity earns (0 for anything
    /// that is not real work: failures, neutral starts, simulations).</summary>
    public static int CoinsFor(ActivityEvent e)
    {
        if (e.Outcome != ActivityOutcome.Success) return 0;
        if (string.Equals(e.Source, "simulation", StringComparison.OrdinalIgnoreCase))
            return 0; // the test button must not print money
        var coins = e.Tag switch
        {
            "build-success" => 15,
            "commit" => 10,
            "patch" => 8,
            "focus-session" => (int)Math.Round(12 * e.Intensity),
            _ => e.Kind is ActivityKind.Study or ActivityKind.Writing
                or ActivityKind.Exercise ? 10 : 5,
        };
        if (e.IsReturnToStaleProject) coins += 5;
        return coins;
    }

    /// <summary>
    /// Awards coins for a rewarded activity, enforcing the daily cap.
    /// Called by PetEngine only on the path that already passed the
    /// anti-spam reward cooldown, so commit spam earns nothing extra.
    /// Returns coins actually granted.
    /// </summary>
    public static int EarnCoins(PetState state, ActivityEvent e)
    {
        var wanted = CoinsFor(e);
        if (wanted <= 0) return 0;
        var day = e.Timestamp.ToString("yyyy-MM-dd");
        if (state.CoinsEarnedDay != day)
        {
            state.CoinsEarnedDay = day;
            state.CoinsEarnedToday = 0;
        }
        var granted = Math.Min(wanted, Math.Max(0, DailyCoinCap - state.CoinsEarnedToday));
        state.Coins += granted;
        state.CoinsEarnedToday += granted;
        return granted;
    }

    /// <summary>Buy decision. Mutates state only when accepted.</summary>
    public static (bool Accepted, string ReasonKey) Buy(
        PetState state, string? itemId, DateTimeOffset now)
    {
        var item = FindItem(itemId);
        if (item is null) return (false, "shop.unknownItem");
        if (state.IsDead) return (false, "game.whistle.dead");
        if (!item.Consumable && Owns(state, item.Id))
            return (false, "shop.alreadyOwned");
        if (state.Coins < item.Price) return (false, "shop.notEnoughCoins");

        state.Coins -= item.Price;
        if (item.Consumable)
            state.Inventory[item.Id] = state.Inventory.GetValueOrDefault(item.Id) + 1;
        else if (item.Category == ShopCategory.Decoration)
            state.OwnedDecorations.Add(item.Id);
        else
            state.Inventory[item.Id] = 1; // permanent toy
        if (item.Category == ShopCategory.Decoration)
            state.Happiness = Clamp(state.Happiness + item.HappinessDelta);
        return (true, "shop.bought");
    }

    /// <summary>Use a consumable (or the permanent toy) from inventory.</summary>
    public static (bool Accepted, string ReasonKey) Use(
        PetState state, string? itemId, DateTimeOffset now)
    {
        var item = FindItem(itemId);
        if (item is null) return (false, "shop.unknownItem");
        if (state.IsDead) return (false, "game.whistle.dead");
        if (item.Category == ShopCategory.Decoration)
            return (false, "shop.decorationNotUsable");
        if (state.Inventory.GetValueOrDefault(item.Id) <= 0)
            return (false, "shop.notInInventory");
        if (item.Category == ShopCategory.Food && state.Hunger <= 0)
            return (false, "shop.alreadyFull");
        if (!item.Consumable &&
            state.LastItemUseAt.TryGetValue(item.Id, out var lastUse) &&
            now - lastUse < ToyUseCooldown)
            return (false, "shop.toyCooldown");

        state.Hunger = Clamp(state.Hunger + item.HungerDelta);
        var happiness = item.HappinessDelta;
        if (item.FavoriteCharacterId is not null &&
            string.Equals(item.FavoriteCharacterId,
                CharacterRegistry.Selected(state).Id, StringComparison.Ordinal))
            happiness += item.FavoriteHappinessBonus;
        state.Happiness = Clamp(state.Happiness + happiness);
        state.Energy = Clamp(state.Energy + item.EnergyDelta);
        state.Health = Clamp(state.Health + item.HealthDelta);
        if (item.Consumable)
        {
            var left = state.Inventory[item.Id] - 1;
            if (left <= 0) state.Inventory.Remove(item.Id);
            else state.Inventory[item.Id] = left;
        }
        else
        {
            state.LastItemUseAt[item.Id] = now;
        }
        return (true, "shop.used");
    }

    /// <summary>Playground decision: happiness up, energy down (playing
    /// is not a way around needs), per-activity cooldown + daily cap.</summary>
    public static (bool Accepted, string ReasonKey) Play(
        PetState state, string? activityId, DateTimeOffset now)
    {
        var activity = FindPlayground(activityId);
        if (activity is null) return (false, "playground.unknown");
        if (state.IsDead) return (false, "game.whistle.dead");
        var condition = state.ConditionAt(now);
        if (condition is PetCondition.Sick or PetCondition.Critical)
            return (false, "playground.tooSick");
        if (state.Energy < MinEnergyToPlay)
            return (false, "playground.tooTired");

        var day = now.ToString("yyyy-MM-dd");
        if (state.PlaygroundDay != day)
        {
            state.PlaygroundDay = day;
            state.PlaygroundCountToday = 0;
        }
        if (state.PlaygroundCountToday >= DailyPlayCap)
            return (false, "playground.dailyCap");
        if (state.LastPlaygroundAt.TryGetValue(activity.Id, out var last) &&
            now - last < TimeSpan.FromMinutes(activity.CooldownMinutes))
            return (false, "playground.cooldown");

        state.Happiness = Clamp(state.Happiness + activity.HappinessDelta);
        state.Energy = Clamp(state.Energy + activity.EnergyDelta);
        state.Hunger = Clamp(state.Hunger + activity.HungerDelta);
        state.LastPlaygroundAt[activity.Id] = now;
        state.PlaygroundCountToday++;
        return (true, $"playground.{activity.Id}.done");
    }

    public static bool Owns(PetState state, string itemId) =>
        state.Inventory.GetValueOrDefault(itemId) > 0 ||
        state.OwnedDecorations.Contains(itemId);

    private static double Clamp(double v) => Math.Clamp(v, 0, 100);
}
