using System.Windows;
using Microsoft.Win32;

namespace LifePet.App.Services;

/// <summary>View concerns (folder picker, confirmations) behind an interface
/// so view models stay testable and code-behind stays empty of logic.</summary>
public interface IDialogService
{
    string? PickFolder();
    bool Confirm(string title, string text);
}

public sealed class DialogService : IDialogService
{
    public string? PickFolder()
    {
        var dialog = new OpenFolderDialog();
        return dialog.ShowDialog() == true ? dialog.FolderName : null;
    }

    public bool Confirm(string title, string text) =>
        MessageBox.Show(text, title, MessageBoxButton.YesNo, MessageBoxImage.Warning)
            == MessageBoxResult.Yes;
}
