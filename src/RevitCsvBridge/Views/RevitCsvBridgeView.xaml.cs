using RevitCsvBridge.ViewModels;

namespace RevitCsvBridge.Views;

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
        DataContext = viewModel;
        InitializeComponent();
    }
}
