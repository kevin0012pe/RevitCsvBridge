using System.Windows;
using Kebimsky.ViewModels;

namespace Kebimsky.Views;

/// <summary>
///     Represents the add-in window.
/// </summary>
public sealed partial class RevitCsvBridgeView
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="RevitCsvBridgeView" /> class.
    /// </summary>
    /// <param name="viewModel">The view model associated with the window.</param>
    public RevitCsvBridgeView(RevitCsvBridgeViewModel viewModel)
    {
        WpfWindowResources.Initialize(this, InitializeComponent, "views/revitcsvbridgeview.xaml");
        // Register these keys with the view model types from this assembly's load context.
        Resources.Add(new DataTemplateKey(typeof(GroupEditor)), Resources["GroupEditorTemplate"]);
        Resources.Add(new DataTemplateKey(typeof(ConditionEditor)), Resources["ConditionEditorTemplate"]);
        DataContext = viewModel;
        // The WPF load test builds the window without a view model.
        if (viewModel != null) viewModel.ExportPreviewRequested += (_, _) => ShowPreviewWindow(viewModel);
        Closed += (_, _) => _previewWindow?.Close();
    }

    private ExportPreviewWindow? _previewWindow;

    /// <summary>Opens the preview window once; later requests refresh and focus the same window.</summary>
    internal ExportPreviewWindow ShowPreviewWindow(RevitCsvBridgeViewModel viewModel)
    {
        if (_previewWindow != null)
        {
            if (_previewWindow.WindowState == WindowState.Minimized) _previewWindow.WindowState = WindowState.Normal;
            _previewWindow.Activate();
            return _previewWindow;
        }
        _previewWindow = new ExportPreviewWindow(viewModel);
        // Owner keeps the preview above the tool window; WPF only allows it once this window has been shown.
        if (IsVisible) _previewWindow.Owner = this;
        else _previewWindow.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        _previewWindow.Closed += (_, _) => _previewWindow = null;
        _previewWindow.Show();
        return _previewWindow;
    }
}
