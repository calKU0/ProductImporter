using System.Diagnostics;
using ProductImporter.Core.Spreadsheet;
using Microsoft.Win32;
using Wpf.Ui;
using Wpf.Ui.Controls;

namespace ProductImporter.App.Services;

public sealed class UserDialogs : IUserDialogs
{
    private const string TemplateFilter = "Mapping template (*.json)|*.json|All files (*.*)|*.*";
    private readonly ISnackbarService _snackbar;

    public UserDialogs(ISnackbarService snackbar)
    {
        _snackbar = snackbar;
    }

    public string? OpenSpreadsheet()
    {
        var dialog = new OpenFileDialog { Title = "Select a data file", Filter = SpreadsheetReader.FileDialogFilter };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    public string? OpenTemplate()
    {
        var dialog = new OpenFileDialog { Title = "Load mapping template", Filter = TemplateFilter };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    public string? SaveTemplate(string suggestedName)
    {
        var dialog = new SaveFileDialog { Title = "Save mapping template", Filter = TemplateFilter, FileName = suggestedName, DefaultExt = ".json" };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    public string? SaveReport(string suggestedName)
    {
        var dialog = new SaveFileDialog { Title = "Save report", Filter = "Excel workbook (*.xlsx)|*.xlsx", FileName = suggestedName, DefaultExt = ".xlsx" };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    public Task ShowErrorAsync(string title, string message) => ShowAsync(title, message);

    public Task ShowInfoAsync(string title, string message) => ShowAsync(title, message);

    public async Task<bool> ConfirmAsync(string title, string message, string confirmText = "Yes", string cancelText = "Cancel")
    {
        var box = new Wpf.Ui.Controls.MessageBox
        {
            Title = title,
            Content = message,
            PrimaryButtonText = confirmText,
            CloseButtonText = cancelText,
            Owner = System.Windows.Application.Current?.MainWindow,
        };

        return await box.ShowDialogAsync() == Wpf.Ui.Controls.MessageBoxResult.Primary;
    }

    public async Task<DialogChoice> AskAsync(string title, string message, string primaryText, string secondaryText, string cancelText = "Cancel")
    {
        var box = new Wpf.Ui.Controls.MessageBox
        {
            Title = title,
            Content = message,
            PrimaryButtonText = primaryText,
            SecondaryButtonText = secondaryText,
            IsSecondaryButtonEnabled = true,
            CloseButtonText = cancelText,
            Owner = System.Windows.Application.Current?.MainWindow,
        };

        return await box.ShowDialogAsync() switch
        {
            Wpf.Ui.Controls.MessageBoxResult.Primary => DialogChoice.Primary,
            Wpf.Ui.Controls.MessageBoxResult.Secondary => DialogChoice.Secondary,
            _ => DialogChoice.Cancel,
        };
    }

    public void Notify(string title, string message, NotificationKind kind = NotificationKind.Info)
    {
        (ControlAppearance appearance, SymbolRegular symbol) = kind switch
        {
            NotificationKind.Success => (ControlAppearance.Success, SymbolRegular.CheckmarkCircle24),
            NotificationKind.Warning => (ControlAppearance.Caution, SymbolRegular.Warning24),
            NotificationKind.Error => (ControlAppearance.Danger, SymbolRegular.ErrorCircle24),
            _ => (ControlAppearance.Info, SymbolRegular.Info24),
        };

        _snackbar.Show(title, message, appearance, new SymbolIcon(symbol), TimeSpan.FromSeconds(5));
    }

    public void OpenFile(string path) => Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();

    private static async Task ShowAsync(string title, string message)
    {
        var box = new Wpf.Ui.Controls.MessageBox
        {
            Title = title,
            Content = new System.Windows.Controls.TextBox
            {
                Text = message,
                IsReadOnly = true,
                TextWrapping = System.Windows.TextWrapping.Wrap,
                BorderThickness = new System.Windows.Thickness(0),
                Background = System.Windows.Media.Brushes.Transparent,
                MaxHeight = 400,
                VerticalScrollBarVisibility = System.Windows.Controls.ScrollBarVisibility.Auto,
            },
            CloseButtonText = "OK",
            Owner = System.Windows.Application.Current?.MainWindow,
        };

        await box.ShowDialogAsync();
    }
}
