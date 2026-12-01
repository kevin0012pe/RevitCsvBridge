using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Events;
using Autodesk.Revit.UI;
using Nice3point.Revit.Toolkit.External;
using Kebimsky.ViewModels;
using Kebimsky.Views;
using Kebimsky.Services;
using System.Windows;
using System.Windows.Interop;

namespace Kebimsky.Commands;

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
#if REVIT2025
            CsvToolWindow.Open(UiApplication);
#else
            CsvToolWindow.Open(Application);
#endif
        }
        catch (Exception error)
        {
            Diagnostics.Write("Error al abrir la herramienta", error);
            throw;
        }
    }
}

/// <summary>Owns the single modeless Parámetros CSV window and closes it with its document or with Revit.</summary>
internal static class CsvToolWindow
{
    private static RevitCsvBridgeView? _window;
    private static RevitGatewayDispatcher? _dispatcher;
    private static Document? _document;

    internal static void Initialize(UIControlledApplication application) =>
        application.ControlledApplication.DocumentClosing += DocumentClosing;

    internal static void Shutdown(UIControlledApplication application)
    {
        application.ControlledApplication.DocumentClosing -= DocumentClosing;
        Close();
    }

    internal static void Open(UIApplication application)
    {
        if (_window != null)
        {
            if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
            _window.Activate();
            var active = application.ActiveUIDocument?.Document;
            if (active != null && _document != null && _document.IsValidObject && !active.Equals(_document))
                TaskDialog.Show("Kebimsky", "Parámetros CSV ya está abierto para «" + _document.Title +
                    "». Ciérrelo para usar la herramienta con «" + active.Title + "».");
            return;
        }
        if (application.ActiveUIDocument == null)
        {
            TaskDialog.Show("Kebimsky", "Abra un proyecto guardado antes de usar la herramienta.");
            return;
        }
        var document = application.ActiveUIDocument.Document;
        if (document.IsFamilyDocument || document.IsLinked || document.IsReadOnly)
        {
            TaskDialog.Show("Kebimsky", "Use un proyecto editable del modelo activo, fuera del editor de familias.");
            return;
        }
        // The service and the ExternalEvent are created here, on the Revit API thread; later model work runs through the event.
        var dispatcher = new RevitGatewayDispatcher();
        var viewModel = new RevitCsvBridgeViewModel(new RevitModelService(document), dispatcher: dispatcher);
        var view = new RevitCsvBridgeView(viewModel) { Title = "Kebimsky · Parámetros CSV — " + document.Title };
        new WindowInteropHelper(view).Owner = application.MainWindowHandle;
        view.Width = Math.Min(view.Width, SystemParameters.WorkArea.Width - 40);
        view.Height = Math.Min(view.Height, SystemParameters.WorkArea.Height - 40);
        view.Closed += (_, _) =>
        {
            dispatcher.Dispose();
            if (!ReferenceEquals(_window, view)) return;
            _window = null; _dispatcher = null; _document = null;
        };
        _window = view; _dispatcher = dispatcher; _document = document;
        // Modeless: Revit stays usable while the window is open.
        view.Show();
    }

    internal static void Close()
    {
        _window?.Close();
        _dispatcher?.Dispose();
        _window = null; _dispatcher = null; _document = null;
    }

    private static void DocumentClosing(object? sender, DocumentClosingEventArgs args)
    {
        if (_document != null && (!_document.IsValidObject || args.Document.Equals(_document))) Close();
    }
}
