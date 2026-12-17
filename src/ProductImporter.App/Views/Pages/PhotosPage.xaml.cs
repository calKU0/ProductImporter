using System.Windows.Controls;
using ProductImporter.App.ViewModels;

namespace ProductImporter.App.Views.Pages;

public partial class PhotosPage : Page
{
    public PhotosPage(PhotosViewModel viewModel)
    {
        InitializeComponent();
        ImportPage.Attach(this, viewModel);
    }
}
