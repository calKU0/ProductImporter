using System.Windows.Controls;
using ProductImporter.App.ViewModels;

namespace ProductImporter.App.Views.Pages;

public partial class AttributesPage : Page
{
    public AttributesPage(AttributesViewModel viewModel)
    {
        InitializeComponent();
        ImportPage.Attach(this, viewModel);
    }
}
