using System.Windows;
using Microsoft.Win32;

namespace LifePet.App.Services;

/// <summary>View concerns (folder/file pickers, confirmations) behind an
/// interface so view models stay testable and code-behind stays empty of
/// logic.</summary>
public interface IDialogService
{
    string? PickFolder();

    /// <summary>File picker for an executable (e.g. the user's Godot).
    /// <paramref name="filter"/> is a Win32 filter string built by the
    /// caller from localized text.</summary>
    string? PickExecutable(string title, string filter);

    bool Confirm(string title, string text);

    /// <summary>Plain information/error box with an OK button.</summary>
    void ShowMessage(string title, string text);
}

public sealed class DialogService : IDialogService
{
    public string? PickFolder()
    {
        var dialog = new OpenFolderDialog();
        return dialog.ShowDialog() == true ? dialog.FolderName : null;
    }

    public string? PickExecutable(string title, string filter)
    {
        var dialog = new OpenFileDialog
        {
            Title = title,
            Filter = filter,
            CheckFileExists = true,
            Multiselect = false,
        };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    public bool Confirm(string title, string text) =>
        MessageBox.Show(text, title, MessageBoxButton.YesNo, MessageBoxImage.Warning)
            == MessageBoxResult.Yes;

    public void ShowMessage(string title, string text) =>
        MessageBox.Show(text, title, MessageBoxButton.OK, MessageBoxImage.Information);
}
