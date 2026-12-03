using System;
using System.Windows;
using System.Windows.Interop;
using Autodesk.Revit.DB.Events;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;
using Kebimsky.Services;
using Kebimsky.Views;

namespace Kebimsky.Commands;

/// <summary>Owns the modeless element tools and their Revit event subscriptions.</summary>
internal static class ElementToolsController
{
    private static readonly ToolWindow TypeChange = new(
        session => new TypeChangeWindow(session), "Cambiar familia y tipo", usesActiveView: false);
    private static readonly ToolWindow TagCleanup = new(
        session => new RoomTagCleanupWindow(session), "Limpiar etiquetas", usesActiveView: true);
    // Not bound to one view: the move always uses whichever view is active when «Mover» is pressed.
    private static readonly ToolWindow Move = new(
        session => new MoveElementsWindow(session), "Mover elementos", usesActiveView: false, eventName: "Kebimsky · Mover elementos");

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
        TypeChange.Close();
        TagCleanup.Close();
        Move.Close();
    }

    internal static Result OpenTypeChange(ExternalCommandData commandData, ref string message) =>
        TypeChange.Open(commandData, ref message);

    internal static Result OpenTagCleanup(ExternalCommandData commandData, ref string message) =>
        TagCleanup.Open(commandData, ref message);

    internal static Result OpenMove(ExternalCommandData commandData, ref string message) =>
        Move.Open(commandData, ref message);

    private static void ViewActivated(object? sender, ViewActivatedEventArgs args) => RefreshContext();
    private static void DocumentClosed(object? sender, DocumentClosedEventArgs args) => RefreshContext();

    private static void RefreshContext()
    {
        TypeChange.Session?.RefreshContext();
        TagCleanup.Session?.RefreshContext();
        Move.Session?.RefreshContext();
    }

    private static void DocumentChanged(object? sender, DocumentChangedEventArgs args)
    {
        var document = args.GetDocument();
        TypeChange.Session?.ModelChanged(document);
        TagCleanup.Session?.ModelChanged(document);
        Move.Session?.ModelChanged(document);
    }

    private sealed class ToolWindow
    {
        private readonly Func<ElementToolsSession, Window> _create;
        private readonly string _name;
        private readonly bool _usesActiveView;
        private readonly string? _eventName;
        private Window? _window;
        public ElementToolsSession? Session { get; private set; }

        public ToolWindow(Func<ElementToolsSession, Window> create, string name, bool usesActiveView, string? eventName = null)
        {
            _eventName = eventName;
            _create = create;
            _name = name;
            _usesActiveView = usesActiveView;
        }

        public Result Open(ExternalCommandData commandData, ref string message)
        {
            try
            {
                if (_window != null)
                {
                    Session?.RefreshContext();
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
                var session = new ElementToolsSession(application, _usesActiveView, _eventName);
                Session = session;
                var window = _create(session);
                _window = window;
                window.Closed += (_, _) =>
                {
                    session.Dispose();
                    if (ReferenceEquals(_window, window))
                    {
                        _window = null;
                        Session = null;
                    }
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
                Close();
                Diagnostics.Write("Abrir " + _name, error);
                message = error.Message;
                return Result.Failed;
            }
        }

        public void Close()
        {
            if (_window is TypeChangeWindow typeChange) typeChange.CloseForShutdown();
            else _window?.Close();
            Session?.Dispose();
            _window = null;
            Session = null;
        }
    }
}
