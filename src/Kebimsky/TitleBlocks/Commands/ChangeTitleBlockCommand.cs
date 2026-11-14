using Kebimsky.Services;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Interop;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using Kebimsky.TitleBlocks.Services;
using Kebimsky.TitleBlocks.ViewModels;
using Kebimsky.TitleBlocks.Views;
using Nice3point.Revit.Toolkit.External;
using RevitResult = Autodesk.Revit.UI.Result;

namespace Kebimsky.TitleBlocks.Commands;

[Transaction(TransactionMode.Manual)]
[Regeneration(RegenerationOption.Manual)]
public sealed class ChangeTitleBlockCommand : ExternalCommand
{
    public override void Execute()
    {
        string? backupPath = null;
        try
        {
            #if REVIT2025
            var uiApplication = base.UiApplication;
#else
            var uiApplication = base.Application;
#endif
            var uiDocument = uiApplication.ActiveUIDocument;
            var document = uiDocument?.Document;
            if (document is null || document.IsFamilyDocument || document.IsReadOnly || document.IsModifiable)
            {
                ShowMessage("Abre un proyecto editable de Revit y un plano con un membrete.");
                Result = RevitResult.Cancelled;
                return;
            }

            var source = SelectTitleBlock(uiDocument!, document);
            var service = new TransferService();
            var snapshot = service.Capture(document, source);
            var options = new FilteredElementCollector(document)
                .OfCategory(BuiltInCategory.OST_TitleBlocks)
                .OfClass(typeof(FamilySymbol))
                .Cast<FamilySymbol>()
                .Where(symbol => ElementIds.GetValue(symbol.Id) != snapshot.SourceTypeId)
                .Select(symbol => new TargetOption(ElementIds.GetValue(symbol.Id), symbol.FamilyName, symbol.Name))
                .ToList();
            if (options.Count == 0)
            {
                ShowMessage("No hay otro tipo de cuadro de rotulación cargado.",
                    "Carga la familia destino en el proyecto y vuelve a ejecutar el botón.");
                Result = RevitResult.Cancelled;
                return;
            }

            var viewModel = new TargetPickerViewModel(snapshot, options);
            var window = new TargetPickerWindow(viewModel);
            new WindowInteropHelper(window) { Owner = uiApplication.MainWindowHandle };
            if (window.ShowDialog() != true || viewModel.SelectedTarget is null)
            {
                Result = RevitResult.Cancelled;
                return;
            }

            var target = viewModel.SelectedTarget;
            try
            {
                backupPath = new BackupService().Save(snapshot, target.TypeId, target.Family, target.Type);
            }
            catch (Exception error)
            {
                ShowMessage("No se pudo crear el respaldo. El cambio no se inició.", error.Message);
                Result = RevitResult.Cancelled;
                return;
            }

            var result = service.Transfer(document, snapshot.SourceId, target.TypeId, snapshot);
            var counts = result.Counts;
            var conjunto = counts.TryGetValue("Conjunto", out var groupCount) ? groupCount : 0;
            var datos = counts.TryGetValue("Datos", out var dataCount) ? dataCount : 0;
            ShowMessage("Membrete cambiado y valores verificados.",
                $"Conjunto: {conjunto}/{conjunto} conservados\n" +
                $"Datos: {datos}/{datos} conservados\n" +
                $"Total: {result.Total}\n\n" +
                "Puedes deshacer la operación con un solo Deshacer de Revit.",
                $"Respaldo:\n{backupPath}");
            Result = RevitResult.Succeeded;
        }
        catch (Autodesk.Revit.Exceptions.OperationCanceledException)
        {
            Result = RevitResult.Cancelled;
        }
        catch (TransferException error)
        {
            ShowMessage("No se completó el cambio de membrete.", error.Message,
                backupPath is null ? null : $"Respaldo:\n{backupPath}");
            Result = RevitResult.Cancelled;
        }
        catch (Exception error)
        {
            ShowMessage("No se pudo completar la operación.", error.Message,
                backupPath is null ? null : $"Respaldo:\n{backupPath}");
            Result = RevitResult.Cancelled;
        }
    }

    private static FamilyInstance SelectTitleBlock(UIDocument uiDocument, Document document)
    {
        var selected = uiDocument.Selection.GetElementIds().ToList();
        if (selected.Count > 1)
            throw new TransferException("Selecciona un solo cuadro de rotulación.");
        Element? element;
        if (selected.Count == 1)
        {
            element = document.GetElement(selected[0]);
        }
        else
        {
            var reference = uiDocument.Selection.PickObject(ObjectType.Element,
                new TitleBlockSelectionFilter(), "Selecciona el cuadro de rotulación que quieres cambiar.");
            element = document.GetElement(reference.ElementId);
        }

        if (!TransferService.IsTitleBlock(element!))
            throw new TransferException("El elemento seleccionado no es un cuadro de rotulación.");
        return (FamilyInstance)element!;
    }

    private static void ShowMessage(string title, string? content = null, string? details = null)
    {
        var dialog = new TaskDialog("Kebimsky · Cambiar membrete")
        {
            MainInstruction = title,
            MainContent = content ?? string.Empty,
            ExpandedContent = details ?? string.Empty,
            CommonButtons = TaskDialogCommonButtons.Close
        };
        dialog.Show();
    }

    private sealed class TitleBlockSelectionFilter : ISelectionFilter
    {
        public bool AllowElement(Element element) => TransferService.IsTitleBlock(element);
        public bool AllowReference(Reference reference, XYZ position) => false;
    }
}
