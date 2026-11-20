using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Kebimsky.Services;
using Kebimsky.ViewModels;
using Kebimsky.Views;
using RevitCsvBridge.Core;
using System.Windows;
using System.Windows.Interop;

namespace Kebimsky.Commands;

[UsedImplicitly]
[Transaction(TransactionMode.Manual)]
public sealed class SelectElementsCommand : IExternalCommand
{
    private static (WeakReference<Document> Document, string ScopeView, SelectionConfiguration Configuration)? _reviewDraft;

    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        var uiApplication = commandData.Application;
        var uiDocument = uiApplication.ActiveUIDocument;
        if (uiDocument == null || uiDocument.Document.IsFamilyDocument)
        {
            TaskDialog.Show("Selector de elementos", "Abre un proyecto de Revit para seleccionar elementos.");
            return Result.Cancelled;
        }

        try
        {
            var draft = _reviewDraft;
            bool resuming = draft.HasValue && draft.Value.Document.TryGetTarget(out var original) &&
                original.IsValidObject && original.Equals(uiDocument.Document);
            var service = new RevitElementSelectorService(uiDocument, resuming ? draft!.Value.ScopeView : null);
            var viewModel = new ElementSelectorViewModel(service);
            if (resuming)
            {
                _reviewDraft = null;
                viewModel.RestoreReviewDraft(draft!.Value.Configuration);
            }
            while (true)
            {
                var window = new ElementSelectorView(viewModel);
                new WindowInteropHelper(window).Owner = uiApplication.MainWindowHandle;
                window.Width = Math.Min(window.Width, SystemParameters.WorkArea.Width - 24);
                window.Height = Math.Min(window.Height, SystemParameters.WorkArea.Height - 24);
                window.ShowDialog();
                if (!viewModel.HasRequestedExample) break;
                viewModel.CompleteExampleRequest();
            }

            if (viewModel.RequestedViewId is long viewId)
            {
                var draftConfiguration = viewModel.CaptureConfiguration();
                service.OpenView(viewId);
                _reviewDraft = (new WeakReference<Document>(uiDocument.Document), service.ScopeViewUniqueId, draftConfiguration);
            }
            return Result.Succeeded;
        }
        catch (Exception error)
        {
            Diagnostics.Write("Error al abrir el selector de elementos", error);
            message = error.Message;
            return Result.Failed;
        }
    }
}
