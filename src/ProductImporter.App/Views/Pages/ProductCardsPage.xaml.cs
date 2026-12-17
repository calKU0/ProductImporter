using System.Windows.Controls;
using ProductImporter.App.ViewModels;

namespace ProductImporter.App.Views.Pages;

public partial class ProductCardsPage : Page
{
    public ProductCardsPage(ProductCardsViewModel viewModel)
    {
        InitializeComponent();
        ImportPage.Attach(this, viewModel);
    }
}
