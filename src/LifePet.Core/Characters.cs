namespace LifePet.Core;

/// <summary>Animal companion or a non-animal character (mage, robot...).
/// Both kinds share the same simulation: needs, penalty ladder, lock,
/// mischief, evolution. Only presentation and flavor differ.</summary>
public enum CharacterKind
{
    Animal,
    NonAnimal,
}

/// <summary>Hex colors a shell renderer uses as its starting palette.
/// Renderers may shade/derive from these; they must not invent a
/// different identity color per shell.</summary>
public sealed record CharacterPalette(
    string Primary,
    string Secondary,
    string Accent,
    string Outline);

/// <summary>One exclusive ability of a character pack (data only;
/// shells render its effect, Core owns the definition).</summary>
public sealed record CharacterAbility(
    string Id, string NameKey, string DescriptionKey);

/// <summary>
/// One selectable character pack definition. This is DATA, not behavior:
/// adding a character means adding one definition here, its Fa/En
/// resource keys, and a renderer in each shell (WPF + Godot) — no core
/// rule changes. See docs/characters-fa.md.
/// NameKey/DescriptionKey/PersonalityKey/EvolutionStageNameKeys are
/// localization keys; shells resolve them in their own resource files.
/// </summary>
public sealed record CharacterDefinition(
    string Id,
    CharacterKind Kind,
    string NameKey,
    string DescriptionKey,
    string PersonalityKey,
    CharacterPalette Palette,
    IReadOnlyList<string> EvolutionStageNameKeys,
    string DefaultNameFa,
    string DefaultNameEn,
    IReadOnlyList<CharacterAbility> Abilities,
    IReadOnlyList<string> BehaviorTraitKeys,
    string EthicsKey,
    string PenaltyFlavorKey,
    string MischiefFlavorKey,
    string SpeechFlavorKey)
{
    /// <summary>Painted sprite frames (repo-relative paths under
    /// assets/characters/&lt;id&gt;/), empty for vector-only packs.
    /// Shells render these when present; vector is the fallback.</summary>
    public IReadOnlyList<string> SpriteFrames { get; init; } = Array.Empty<string>();

    /// <summary>Layered rig definition (rig.json) for packs whose
    /// idle/walk animation is part-based, or null.</summary>
    public string? RigPath { get; init; }

    /// <summary>Home theme id the game shell renders for this
    /// character (v0.2.0). Data only: the shell draws the themed
    /// home, Core owns which theme belongs to which character.
    /// Every character has a distinct home that tells its story,
    /// not a recolor of one room.</summary>
    public string HomeThemeId { get; init; } = "";

    /// <summary>Localization key of the home's display name.</summary>
    public string HomeNameKey { get; init; } = "";

    /// <summary>Localization keys of ambient home activities
    /// (reading, napping by the throne, charging...). Presentation
    /// flavor only: ambient activity never changes needs/economy,
    /// so shells may animate it without asking Core.</summary>
    public IReadOnlyList<string> AmbientActivityKeys { get; init; } =
        Array.Empty<string>();

    /// <summary>Display name for the pet state in the given language.</summary>
    public string DefaultName(string language) =>
        language == "en" ? DefaultNameEn : DefaultNameFa;
}

/// <summary>
/// Registry of built-in character packs and the switching rule.
/// Switching preserves stats, XP, level, evolution, location and
/// history exactly. Each pack carries its own abilities, behavior
/// traits, ethics/decision flavor and penalty flavor as data; future
/// characters get distinct ones, not reskins. An unknown id never
/// crashes or wipes anything — it falls back to the default character.
/// </summary>
public static class CharacterRegistry
{
    public const string DefaultId = "pixel";

    public static IReadOnlyList<CharacterDefinition> All { get; } = new[]
    {
        new CharacterDefinition(
            Id: "pixel",
            Kind: CharacterKind.Animal,
            NameKey: "character.pixel.name",
            DescriptionKey: "character.pixel.description",
            PersonalityKey: "character.pixel.personality",
            Palette: new CharacterPalette("#58C94C", "#DFF5C8", "#FF8FA3", "#1E3A24"),
            EvolutionStageNameKeys: StageKeys("pixel"),
            DefaultNameFa: "پیکسل",
            DefaultNameEn: "Pixel",
            Abilities: new[] { new CharacterAbility("sprout-growth", "character.pixel.ability.sprout-growth.name", "character.pixel.ability.sprout-growth.description"), new CharacterAbility("paw-typing", "character.pixel.ability.paw-typing.name", "character.pixel.ability.paw-typing.description") },
            BehaviorTraitKeys: new[] { "character.pixel.trait.1", "character.pixel.trait.2", "character.pixel.trait.3" },
            EthicsKey: "character.pixel.ethics",
            PenaltyFlavorKey: "character.pixel.penalty",
            MischiefFlavorKey: "character.pixel.mischief",
            SpeechFlavorKey: "character.pixel.speech")
        {
            SpriteFrames = SpritePack("pixel"),
            RigPath = "assets/characters/pixel/rig.json",
            HomeThemeId = "sprout-garden",
            HomeNameKey = "home.pixel.name",
            AmbientActivityKeys = new[]
            {
                "ambient.pixel.sun", "ambient.pixel.basket",
                "ambient.pixel.flowers",
            },
        },
        new CharacterDefinition(
            Id: "lux",
            Kind: CharacterKind.NonAnimal,
            NameKey: "character.lux.name",
            DescriptionKey: "character.lux.description",
            PersonalityKey: "character.lux.personality",
            Palette: new CharacterPalette("#5B2EA6", "#F7F2E7", "#17BEBB", "#241243"),
            EvolutionStageNameKeys: StageKeys("lux"),
            DefaultNameFa: "لوکس",
            DefaultNameEn: "Lux",
            Abilities: new[] { new CharacterAbility("lantern-glow", "character.lux.ability.lantern-glow.name", "character.lux.ability.lantern-glow.description"), new CharacterAbility("magic-sparkles", "character.lux.ability.magic-sparkles.name", "character.lux.ability.magic-sparkles.description"), new CharacterAbility("hat-magic", "character.lux.ability.hat-magic.name", "character.lux.ability.hat-magic.description"), new CharacterAbility("sovereign-lock", "character.lux.ability.sovereign-lock.name", "character.lux.ability.sovereign-lock.description"), new CharacterAbility("star-core", "character.lux.ability.star-core.name", "character.lux.ability.star-core.description") },
            BehaviorTraitKeys: new[] { "character.lux.trait.1", "character.lux.trait.2", "character.lux.trait.3" },
            EthicsKey: "character.lux.ethics",
            PenaltyFlavorKey: "character.lux.penalty",
            MischiefFlavorKey: "character.lux.mischief",
            SpeechFlavorKey: "character.lux.speech")
        {
            SpriteFrames = new[]
            {
                "assets/characters/lux/idle.png", "assets/characters/lux/walk1.png",
                "assets/characters/lux/walk2.png", "assets/characters/lux/work.png",
                "assets/characters/lux/sleep.png", "assets/characters/lux/happy.png",
                "assets/characters/lux/hungry.png", "assets/characters/lux/sick.png",
                "assets/characters/lux/critical.png", "assets/characters/lux/dead.png",
                "assets/characters/lux/mischief.png", "assets/characters/lux/lock.png",
                "assets/characters/lux/whistle-run.png", "assets/characters/lux/back.png",
            },
            RigPath = "assets/characters/lux/rig.json",
            HomeThemeId = "star-mage-hideout",
            HomeNameKey = "home.lux.name",
            AmbientActivityKeys = new[]
            {
                "ambient.lux.reading", "ambient.lux.throne",
                "ambient.lux.skull", "ambient.lux.potion",
            },
        },
        new CharacterDefinition(
            Id: "bolt",
            Kind: CharacterKind.NonAnimal,
            NameKey: "character.bolt.name",
            DescriptionKey: "character.bolt.description",
            PersonalityKey: "character.bolt.personality",
            Palette: new CharacterPalette("#3E7CB1", "#E8F1F8", "#FFC53D", "#16324A"),
            EvolutionStageNameKeys: StageKeys("bolt"),
            DefaultNameFa: "بولت",
            DefaultNameEn: "Bolt",
            Abilities: new[] { new CharacterAbility("chest-light", "character.bolt.ability.chest-light.name", "character.bolt.ability.chest-light.description"), new CharacterAbility("pixel-face", "character.bolt.ability.pixel-face.name", "character.bolt.ability.pixel-face.description") },
            BehaviorTraitKeys: new[] { "character.bolt.trait.1", "character.bolt.trait.2", "character.bolt.trait.3" },
            EthicsKey: "character.bolt.ethics",
            PenaltyFlavorKey: "character.bolt.penalty",
            MischiefFlavorKey: "character.bolt.mischief",
            SpeechFlavorKey: "character.bolt.speech")
        {
            SpriteFrames = SpritePack("bolt"),
            RigPath = "assets/characters/bolt/rig.json",
            HomeThemeId = "tech-station",
            HomeNameKey = "home.bolt.name",
            AmbientActivityKeys = new[]
            {
                "ambient.bolt.charge", "ambient.bolt.screen",
                "ambient.bolt.robot",
            },
        },
        new CharacterDefinition(
            Id: "ember",
            Kind: CharacterKind.Animal,
            NameKey: "character.ember.name",
            DescriptionKey: "character.ember.description",
            PersonalityKey: "character.ember.personality",
            Palette: new CharacterPalette("#E8732A", "#FFF3E4", "#7A3B14", "#3D2110"),
            EvolutionStageNameKeys: StageKeys("ember"),
            DefaultNameFa: "اخگر",
            DefaultNameEn: "Ember",
            Abilities: new[] { new CharacterAbility("tail-wag", "character.ember.ability.tail-wag.name", "character.ember.ability.tail-wag.description"), new CharacterAbility("stale-nose", "character.ember.ability.stale-nose.name", "character.ember.ability.stale-nose.description") },
            BehaviorTraitKeys: new[] { "character.ember.trait.1", "character.ember.trait.2", "character.ember.trait.3" },
            EthicsKey: "character.ember.ethics",
            PenaltyFlavorKey: "character.ember.penalty",
            MischiefFlavorKey: "character.ember.mischief",
            SpeechFlavorKey: "character.ember.speech")
        {
            SpriteFrames = SpritePack("ember"),
            RigPath = "assets/characters/ember/rig.json",
            HomeThemeId = "forest-cabin",
            HomeNameKey = "home.ember.name",
            AmbientActivityKeys = new[]
            {
                "ambient.ember.bed", "ambient.ember.food",
                "ambient.ember.window",
            },
        },
    };

    /// <summary>Painted pose frames of the v0.3.0 sprite packs
    /// (Pixel/Bolt/Ember): same pose contract as Lux, cut from each
    /// character's original 4x3 pose sheet.</summary>
    private static string[] SpritePack(string id) => new[]
    {
        "idle", "walk", "work", "sleep", "happy", "hungry", "sick",
        "critical", "dead", "mischief", "lock", "back",
    }.Select(pose => $"assets/characters/{id}/{pose}.png").ToArray();

    private static string[] StageKeys(string id) => new[]
    {
        $"character.{id}.stage.egg",
        $"character.{id}.stage.baby",
        $"character.{id}.stage.teen",
        $"character.{id}.stage.adult",
        $"character.{id}.stage.legend",
    };

    public static bool IsKnown(string? id) =>
        id is not null && All.Any(c =>
            string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>Definition for an id, or the default character when the
    /// id is unknown/missing (old state files, future packs, typos).</summary>
    public static CharacterDefinition Find(string? id) =>
        All.FirstOrDefault(c =>
            string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase))
        ?? All[0];

    /// <summary>The character currently selected in the state, with the
    /// unknown-id fallback applied (without mutating the state).</summary>
    public static CharacterDefinition Selected(PetState state) =>
        Find(state.CharacterId);

    /// <summary>
    /// Switches the selected character. Returns false and changes
    /// nothing for an unknown id. On success only CharacterId and the
    /// display Name change; every stat/history field is preserved.
    /// </summary>
    public static bool TrySwitch(
        PetState state, string? id, string language,
        out CharacterDefinition definition)
    {
        definition = Selected(state);
        if (!IsKnown(id)) return false;
        definition = Find(id);
        state.CharacterId = definition.Id;
        state.Name = definition.DefaultName(language);
        state.CharacterChosen = true;
        return true;
    }
}
