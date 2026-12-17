using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using ProductImporter.App.ViewModels;
using ProductImporter.App.Views.Pages;
using Wpf.Ui;
using Wpf.Ui.Controls;

namespace ProductImporter.App.Views;

public partial class MainWindow : FluentWindow
{
    public MainWindow(MainWindowViewModel viewModel, IServiceProvider services, ISnackbarService snackbar)
    {
        ArgumentNullException.ThrowIfNull(snackbar);
        InitializeComponent();
        DataContext = viewModel;

        // pages (and their view models) are DI singletons - import state is kept when switching tabs
        RootNavigation.SetServiceProvider(services);
        snackbar.SetSnackbarPresenter(SnackbarPresenter);
        RootNavigation.Navigated += (_, _) => Dispatcher.BeginInvoke(DisablePageScrolling, DispatcherPriority.Loaded);
        Loaded += (_, _) =>
        {
            DisablePageScrolling();
            RootNavigation.Navigate(typeof(ProductCardsPage));
        };
    }

    /// <summary>
    /// NavigationView (WPF-UI) wraps the page in a scrollable container of unbounded height.
    /// The import grid then loses virtualization and creates rows for the whole file
    /// (at ~10k rows: freeze and OutOfMemory in a 32-bit process). Import pages scroll inside the grid,
    /// so the outer scrolling is disabled - the page gets exactly the window height.
    /// </summary>
    private void DisablePageScrolling()
    {
        foreach (DynamicScrollViewer scrollViewer in Descendants(RootNavigation).OfType<DynamicScrollViewer>())
        {
            scrollViewer.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
            scrollViewer.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        }
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (DependencyObject descendant in Descendants(child))
            {
                yield return descendant;
            }
        }
    }
}
