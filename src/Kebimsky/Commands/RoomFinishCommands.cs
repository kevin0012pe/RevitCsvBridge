using System;
using System.IO;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Kebimsky.Rooms;
using Microsoft.Win32;

namespace Kebimsky.Commands;

internal static class RoomFinishCommandUi
{
    internal static Result Execute(
        ExternalCommandData commandData,
        ref string message,
        string title,
        string reportSuffix,
        Func<Document, string, string, RoomFinishRunResult> create)
    {
        var document = commandData.Application.ActiveUIDocument?.Document;
        if (document == null || document.IsFamilyDocument || document.IsLinked || document.IsReadOnly || document.IsModifiable)
        {
            TaskDialog.Show("Kebimsky", "Abre un proyecto editable y termina cualquier operación de edición antes de usar esta herramienta.");
            return Result.Cancelled;
        }

        var dialog = new OpenFileDialog
        {
            Title = title,
            Filter = "CSV (*.csv)|*.csv|Todos los archivos (*.*)|*.*",
            CheckFileExists = true
        };
        if (dialog.ShowDialog() != true) return Result.Cancelled;

        try
        {
            var result = create(document, dialog.FileName, ReportPath(dialog.FileName, reportSuffix));
            TaskDialog.Show(title, string.IsNullOrWhiteSpace(result.Summary) ? "La operación terminó sin resumen." : result.Summary);
            return result.Completed ? Result.Succeeded : Result.Cancelled;
        }
        catch (Exception error)
        {
            Kebimsky.Diagnostics.Write(title, error);
            message = error.Message;
            return Result.Failed;
        }
    }

    private static string ReportPath(string csvPath, string suffix)
    {
        var directory = Path.GetDirectoryName(csvPath) ?? "";
        var path = Path.Combine(directory, Path.GetFileNameWithoutExtension(csvPath) + suffix);
        if (string.Equals(Path.GetFullPath(path), Path.GetFullPath(csvPath), StringComparison.OrdinalIgnoreCase))
            path = Path.Combine(directory, Path.GetFileNameWithoutExtension(csvPath) + ".reporte" + suffix);
        return path;
    }
}

[Transaction(TransactionMode.Manual)]
public sealed class CreateFloorsFromRoomsCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements) =>
        RoomFinishCommandUi.Execute(commandData, ref message, "Kebimsky · Pisos desde rooms", "-pisos-reporte.csv", RoomFloorCreator.Create);
}

[Transaction(TransactionMode.Manual)]
public sealed class CreateCeilingsFromRoomsCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements) =>
        RoomFinishCommandUi.Execute(commandData, ref message, "Kebimsky · Falso cielo raso desde rooms", "-cielos-reporte.csv", RoomCeilingCreator.Create);
}
