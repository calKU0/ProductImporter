using CommunityToolkit.Mvvm.ComponentModel;
using ProductImporter.App.ViewModels.Import;

namespace ProductImporter.App.ViewModels;

public sealed class MainWindowViewModel : ObservableObject
{
    public MainWindowViewModel(SessionInfo session)
    {
        Session = session;
    }

    public SessionInfo Session { get; }

    public string WindowTitle => $"Product Importer — {Session.Database}";

    public string OperatorDisplay => string.IsNullOrEmpty(Session.OperatorIdent) ? "unknown operator" : Session.OperatorIdent;

}
