using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Electrical;
using RevitCsvBridge.Core;

namespace Kebimsky.Services;

/// <summary>Shared rules for scopes built from views and sheets: a sheet brings its placed views.</summary>
internal static class SheetViewScope
{
    /// <summary>Views whose elements can be collected: no templates, placeholder sheets or schedules.</summary>
    public static bool IsCollectable(Document document, View view) =>
        !view.IsTemplate && view is not ViewSheet { IsPlaceholder: true } &&
        FilteredElementCollector.IsViewValidForElementIteration(document, view.Id);

    /// <summary>The view itself and, for a sheet, every view placed on it (dependent views and legends included).</summary>
    public static IEnumerable<ElementId> WithPlacedViews(View view)
    {
        yield return view.Id;
        if (view is ViewSheet sheet)
            foreach (var placed in sheet.GetAllPlacedViews()) yield return placed;
    }

    /// <summary>Views referred to by the current Revit selection: views, viewports and schedule instances.</summary>
    public static HashSet<ElementId> SelectedViews(Document document, IEnumerable<ElementId> selection)
    {
        var result = new HashSet<ElementId>();
        foreach (var id in selection)
        {
            switch (document.GetElement(id))
            {
                case View view: result.Add(view.Id); break;
                case Viewport viewport: result.Add(viewport.ViewId); break;
                case ScheduleSheetInstance schedule: result.Add(schedule.ScheduleId); break;
                case PanelScheduleSheetInstance panel: result.Add(panel.ScheduleId); break;
            }
        }
        return result;
    }

    public static string Kind(View view) => view is ViewSheet ? TypeChangeViewKinds.Sheet :
        TypeChangeViewKinds.Normalize(view.ViewType.ToString());

    public static string Label(View view) =>
        view is ViewSheet sheet ? sheet.SheetNumber + " · " + sheet.Name : view.Title;
}
