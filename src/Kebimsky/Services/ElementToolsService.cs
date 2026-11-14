using System.Globalization;
using System.Threading;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.UI;
using Newtonsoft.Json;
using RevitCsvBridge.Core;

namespace Kebimsky.Services;

/// <summary>All model reads/writes run synchronously inside the modal external command.</summary>
public sealed class ElementToolsService
{
    private readonly UIDocument _uiDocument;
    private readonly Document _document;
    private readonly int _threadId = Thread.CurrentThread.ManagedThreadId;
    private List<PlanEntry> _changes = new();
    private List<PlanEntry> _deletions = new();
    private string? _changeConfig;
    private string? _cleanupConfig;
    private string? _changeScope;
    private string? _cleanupView;
    private const int MaxElements = 100000;

    public ElementToolsService(UIDocument uiDocument)
    {
        _uiDocument = uiDocument ?? throw new ArgumentNullException(nameof(uiDocument));
        _document = uiDocument.Document;
        EnsureContext();
    }

    public List<ElementTypeChoice> GetTypes()
    {
        EnsureContext();
        return Types().Select(t => new ElementTypeChoice
        {
            Family = t.FamilyName, Type = t.Name, Category = t.Category?.Name ?? "Sin categoría"
        }).OrderBy(t => t.Category).ThenBy(t => t.Family).ThenBy(t => t.Type).ToList();
    }

    public List<ElementOperationRow> PreviewChanges(TypeChangeConfiguration configuration)
    {
        EnsureContext();
        _changes.Clear();
        _changeConfig = null;
        TypeChangeStore.Validate(configuration);
        var elements = Collect(configuration.Scope);
        var types = Types();
        var rows = new List<ElementOperationRow>();
        foreach (var element in elements)
        {
            if (element is ElementType || element is RevitLinkInstance || element.Category == null) continue;
            if (!(_document.GetElement(element.GetTypeId()) is ElementType source)) continue;
            var row = NewRow(element);
            rows.Add(row);
            row.Source = TypeLabel(source);
            try
            {
                if (element.GroupId != ElementId.InvalidElementId)
                {
                    row.Reason = "Pertenece a un grupo de Revit.";
                    continue;
                }
                var room = ResolveRoom(element, out var roomIssue, out _);
                row.RoomName = RoomValue(room, BuiltInParameter.ROOM_NAME) ?? "";
                var values = new Dictionary<TypeChangeRule, string?>();
                var rule = TypeRuleEngine.SelectRule(configuration, source.FamilyName, source.Name, r =>
                {
                    var value = ReadRuleValue(element, room, r);
                    values[r] = value;
                    return value!;
                });
                if (rule == null)
                {
                    row.Reason = values.Count == 0
                        ? "La familia o el tipo actual no coincide con el origen de los cambios activos."
                        : "El origen coincide, pero no cumple las condiciones: " + string.Join("; ", values.Select(pair =>
                            pair.Key.Name + " = " + (pair.Value == null ? "dato no disponible" : "«" + pair.Value + "»")));
                    continue;
                }
                row.Rule = (configuration.Rules.IndexOf(rule) + 1) + ". " + rule.Name;
                row.Destination = rule.TargetFamily + " : " + rule.TargetType;
                var target = ResolveTarget(types, element, rule);
                row.Destination = TypeLabel(target);
                if (target.Id == source.Id)
                {
                    row.Status = "Sin cambios";
                    row.Reason = "Ya tiene el tipo de destino.";
                    continue;
                }
                if (!element.IsValidType(target.Id))
                    throw new InvalidOperationException("Revit no admite este tipo para el elemento.");
                if (element is RoomTag && room == null)
                {
                    row.Reason = string.IsNullOrEmpty(roomIssue) ? "No se pudo comprobar la habitación asociada." : roomIssue;
                    continue;
                }
                row.Status = "Por cambiar";
                row.Selected = true;
                row.Reason = DescribeRule(rule, values.TryGetValue(rule, out var read) ? read : null);
                _changes.Add(new PlanEntry
                {
                    Row = row, ElementUniqueId = element.UniqueId, TargetUniqueId = target.UniqueId,
                    State = ChangeState(element, configuration), Placement = Placement.Capture(element)
                });
            }
            catch (Exception error)
            {
                row.Status = "Error";
                row.Selected = false;
                row.Reason = error.Message;
            }
        }
        _changeConfig = JsonConvert.SerializeObject(configuration);
        _changeScope = ScopeStamp(configuration.Scope);
        return rows;
    }

    public int ApplyChanges(TypeChangeConfiguration configuration, IList<ElementOperationRow> rows)
    {
        EnsureWritable();
        TypeChangeStore.Validate(configuration);
        if (_changeConfig == null || _changeConfig != JsonConvert.SerializeObject(configuration) ||
            _changeScope != ScopeStamp(configuration.Scope))
            throw new InvalidOperationException("Cambió la configuración, la vista o la selección. Genere otra vista previa.");
        var selected = SelectedEntries(rows, _changes, "Por cambiar");
        if (selected.Count == 0) return 0;
        var scope = new HashSet<string>(Collect(configuration.Scope).Select(e => e.UniqueId), StringComparer.Ordinal);
        var types = Types();
        foreach (var entry in selected)
        {
            var element = _document.GetElement(entry.ElementUniqueId);
            if (element == null || !scope.Contains(entry.ElementUniqueId) || entry.State != ChangeState(element, configuration))
                throw Stale(entry);
            var source = _document.GetElement(element.GetTypeId()) as ElementType;
            var room = ResolveRoom(element, out _, out _);
            var rule = TypeRuleEngine.SelectRule(configuration, source!.FamilyName, source.Name,
                r => ReadRuleValue(element, room, r)!);
            if (rule == null || ResolveTarget(types, element, rule).UniqueId != entry.TargetUniqueId ||
                !element.IsValidType(_document.GetElement(entry.TargetUniqueId).Id)) throw Stale(entry);
        }
        ExecuteAtomic("Kebimsky · Cambiar familias y tipos", () =>
        {
            foreach (var entry in selected)
            {
                var element = _document.GetElement(entry.ElementUniqueId);
                var target = _document.GetElement(entry.TargetUniqueId);
                if (element.Pinned) element.Pinned = false;
                var newId = element.ChangeTypeId(target.Id);
                var final = newId != ElementId.InvalidElementId ? _document.GetElement(newId) :
                    _document.GetElement(entry.ElementUniqueId);
                if (final == null) throw new InvalidOperationException("Revit no devolvió el elemento cambiado.");
                entry.FinalUniqueId = final.UniqueId;
                if (final.Pinned != entry.Placement.Pinned) final.Pinned = entry.Placement.Pinned;
            }
        }, () =>
        {
            foreach (var entry in selected)
            {
                var final = _document.GetElement(entry.FinalUniqueId);
                var target = _document.GetElement(entry.TargetUniqueId);
                if (final == null || target == null || final.GetTypeId() != target.Id || !entry.Placement.Matches(final))
                    throw new InvalidOperationException("Revit no conservó el tipo, ubicación, fijación o referencia del elemento " + entry.Row.Id + ".");
            }
        });
        foreach (var entry in selected)
        {
            var final = _document.GetElement(entry.FinalUniqueId);
            entry.Row.Id = Id(final.Id);
            entry.Row.UniqueId = final.UniqueId;
            entry.Row.Status = "Cambiado";
            entry.Row.Reason = "Cambio verificado. Puede deshacerlo en Revit.";
            entry.Row.Selected = false;
        }
        _changeConfig = null;
        return selected.Count;
    }

    public List<ElementOperationRow> PreviewCleanup(RoomTagCleanupOptions options)
    {
        EnsureContext();
        ValidateCleanup(options);
        _deletions.Clear();
        _cleanupConfig = null;
        ValidateView();
        using var collector = new FilteredElementCollector(_document, _document.ActiveView.Id)
            .OfCategory(BuiltInCategory.OST_RoomTags).WhereElementIsNotElementType();
        var tags = collector.OfType<RoomTag>().Take(MaxElements + 1).ToList();
        if (tags.Count > MaxElements) throw new InvalidOperationException("La vista supera 100 000 etiquetas. Acote la vista.");
        var rows = new List<ElementOperationRow>();
        foreach (var tag in tags)
        {
            var row = NewRow(tag);
            rows.Add(row);
            try
            {
                if (_document.GetElement(tag.GetTypeId()) is ElementType type) row.Source = TypeLabel(type);
                var room = ResolveRoom(tag, out var roomIssue, out var unavailable);
                row.RoomName = RoomValue(room, BuiltInParameter.ROOM_NAME) ?? "";
                string? text = null;
                string readIssue = "";
                try { text = tag.TagText; } catch (Exception e) { readIssue = "No se pudo leer el texto: " + e.Message; }
                row.ElementName = text ?? "";
                if (tag.GroupId != ElementId.InvalidElementId) row.Reason = "Pertenece a un grupo de Revit.";
                else if (tag.Pinned) row.Reason = "Etiqueta fijada. Desfíjela manualmente si desea eliminarla.";
                else if (unavailable) row.Reason = roomIssue;
                else
                {
                    var reasons = new List<string>();
                    if (options.Orphaned && tag.IsOrphaned) reasons.Add("Huérfana");
                    if (options.MissingRoom && room == null) reasons.Add("Sin habitación comprobable");
                    if (options.OnlyQuestionMarks && RoomTagText.IsOnlyQuestionMarks(text!)) reasons.Add("Solo interrogantes");
                    else if (options.ContainsQuestionMark && RoomTagText.ContainsQuestionMark(text!)) reasons.Add("Contiene interrogantes");
                    if (reasons.Count == 0) row.Reason = string.IsNullOrEmpty(readIssue) ? "No cumple los criterios de eliminación." : readIssue;
                    else
                    {
                        row.Status = "Por eliminar";
                        row.Selected = true;
                        row.Reason = string.Join("; ", reasons);
                        _deletions.Add(new PlanEntry
                        {
                            Row = row, ElementUniqueId = tag.UniqueId,
                            State = CleanupState(tag), Placement = Placement.Capture(tag)
                        });
                    }
                }
            }
            catch (Exception error) { row.Status = "Error"; row.Reason = error.Message; row.Selected = false; }
        }
        _cleanupConfig = JsonConvert.SerializeObject(options);
        _cleanupView = _document.ActiveView.UniqueId;
        return rows;
    }

    public int ApplyCleanup(RoomTagCleanupOptions options, IList<ElementOperationRow> rows)
    {
        EnsureWritable();
        ValidateCleanup(options);
        ValidateView();
        if (_cleanupConfig == null || _cleanupConfig != JsonConvert.SerializeObject(options) ||
            _cleanupView != _document.ActiveView.UniqueId)
            throw new InvalidOperationException("Cambió la vista o los criterios. Genere otra vista previa.");
        var selected = SelectedEntries(rows, _deletions, "Por eliminar");
        if (selected.Count == 0) return 0;
        using var visible = new FilteredElementCollector(_document, _document.ActiveView.Id)
            .OfCategory(BuiltInCategory.OST_RoomTags).WhereElementIsNotElementType();
        var ids = new HashSet<long>(visible.ToElementIds().Select(ElementIds.GetValue));
        var allowed = new HashSet<long>();
        foreach (var entry in selected)
        {
            if (!(_document.GetElement(entry.ElementUniqueId) is RoomTag tag) ||
                !ids.Contains(ElementIds.GetValue(tag.Id)) || entry.State != CleanupState(tag)) throw Stale(entry);
            allowed.Add(ElementIds.GetValue(tag.Id));
        }
        ExecuteAtomic("Kebimsky · Eliminar etiquetas de habitación", () =>
        {
            foreach (var entry in selected)
            {
                var tag = _document.GetElement(entry.ElementUniqueId);
                if (tag == null) continue; // Another selected tag can be a dependent of a previous deletion.
                var deleted = _document.Delete(tag.Id);
                if (deleted.Any(id => !allowed.Contains(ElementIds.GetValue(id))))
                    throw new InvalidOperationException("La eliminación afectaría elementos adicionales no seleccionados. Se canceló todo el lote.");
            }
        }, () =>
        {
            if (selected.Any(entry => _document.GetElement(entry.ElementUniqueId) != null))
                throw new InvalidOperationException("No se pudo verificar la eliminación de todas las etiquetas seleccionadas.");
        });
        foreach (var entry in selected)
        {
            entry.Row.Status = "Eliminada";
            entry.Row.Selected = false;
        }
        _cleanupConfig = null;
        return selected.Count;
    }

    private List<ElementType> Types()
    {
        using var collector = new FilteredElementCollector(_document).WhereElementIsElementType();
        return collector.OfType<ElementType>().Where(t => t.Category != null).ToList();
    }

    private List<Element> Collect(ElementToolScope scope)
    {
        IEnumerable<Element> elements;
        if (scope == ElementToolScope.Selection)
            elements = _uiDocument.Selection.GetElementIds().Select(_document.GetElement).Where(e => e != null);
        else
        {
            if (scope == ElementToolScope.ActiveView) ValidateView();
            using var collector = scope == ElementToolScope.ActiveView ?
                new FilteredElementCollector(_document, _document.ActiveView.Id) : new FilteredElementCollector(_document);
            elements = collector.WhereElementIsNotElementType().Take(MaxElements + 1).ToList();
        }
        var result = elements.Take(MaxElements + 1).ToList();
        if (result.Count > MaxElements) throw new InvalidOperationException("El alcance supera 100 000 elementos. Use selección o una vista más acotada.");
        return result.OrderBy(e => ElementIds.GetValue(e.Id)).ToList();
    }

    private static ElementType ResolveTarget(List<ElementType> types, Element element, TypeChangeRule rule)
    {
        var sameCategory = types.Where(t => t.Category.Id == element.Category.Id).ToList();
        var matches = sameCategory.Where(t => t.FamilyName == rule.TargetFamily && t.Name == rule.TargetType).ToList();
        if (matches.Count == 0)
            matches = sameCategory.Where(t => TypeRuleEngine.Normalize(t.FamilyName) == TypeRuleEngine.Normalize(rule.TargetFamily) &&
                TypeRuleEngine.Normalize(t.Name) == TypeRuleEngine.Normalize(rule.TargetType)).ToList();
        if (matches.Count != 1)
            throw new InvalidOperationException(matches.Count == 0 ?
                "El destino no está cargado en la categoría «" + element.Category.Name + "». Cargue la familia/tipo y vuelva a analizar." :
                "El destino es ambiguo en la categoría del elemento. Use los nombres exactos.");
        return matches[0];
    }

    private Room? ResolveRoom(Element element, out string issue, out bool unavailable)
    {
        issue = "";
        unavailable = false;
        if (element is Room room) return room;
        if (!(element is RoomTag tag)) return null;
        if (tag.IsTaggingLink || tag.IsOrphaned)
        {
            var reference = tag.TaggedRoomId;
            var link = reference == null ? null : _document.GetElement(reference.LinkInstanceId) as RevitLinkInstance;
            var linkedDocument = link?.GetLinkDocument();
            // A known unloaded link is not a deleted room. A confirmed orphan can have
            // an entirely invalid TaggedRoomId (as documented by Autodesk).
            if (link != null && linkedDocument == null)
            {
                issue = "Vínculo descargado o no disponible; no se puede comprobar la habitación.";
                unavailable = true;
                return null;
            }
            if (tag.IsOrphaned)
            {
                issue = "Revit identifica la etiqueta como huérfana de una habitación vinculada eliminada.";
                return null;
            }
            if (linkedDocument == null)
            {
                issue = "No se puede comprobar la referencia al vínculo.";
                unavailable = true;
                return null;
            }
            var linkedRoom = linkedDocument.GetElement(reference!.LinkedElementId) as Room;
            if (linkedRoom == null) issue = "La habitación vinculada ya no existe.";
            return linkedRoom;
        }
        var local = tag.Room ?? _document.GetElement(tag.TaggedLocalRoomId) as Room;
        if (local == null) issue = "La etiqueta no tiene habitación local.";
        return local;
    }

    private string? ReadRuleValue(Element element, Room? room, TypeChangeRule rule)
    {
        switch (rule.Field)
        {
            case RuleField.RoomName: return RoomValue(room, BuiltInParameter.ROOM_NAME);
            case RuleField.RoomNumber: return RoomValue(room, BuiltInParameter.ROOM_NUMBER);
            case RuleField.RoomDepartment: return RoomValue(room, BuiltInParameter.ROOM_DEPARTMENT);
            case RuleField.ElementName: return element.Name;
            case RuleField.InstanceParameter: return NamedValue(element, rule.ParameterName);
            case RuleField.TypeParameter: return NamedValue(_document.GetElement(element.GetTypeId()), rule.ParameterName);
            default: throw new FormatException("Campo de condición no admitido.");
        }
    }

    private static string? RoomValue(Room? room, BuiltInParameter parameter) => room?.get_Parameter(parameter)?.AsString();

    private static string? NamedValue(Element? owner, string name)
    {
        if (owner == null) return null;
        var parameters = owner.GetParameters(name);
        if (parameters.Count > 1)
            throw new InvalidOperationException("El parámetro «" + name + "» es ambiguo: hay varios con ese nombre.");
        var parameter = parameters.SingleOrDefault();
        if (parameter == null) return null;
        if (!parameter.HasValue) return "";
        return parameter.StorageType == StorageType.String ? parameter.AsString() ?? "" :
            parameter.AsValueString() ?? (parameter.StorageType == StorageType.Integer ? parameter.AsInteger().ToString(CultureInfo.InvariantCulture) :
                parameter.StorageType == StorageType.Double ? parameter.AsDouble().ToString("G17", CultureInfo.InvariantCulture) : "");
    }

    private string ChangeState(Element element, TypeChangeConfiguration configuration)
    {
        var room = ResolveRoom(element, out var issue, out var unavailable);
        var source = _document.GetElement(element.GetTypeId()) as ElementType;
        // Follow exactly the evaluated rules, including preceding failed conditions; never read an unreachable rule.
        var values = new List<string?>();
        var selectedRule = TypeRuleEngine.SelectRule(configuration, source?.FamilyName ?? "", source?.Name ?? "", r =>
        {
            var value = ReadRuleValue(element, room, r);
            values.Add(value);
            return value!;
        });
        return JsonConvert.SerializeObject(new
        {
            element.UniqueId, Type = source?.UniqueId, Family = source?.FamilyName, TypeName = source?.Name,
            Group = Id(element.GroupId), element.Pinned, Position = Placement.Capture(element).Stamp,
            Room = room?.UniqueId, issue, unavailable, Values = values,
            RuleIndex = selectedRule == null ? -1 : configuration.Rules.IndexOf(selectedRule)
        });
    }

    private string CleanupState(RoomTag tag)
    {
        var room = ResolveRoom(tag, out var issue, out var unavailable);
        string? text;
        try { text = tag.TagText; } catch { text = null; }
        return JsonConvert.SerializeObject(new
        {
            tag.UniqueId, Type = Id(tag.GetTypeId()), Group = Id(tag.GroupId), tag.Pinned,
            tag.IsOrphaned, tag.IsTaggingLink, Room = room?.UniqueId, issue, unavailable, Text = text,
            Position = Placement.Capture(tag).Stamp
        });
    }

    private string ScopeStamp(ElementToolScope scope) => scope == ElementToolScope.Project ? "project" :
        scope == ElementToolScope.ActiveView ? _document.ActiveView.UniqueId :
        string.Join(";", _uiDocument.Selection.GetElementIds().Select(ElementIds.GetValue).OrderBy(id => id));

    private static string DescribeRule(TypeChangeRule rule, string? value) =>
        string.IsNullOrWhiteSpace(rule.IncludeText) && string.IsNullOrWhiteSpace(rule.ExcludeText) ? "Coincide el origen. Regla sin condiciones." :
        "Valor evaluado: «" + (value ?? "") + "». Coincide la primera regla aplicable.";

    private static List<PlanEntry> SelectedEntries(IList<ElementOperationRow> rows, List<PlanEntry> plan, string expectedStatus)
    {
        if (rows == null) throw new ArgumentNullException(nameof(rows));
        var selectedRows = rows.Where(r => r.Selected).ToList();
        var result = new List<PlanEntry>();
        foreach (var row in selectedRows)
        {
            var entry = plan.SingleOrDefault(p => ReferenceEquals(p.Row, row));
            if (entry == null || row.Status != expectedStatus || row.UniqueId != entry.ElementUniqueId)
                throw new InvalidOperationException("Seleccione únicamente filas pendientes de la vista previa actual.");
            result.Add(entry);
        }
        if (result.Distinct().Count() != result.Count) throw new InvalidOperationException("La selección contiene filas duplicadas.");
        return result;
    }

    private static ElementOperationRow NewRow(Element element) => new()
    {
        Id = Id(element.Id), UniqueId = element.UniqueId, ElementName = element.Name, Status = "Omitido", Selected = false
    };
    private static string Id(ElementId id) => ElementIds.GetValue(id).ToString(CultureInfo.InvariantCulture);
    private static string TypeLabel(ElementType type) => type.FamilyName + " : " + type.Name;
    private static InvalidOperationException Stale(PlanEntry entry) => new("Cambió el elemento " + entry.Row.Id + ". Genere otra vista previa.");

    private void ValidateView()
    {
        var view = _document.ActiveView;
        if (view == null || view.IsTemplate || !FilteredElementCollector.IsViewValidForElementIteration(_document, view.Id))
            throw new InvalidOperationException("Active una vista que permita recopilar elementos.");
    }

    private static void ValidateCleanup(RoomTagCleanupOptions options)
    {
        if (options == null || !(options.OnlyQuestionMarks || options.ContainsQuestionMark || options.Orphaned || options.MissingRoom))
            throw new InvalidOperationException("Seleccione al menos un criterio de detección.");
    }

    private void EnsureContext()
    {
        if (_threadId != Thread.CurrentThread.ManagedThreadId)
            throw new InvalidOperationException("El modelo debe consultarse desde el hilo de Revit.");
        var active = new UIApplication(_document.Application).ActiveUIDocument;
        if (!_document.IsValidObject || _document.IsFamilyDocument || _document.IsLinked || active == null || !active.Document.Equals(_document))
            throw new InvalidOperationException("Abra un proyecto activo fuera del editor de familias.");
    }

    private void EnsureWritable()
    {
        EnsureContext();
        if (_document.IsReadOnly || _document.IsModifiable)
            throw new InvalidOperationException("El proyecto debe ser editable y no tener otra transacción abierta.");
    }

    private void ExecuteAtomic(string name, Action write, Action verify)
    {
        using var group = new TransactionGroup(_document, name);
        if (group.Start() != TransactionStatus.Started) throw new InvalidOperationException("No se pudo iniciar la operación.");
        try
        {
            var failures = new RejectFailures();
            using (var transaction = new Transaction(_document, name))
            {
                if (transaction.Start() != TransactionStatus.Started) throw new InvalidOperationException("No se pudo abrir la transacción.");
                var handling = transaction.GetFailureHandlingOptions();
                handling.SetFailuresPreprocessor(failures);
                handling.SetClearAfterRollback(true);
                handling.SetForcedModalHandling(true);
                transaction.SetFailureHandlingOptions(handling);
                try
                {
                    write();
                    _document.Regenerate();
                    verify();
                    if (transaction.Commit() != TransactionStatus.Committed)
                        throw new InvalidOperationException("Revit canceló la operación. " + string.Join("; ", failures.Messages));
                }
                catch
                {
                    if (transaction.GetStatus() == TransactionStatus.Started) transaction.RollBack();
                    throw;
                }
            }
            verify(); // Updaters may run at commit time; the group can still undo their changes.
            if (group.Assimilate() != TransactionStatus.Committed) throw new InvalidOperationException("No se pudo confirmar la operación completa.");
        }
        catch
        {
            if (group.GetStatus() == TransactionStatus.Started) group.RollBack();
            throw;
        }
    }

    private sealed class RejectFailures : IFailuresPreprocessor
    {
        public readonly List<string> Messages = new();
        public FailureProcessingResult PreprocessFailures(FailuresAccessor accessor)
        {
            var failures = accessor.GetFailureMessages();
            Messages.AddRange(failures.Select(f => f.GetDescriptionText()));
            return failures.Count == 0 ? FailureProcessingResult.Continue : FailureProcessingResult.ProceedWithRollBack;
        }
    }

    private sealed class PlanEntry
    {
        public ElementOperationRow Row = null!;
        public string ElementUniqueId = "";
        public string TargetUniqueId = "";
        public string FinalUniqueId = "";
        public string State = "";
        public Placement Placement = null!;
    }

    private sealed class Placement
    {
        public bool Pinned;
        private XYZ? _point;
        private XYZ? _end;
        private XYZ? _midpoint;
        private double? _rotation;
        private string? _roomReference;
        private bool? _leader;
        private XYZ? _leaderEnd;
        private XYZ? _leaderElbow;
        public string Stamp => JsonConvert.SerializeObject(new
        {
            Pinned, Point = Coordinates(_point), End = Coordinates(_end), Midpoint = Coordinates(_midpoint), Rotation = _rotation,
            Room = _roomReference, Leader = _leader, LeaderEnd = Coordinates(_leaderEnd), Elbow = Coordinates(_leaderElbow)
        });
        public static Placement Capture(Element element)
        {
            var p = new Placement { Pinned = element.Pinned };
            if (element is RoomTag tag)
            {
                p._point = tag.TagHeadPosition;
                p._rotation = tag.RotationAngle;
                var room = tag.TaggedRoomId;
                p._roomReference = room == null ? "" : Id(room.HostElementId) + "/" + Id(room.LinkInstanceId) + "/" + Id(room.LinkedElementId);
                p._leader = tag.HasLeader;
                if (tag.HasLeader && !tag.IsOrphaned)
                {
                    p._leaderEnd = tag.LeaderEnd;
                    if (tag.HasElbow) p._leaderElbow = tag.LeaderElbow;
                }
            }
            else if (element.Location is LocationPoint point)
            {
                p._point = point.Point;
                p._rotation = point.Rotation;
            }
            else if (element.Location is LocationCurve curve && curve.Curve.IsBound)
            {
                p._point = curve.Curve.GetEndPoint(0);
                p._end = curve.Curve.GetEndPoint(1);
                p._midpoint = curve.Curve.Evaluate(0.5, true);
            }
            return p;
        }
        public bool Matches(Element element)
        {
            var other = Capture(element);
            return Pinned == other.Pinned && Near(_point, other._point) && Near(_end, other._end) && Near(_midpoint, other._midpoint) &&
                _rotation.HasValue == other._rotation.HasValue && (!_rotation.HasValue || Math.Abs(_rotation.Value - other._rotation!.Value) < 1e-8) &&
                _roomReference == other._roomReference && _leader == other._leader && Near(_leaderEnd, other._leaderEnd) && Near(_leaderElbow, other._leaderElbow);
        }
        private static double[]? Coordinates(XYZ? point) => point == null ? null : new[] { point.X, point.Y, point.Z };
        private static bool Near(XYZ? a, XYZ? b) => a == null || b == null ? a == null && b == null : a.DistanceTo(b) < 1e-7;
    }
}
