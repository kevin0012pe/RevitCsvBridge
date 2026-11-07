using Autodesk.Revit.Attributes;
using Nice3point.Revit.Toolkit.External;
using RevitCsvBridge.ViewModels;
using RevitCsvBridge.Views;
using RevitCsvBridge.Services;
using System.Windows.Interop;

namespace RevitCsvBridge.Commands;

/// <summary>
///     Provides the Revit external command entry point.
/// </summary>
[UsedImplicitly]
[Transaction(TransactionMode.Manual)]
public class StartupCommand : ExternalCommand
{
    /// <inheritdoc />
    public override void Execute()
    {
        Diagnostics.Write("Abrir herramienta");
        try
        {
            OpenWindow();
        }
        catch (Exception error)
        {
            Diagnostics.Write("Error al abrir la herramienta", error);
            throw;
        }
    }

    private void OpenWindow()
    {
#if REVIT2025
        var uiApplication = UiApplication;
#else
        var uiApplication = Application;
#endif
        if (uiApplication.ActiveUIDocument == null)
        {
            Autodesk.Revit.UI.TaskDialog.Show("Revit CSV", "Abra un proyecto guardado antes de usar la herramienta.");
            return;
        }
        var document = uiApplication.ActiveUIDocument.Document;
        if (document.IsFamilyDocument || document.IsLinked || document.IsReadOnly)
        {
            Autodesk.Revit.UI.TaskDialog.Show("Revit CSV", "Use un proyecto editable del modelo activo, fuera del editor de familias.");
            return;
        }
        var viewModel = new RevitCsvBridgeViewModel(new RevitModelService(document));
        var view = new RevitCsvBridgeView(viewModel);
        new WindowInteropHelper(view).Owner = uiApplication.MainWindowHandle;
        view.Width = Math.Min(view.Width, System.Windows.SystemParameters.WorkArea.Width - 40);
        view.Height = Math.Min(view.Height, System.Windows.SystemParameters.WorkArea.Height - 40);
        view.ShowDialog();
    }
}
