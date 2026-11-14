using System;
using System.Windows;
using System.Windows.Interop;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Kebimsky.Services;
using Kebimsky.Views;

namespace Kebimsky.Commands;

[Transaction(TransactionMode.Manual)]
public sealed class ChangeElementTypeCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements) =>
        ElementToolsCommand.Open(commandData, ref message, service => new TypeChangeWindow(service));
}

[Transaction(TransactionMode.Manual)]
public sealed class CleanRoomTagsCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements) =>
        ElementToolsCommand.Open(commandData, ref message, service => new RoomTagCleanupWindow(service));
}

internal static class ElementToolsCommand
{
    internal static Result Open(ExternalCommandData commandData, ref string message, Func<ElementToolsService, Window> createWindow)
    {
        try
        {
            var application = commandData.Application;
            var uiDocument = application.ActiveUIDocument;
            if (uiDocument == null || uiDocument.Document.IsFamilyDocument || uiDocument.Document.IsLinked ||
                uiDocument.Document.IsReadOnly || uiDocument.Document.IsModifiable)
            {
                TaskDialog.Show("Kebimsky", "Abre un proyecto editable y termina cualquier operación de edición antes de usar esta herramienta.");
                return Result.Cancelled;
            }
            var window = createWindow(new ElementToolsService(uiDocument));
            new WindowInteropHelper(window).Owner = application.MainWindowHandle;
            var workArea = SystemParameters.WorkArea;
            window.MinWidth = Math.Min(window.MinWidth, Math.Max(400, workArea.Width - 40));
            window.MinHeight = Math.Min(window.MinHeight, Math.Max(300, workArea.Height - 40));
            window.Width = Math.Min(window.Width, workArea.Width - 40);
            window.Height = Math.Min(window.Height, workArea.Height - 40);
            window.ShowDialog();
            return Result.Succeeded;
        }
        catch (Exception error)
        {
            Diagnostics.Write("Abrir herramientas de elementos", error);
            message = error.Message;
            return Result.Failed;
        }
    }
}
