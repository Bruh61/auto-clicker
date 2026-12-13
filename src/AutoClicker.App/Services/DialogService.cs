using System.Windows;
using AutoClicker.App.Views;
using Microsoft.Win32;

namespace AutoClicker.App.Services;

public sealed class DialogService
{
    public bool Confirm(string title, string message, string confirmText, bool danger = false)
    {
        var dialog = new MessageDialog(title, message, confirmText, showCancel: true, danger) { Owner = OwnerWindow() };
        return dialog.ShowDialog() == true;
    }

    public void ShowError(string title, string message)
    {
        var dialog = new MessageDialog(title, message, "OK", showCancel: false, danger: true) { Owner = OwnerWindow() };
        dialog.ShowDialog();
    }

    public string? OpenFile(string filter)
    {
        var dialog = new OpenFileDialog { Filter = filter, CheckFileExists = true };
        return dialog.ShowDialog(OwnerWindow()) == true ? dialog.FileName : null;
    }

    public string? SaveFile(string filter, string fileName)
    {
        var dialog = new SaveFileDialog { Filter = filter, FileName = fileName, OverwritePrompt = true };
        return dialog.ShowDialog(OwnerWindow()) == true ? dialog.FileName : null;
    }

    private static Window? OwnerWindow()
    {
        var main = Application.Current?.MainWindow;
        return main is { IsVisible: true } ? main : null;
    }
}
