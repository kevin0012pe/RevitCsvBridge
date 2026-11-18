using System;
using System.Windows;
using System.Windows.Interop;
using Autodesk.Revit.DB.Events;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;
using Kebimsky.Services;
using Kebimsky.Views;

namespace Kebimsky.Commands;

/// <summary>Owns the single modeless window; event subscriptions live in Revit's application context.</summary>
internal static class TypeChangeController
{
    private static TypeChangeWindow? _window;
    private static TypeChangeSession? _session;

    internal static void Initialize(UIControlledApplication application)
    {
        application.ViewActivated += ViewActivated;
        application.ControlledApplication.DocumentChanged += DocumentChanged;
        application.ControlledApplication.DocumentClosed += DocumentClosed;
    }

    internal static void Shutdown(UIControlledApplication application)
    {
        application.ViewActivated -= ViewActivated;
        application.ControlledApplication.DocumentChanged -= DocumentChanged;
        application.ControlledApplication.DocumentClosed -= DocumentClosed;
        _window?.CloseForShutdown();
        _session?.Dispose();
        _window = null;
        _session = null;
    }

    internal static Result Open(ExternalCommandData commandData, ref string message)
    {
        try
        {
            if (_window != null)
            {
                _session?.RefreshContext();
                if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
                _window.Show();
                _window.Activate();
                return Result.Succeeded;
            }
            var application = commandData.Application;
            var document = application.ActiveUIDocument?.Document;
            if (document == null || document.IsFamilyDocument || document.IsLinked || document.IsReadOnly || document.IsModifiable)
            {
                TaskDialog.Show("Kebimsky", "Abre un proyecto editable y termina cualquier operación de edición antes de usar esta herramienta.");
                return Result.Cancelled;
            }
            var session = new TypeChangeSession(application);
            TypeChangeWindow window;
            try { window = new TypeChangeWindow(session); }
            catch { session.Dispose(); throw; }
            _session = session;
            _window = window;
            window.Closed += (_, _) =>
            {
                session.Dispose();
                if (ReferenceEquals(_window, window)) { _window = null; _session = null; }
            };
            new WindowInteropHelper(window).Owner = application.MainWindowHandle;
            var workArea = SystemParameters.WorkArea;
            window.MinWidth = Math.Min(window.MinWidth, Math.Max(400, workArea.Width - 40));
            window.MinHeight = Math.Min(window.MinHeight, Math.Max(300, workArea.Height - 40));
            window.Width = Math.Min(window.Width, workArea.Width - 40);
            window.Height = Math.Min(window.Height, workArea.Height - 40);
            window.Show();
            return Result.Succeeded;
        }
        catch (Exception error)
        {
            _window?.Close();
            _session?.Dispose();
            _window = null;
            _session = null;
            Diagnostics.Write("Abrir cambio de familia y tipo", error);
            message = error.Message;
            return Result.Failed;
        }
    }

    private static void ViewActivated(object? sender, ViewActivatedEventArgs args) => _session?.RefreshContext();
    private static void DocumentClosed(object? sender, DocumentClosedEventArgs args) => _session?.RefreshContext();
    private static void DocumentChanged(object? sender, DocumentChangedEventArgs args) => _session?.ModelChanged(args.GetDocument());
}
