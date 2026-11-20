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
    }
}
