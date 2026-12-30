using System.Windows;
using LifePet.App.ViewModels;

namespace LifePet.App.Views;

/// <summary>View only; all logic lives in SettingsViewModel.</summary>
public partial class SettingsWindow : Window
{
    public SettingsWindow(SettingsViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }
}
