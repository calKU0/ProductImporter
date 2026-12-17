namespace ProductImporter.App.Services;

public enum DialogChoice
{
    Primary,
    Secondary,
    Cancel,
}

public enum NotificationKind
{
    Info,
    Success,
    Warning,
    Error,
}

/// <summary>Dialogs and notifications - an abstraction so view models do not depend on views.</summary>
public interface IUserDialogs
{
    string? OpenSpreadsheet();

    string? OpenTemplate();

    string? SaveTemplate(string suggestedName);

    string? SaveReport(string suggestedName);

    Task ShowErrorAsync(string title, string message);

    Task ShowInfoAsync(string title, string message);

    Task<bool> ConfirmAsync(string title, string message, string confirmText = "Yes", string cancelText = "Cancel");

    /// <summary>Question with three answers (e.g. Yes / No / Cancel).</summary>
    Task<DialogChoice> AskAsync(string title, string message, string primaryText, string secondaryText, string cancelText = "Cancel");

    void Notify(string title, string message, NotificationKind kind = NotificationKind.Info);

    void OpenFile(string path);
}
