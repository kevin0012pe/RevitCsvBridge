using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using RevitCsvBridge.Core;

namespace Kebimsky.Services;

public sealed partial class ElementToolsService
{
    private readonly Dictionary<TagCleanupRow, (string UniqueId, string Stamp)> _cleanupPlan = new();
    private string? _cleanupConfig;
    private string? _cleanupView;

    internal List<ElementTypeChoice> GetTagTypes()
    {
        EnsureContext();
        using var collector = new FilteredElementCollector(_document);
        return collector.OfClass(typeof(FamilySymbol)).OfType<FamilySymbol>()
            .Where(type => type.Category != null && CleanupTagInspection.IsTagCategory(type.Category))
            .Select(type => new ElementTypeChoice
            {
                CategoryId = ElementIds.GetValue(type.Category.Id),
                Category = type.Category.Name,
                Family = type.FamilyName,
                Type = type.Name
            })
            .OrderBy(choice => choice.Category).ThenBy(choice => choice.Family).ThenBy(choice => choice.Type).ToList();
    }

    internal List<TagCleanupRow> PreviewCleanup(CleanupRuleConfiguration configuration)
    {
        EnsureContext();
        _cleanupPlan.Clear();
        _cleanupConfig = null;
        ValidateView();
        var config = CleanupRuleStore.Serialize(configuration);
        var view = _document.ActiveView;
        var tags = CollectCleanupTags(view);
        var rows = new List<TagCleanupRow>(tags.Count);
        foreach (var tag in tags)
        {
            var row = new TagCleanupRow
            {
                Id = Id(tag.Id),
                UniqueId = tag.UniqueId,
                Category = tag.Category?.Name ?? "",
                Status = "Omitida"
            };
            rows.Add(row);
            try
            {
                if (tag.Category == null || !(_document.GetElement(tag.GetTypeId()) is ElementType type))
                {
                    row.Reason = "No se pudo identificar la categoría, familia o tipo de la etiqueta.";
                    continue;
                }

                row.Source = TypeLabel(type);
                var inspection = CleanupTagInspection.Read(_document, tag);
                row.ElementName = inspection.Text ?? "";
                row.RoomName = inspection.RoomName;
                row.RoomNumber = inspection.RoomNumber;
                row.Target = inspection.ReferenceName;
                row.Origin = inspection.ReferenceOrigin;
                var matches = CleanupCriterion.None;
                var matchingRules = new List<int>();
                var category = ElementIds.GetValue(tag.Category.Id);
                for (int index = 0; index < configuration.Rules.Count; index++)
                {
                    var matched = configuration.Rules[index].Match(category, type.FamilyName, type.Name,
                        inspection.Text ?? "", inspection.Orphaned || inspection.ReportedOrphan);
                    if (matched == CleanupCriterion.None) continue;
                    matches |= matched;
                    matchingRules.Add(index + 1);
                }

                row.Rule = string.Join(", ", matchingRules);
                var reasons = new List<string>();
                if ((matches & CleanupCriterion.OnlyQuestionMarks) != 0) reasons.Add("Solo interrogantes");
                else if ((matches & CleanupCriterion.ContainsQuestionMark) != 0) reasons.Add("Contiene interrogantes");
                if ((matches & CleanupCriterion.Orphaned) != 0)
                    reasons.Add(inspection.Orphaned ? "Huérfana comprobada" : "Posible referencia huérfana");
                if (matches == CleanupCriterion.None) reasons.Add("No coincide con las reglas.");
                if (inspection.ReferenceText.Length != 0) reasons.Add(inspection.ReferenceText);
                if (inspection.TextIssue.Length != 0) reasons.Add(inspection.TextIssue);

                var textMatches = matches & (CleanupCriterion.OnlyQuestionMarks | CleanupCriterion.ContainsQuestionMark);
                bool orphanMatches = inspection.Orphaned && (matches & CleanupCriterion.Orphaned) != 0;
                if (tag.GroupId != ElementId.InvalidElementId) reasons.Add("Etiqueta dentro de un grupo.");
                else if (tag.Pinned) reasons.Add("Etiqueta fijada.");
                else if (!inspection.ReferenceUnavailable && (textMatches != CleanupCriterion.None || orphanMatches))
                {
                    row.CanDelete = true;
                    row.Selected = inspection.Orphaned && !inspection.HasValidReference &&
                        RoomTagText.IsOnlyQuestionMarks(inspection.Text ?? "");
                    row.Status = row.Selected ? "Por eliminar" : "Revisar";
                    _cleanupPlan.Add(row, (tag.UniqueId, inspection.Stamp));
                }

                row.Reason = string.Join(" · ", reasons);
            }
            catch (Exception error)
            {
                row.Status = "Error";
                row.Reason = error.Message;
                row.CanDelete = false;
                row.Selected = false;
            }
        }
        _cleanupView = view.UniqueId;
        _cleanupConfig = config;
        return rows;
    }

    internal int ApplyCleanup(CleanupRuleConfiguration configuration, IList<TagCleanupRow> rows)
    {
        EnsureWritable();
        ValidateView();
        var view = _document.ActiveView;
        if (_cleanupConfig != CleanupRuleStore.Serialize(configuration) || _cleanupView != view.UniqueId)
            throw new InvalidOperationException("La vista o las reglas cambiaron. Analiza las etiquetas de nuevo.");
        _cleanupConfig = null;

        var selected = rows.Where(row => row.Selected).ToList();
        if (selected.Count == 0) return 0;
        var visible = new HashSet<ElementId>(CollectCleanupTags(view).Select(tag => tag.Id));
        var allowed = new HashSet<ElementId>();
        var uniqueIds = new List<string>(selected.Count);
        bool deletesRoomTag = false;
        foreach (var row in selected)
        {
            if (!row.CanDelete || !_cleanupPlan.TryGetValue(row, out var entry) || entry.UniqueId != row.UniqueId)
                throw new InvalidOperationException("Selecciona solo etiquetas revisadas y habilitadas en la vista previa.");
            var tag = _document.GetElement(entry.UniqueId);
            if (tag == null || !CleanupTagInspection.IsSupported(tag) || !visible.Contains(tag.Id) ||
                entry.Stamp != CleanupTagInspection.Read(_document, tag).Stamp)
                throw new InvalidOperationException("Cambió la etiqueta " + row.Id + ". Analiza las etiquetas de nuevo.");
            if (!allowed.Add(tag.Id))
                throw new InvalidOperationException("La etiqueta " + row.Id + " está duplicada en el lote.");
            uniqueIds.Add(entry.UniqueId);
            deletesRoomTag |= tag is RoomTag;
        }

        ExecuteAtomic("Kebimsky · Eliminar etiquetas", () =>
        {
            foreach (var uniqueId in uniqueIds)
            {
                var tag = _document.GetElement(uniqueId);
                if (tag == null) continue; // A previous deletion can include a selected dependent tag.
                var tagId = Id(tag.Id);
                ICollection<ElementId> deleted;
                try { deleted = _document.Delete(tag.Id); }
                catch (Exception error)
                {
                    throw new InvalidOperationException("Revit bloqueó la eliminación de la etiqueta " + tagId + ". " + error.Message, error);
                }
                var extra = deleted.Where(id => !allowed.Contains(id)).Select(Id).ToList();
                if (extra.Count != 0)
                    throw new InvalidOperationException("Eliminar la etiqueta " + tagId +
                        " afectaría también los elementos " + string.Join(", ", extra) + ". Se revirtió el lote.");
            }
        }, () =>
        {
            var remaining = uniqueIds.Select(uniqueId => _document.GetElement(uniqueId)).Where(tag => tag != null)
                .Select(tag => Id(tag!.Id)).ToList();
            if (remaining.Count != 0)
                throw new InvalidOperationException("Revit no confirmó la eliminación de las etiquetas " +
                    string.Join(", ", remaining) + ". Se revirtió el lote.");
        }, deletesRoomTag ? BuiltInFailures.RoomFailures.RoomTagDeleted : null);

        foreach (var row in selected)
        {
            row.Status = "Eliminada";
            row.CanDelete = false;
            row.Selected = false;
        }
        _cleanupPlan.Clear();
        return selected.Count;
    }

    private List<Element> CollectCleanupTags(View view)
    {
        var tags = CleanupTagInspection.Collect(_document, view, MaxElements + 1);
        if (tags.Count > MaxElements)
            throw new InvalidOperationException("La vista supera 100 000 etiquetas. Analiza una vista más acotada.");
        return tags;
    }
}
