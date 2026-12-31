using System.Windows;
using LifePet.App.ViewModels;
using LifePet.Core;

namespace LifePet.App.Views;

/// <summary>View only; all behaviour is in LockOverlayViewModel.
/// The sovereign art is the real CharacterArt Lux (lock pose + seal),
/// built once when the overlay opens.</summary>
public partial class LockOverlayWindow : Window
{
    public LockOverlayWindow()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            if (DataContext is LockOverlayViewModel vm && vm.IsSovereignLock)
                SovereignArtHost.Content = CharacterArt.Build(
                    vm.CharacterId, vm.Condition, PetVisualState.Sleepy,
                    eyeScaleY: 0.35, pawUp: false, sparkles: false,
                    lux: vm.LuxArt);
        };
    }
}
