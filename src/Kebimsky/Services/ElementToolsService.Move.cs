using Autodesk.Revit.DB;
using RevitCsvBridge.Core;

namespace Kebimsky.Services;

public sealed partial class ElementToolsService
{
    /// <summary>
    ///     Moves the current selection in the plane of the active view: horizontal follows the view's right
    ///     direction and vertical its up direction, so the result matches what is seen on screen in plans,
    ///     sections and elevations. One transaction, undoable with a single Ctrl+Z.
    /// </summary>
    public MoveResult MoveSelection(double horizontalMeters, double verticalMeters)
    {
        EnsureWritable();
        MoveOffsetStore.ValidateOffset(horizontalMeters, verticalMeters);
        var view = _uiDocument.ActiveView ?? throw new InvalidOperationException("No hay una vista activa.");
        if (!IsMoveView(view))
            throw new InvalidOperationException("Activa una planta, sección, alzado, detalle, vista de diseño, leyenda o lámina. «" + view.Name + "» no tiene izquierda/derecha y arriba/abajo fijos.");

        var result = new MoveResult { View = view.Name };
        var selected = _uiDocument.Selection.GetElementIds();
        if (selected.Count == 0) throw new InvalidOperationException("Selecciona en Revit los elementos que quieres mover.");
        if (selected.Count > MaxElements) throw new InvalidOperationException("La selección supera los " + MaxElements + " elementos.");

        var movable = new List<ElementId>();
        int pinned = 0, grouped = 0;
        foreach (var id in selected)
        {
            var element = _document.GetElement(id);
            if (element == null) continue;
            if (element.Pinned) { pinned++; continue; }
            // A group member can only move with its group; selecting the group itself moves it whole.
            if (element.GroupId != ElementId.InvalidElementId && !selected.Contains(element.GroupId)) { grouped++; continue; }
            movable.Add(id);
        }
        if (pinned > 0) result.Skipped.Add(pinned + " bloqueados con chincheta");
        if (grouped > 0) result.Skipped.Add(grouped + " dentro de un grupo (selecciona el grupo)");
        if (movable.Count == 0)
            throw new InvalidOperationException("No se movió nada: " + string.Join("; ", result.Skipped) + ".");

        double right = UnitUtils.ConvertToInternalUnits(horizontalMeters, UnitTypeId.Meters);
        double up = UnitUtils.ConvertToInternalUnits(verticalMeters, UnitTypeId.Meters);
        XYZ translation = view.RightDirection.Normalize().Multiply(right).Add(view.UpDirection.Normalize().Multiply(up));

        using var transaction = new Transaction(_document, "Kebimsky · Mover elementos");
        if (transaction.Start() != TransactionStatus.Started) throw new InvalidOperationException("No se pudo abrir la transacción.");
        try
        {
            ElementTransformUtils.MoveElements(_document, movable, translation);
            // Revit shows its own warnings or errors here; cancelling them rolls the whole move back.
            if (transaction.Commit() != TransactionStatus.Committed)
                throw new InvalidOperationException("Revit canceló el movimiento. No se movió ningún elemento.");
        }
        catch
        {
            if (transaction.GetStatus() == TransactionStatus.Started) transaction.RollBack();
            throw;
        }
        result.Moved = movable.Count;
        return result;
    }

    private static bool IsMoveView(View view)
    {
        if (view.IsTemplate) return false;
        switch (view.ViewType)
        {
            case ViewType.FloorPlan:
            case ViewType.CeilingPlan:
            case ViewType.EngineeringPlan:
            case ViewType.AreaPlan:
            case ViewType.Section:
            case ViewType.Elevation:
            case ViewType.Detail:
            case ViewType.DraftingView:
            case ViewType.Legend:
            case ViewType.DrawingSheet:
                return true;
            default:
                return false;
        }
    }
}
