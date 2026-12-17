using System.Windows.Controls;
using ProductImporter.App.ViewModels;

namespace ProductImporter.App.Views.Pages;

public partial class OemPage : Page
{
    public OemPage(OemViewModel viewModel)
    {
        InitializeComponent();
        ImportPage.Attach(this, viewModel);
    }
}
