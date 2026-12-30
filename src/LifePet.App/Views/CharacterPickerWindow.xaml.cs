using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LifePet.App.Services;
using LifePet.Core;

namespace LifePet.App.Views;

/// <summary>
/// First-run character picker (and later, from the menu): one card per
/// character pack showing its vector art, description, exclusive
/// abilities, behavior traits, ethics and penalty flavor — all from
/// Core definitions + localization keys, so a new pack appears here
/// automatically. Choosing calls back into the view model/service;
/// closing without choosing keeps the current character and counts as
/// the one-time answer.
/// </summary>
public partial class CharacterPickerWindow : Window
{
    private readonly ILocalizationService _loc;
    private readonly string _currentId;
    private readonly Action<string> _onChoose;
    private bool _chose;

    public CharacterPickerWindow(
        ILocalizationService loc, string currentId, Action<string> onChoose)
    {
        InitializeComponent();
        _loc = loc;
        _currentId = currentId;
        _onChoose = onChoose;
        FlowDirection = loc.FlowDirection;
        Title = loc.Format("picker.title");
        TitleText.Text = "🎭 " + loc.Format("picker.title");
        SubtitleText.Text = loc.Format("picker.subtitle");
        foreach (var character in CharacterRegistry.All)
            CardsPanel.Children.Add(BuildCard(character));
        Closed += (_, _) =>
        {
            // Asked once: closing the picker keeps the current
            // character as the answer instead of asking every launch.
            if (!_chose) _onChoose(_currentId);
        };
    }

    private Border BuildCard(CharacterDefinition character)
    {
        var isCurrent = character.Id == _currentId;
        var accent = (Color)ColorConverter.ConvertFromString(character.Palette.Accent);
        var stack = new StackPanel { Margin = new Thickness(16) };

        var art = CharacterArt.Build(
            character.Id, PetCondition.Happy, PetVisualState.Normal, 1, false);
        art.HorizontalAlignment = HorizontalAlignment.Center;
        art.RenderTransform = new ScaleTransform(0.82, 0.82);
        art.RenderTransformOrigin = new Point(0.5, 0.5);
        stack.Children.Add(new Border
        {
            Child = art,
            Height = 172,
            CornerRadius = new CornerRadius(14),
            Background = new LinearGradientBrush(
                Color.FromRgb(0x2A, 0x36, 0x55), Color.FromRgb(0x1B, 0x24, 0x3D),
                new Point(0, 0), new Point(0, 1)),
        });

        stack.Children.Add(Text(
            _loc.Format(character.NameKey), 24, FontWeights.Bold, Colors.White,
            center: true, top: 10));
        stack.Children.Add(Text(
            _loc.Format(character.Kind == CharacterKind.Animal
                ? "character.kind.animal"
                : "character.kind.nonAnimal"),
            13, FontWeights.Normal, Color.FromRgb(0x9F, 0xB4, 0xD8),
            center: true, top: 2));
        stack.Children.Add(Text(
            _loc.Format(character.DescriptionKey), 14, FontWeights.Normal,
            Color.FromRgb(0xE6, 0xEC, 0xF7), center: true, top: 8));
        stack.Children.Add(Text(
            _loc.Format(character.PersonalityKey), 13, FontWeights.Normal,
            Color.FromRgb(0xC7, 0xD2, 0xE8), center: true, top: 4));

        stack.Children.Add(SectionTitle(_loc.Format("picker.abilities")));
        foreach (var ability in character.Abilities)
        {
            stack.Children.Add(Text(
                $"✦ {_loc.Format(ability.NameKey)} — {_loc.Format(ability.DescriptionKey)}",
                13, FontWeights.Normal, Color.FromRgb(0xE6, 0xEC, 0xF7), top: 3));
        }

        stack.Children.Add(SectionTitle(_loc.Format("picker.traits")));
        stack.Children.Add(Text(
            string.Join(" · ", character.BehaviorTraitKeys.Select(k => _loc.Format(k))),
            13, FontWeights.Normal, Color.FromRgb(0xE6, 0xEC, 0xF7), top: 3));

        stack.Children.Add(SectionTitle(_loc.Format("picker.ethics")));
        stack.Children.Add(Text(
            _loc.Format(character.EthicsKey), 13, FontWeights.Normal,
            Color.FromRgb(0xC7, 0xD2, 0xE8), top: 3));
        stack.Children.Add(SectionTitle(_loc.Format("picker.penalty")));
        stack.Children.Add(Text(
            _loc.Format(character.PenaltyFlavorKey), 13, FontWeights.Normal,
            Color.FromRgb(0xC7, 0xD2, 0xE8), top: 3));

        var button = new Button
        {
            Content = isCurrent
                ? "✓ " + _loc.Format("picker.current")
                : _loc.Format("picker.choose", new Dictionary<string, string>
                {
                    ["name"] = _loc.Format(character.NameKey),
                }),
            FontSize = 16,
            FontWeight = FontWeights.Bold,
            Foreground = Brushes.White,
            Background = new SolidColorBrush(isCurrent
                ? Color.FromRgb(0x2E, 0x7D, 0x4F)
                : accent),
            BorderThickness = new Thickness(0),
            Padding = new Thickness(14, 9, 14, 9),
            Margin = new Thickness(0, 16, 0, 0),
            Cursor = System.Windows.Input.Cursors.Hand,
        };
        button.Click += (_, _) =>
        {
            _chose = true;
            _onChoose(character.Id);
            Close();
        };
        stack.Children.Add(button);

        return new Border
        {
            Child = stack,
            Width = 472,
            Margin = new Thickness(10),
            CornerRadius = new CornerRadius(20),
            Background = new SolidColorBrush(Color.FromRgb(0x1E, 0x28, 0x42)),
            BorderBrush = new SolidColorBrush(accent),
            BorderThickness = new Thickness(isCurrent ? 3 : 1.4),
        };
    }

    private TextBlock SectionTitle(string text) =>
        Text(text, 14, FontWeights.Bold, Color.FromRgb(0xFF, 0xD1, 0x66), top: 14);

    private static TextBlock Text(
        string text, double size, FontWeight weight, Color color,
        bool center = false, double top = 0) =>
        new()
        {
            Text = text,
            FontSize = size,
            FontWeight = weight,
            Foreground = new SolidColorBrush(color),
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = center ? TextAlignment.Center : TextAlignment.Left,
            Margin = new Thickness(0, top, 0, 0),
        };
}
