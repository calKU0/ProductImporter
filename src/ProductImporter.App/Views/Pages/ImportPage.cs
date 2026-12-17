using System.Windows.Controls;
using ProductImporter.App.ViewModels.Import;

namespace ProductImporter.App.Views.Pages;

/// <summary>Shared behavior of the import pages: DataContext = ViewModel, dictionaries loaded on first display.</summary>
internal static class ImportPage
{
    public static void Attach(Page page, ImportViewModelBase viewModel)
    {
        page.DataContext = viewModel;
        page.Loaded += async (_, _) => await viewModel.EnsureInitializedAsync();
    }
}
