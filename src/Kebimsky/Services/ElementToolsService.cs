using System.Globalization;
using System.Threading;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using Newtonsoft.Json;
using RevitCsvBridge.Core;

namespace Kebimsky.Services;

/// <summary>All model reads/writes run in a valid Revit external command or external event context.</summary>
public sealed partial class ElementToolsService
{
    private readonly UIDocument _uiDocument;
    private readonly Document _document;
    private readonly int _threadId = Thread.CurrentThread.ManagedThreadId;
    private List<PlanEntry> _changes = new();
    private string? _changeConfig;
    private HashSet<string>? _changeElements;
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
        return TypeChangeCatalog.Load(_document).Select(option => option.Choice)
            .OrderBy(t => t.Category).ThenBy(t => t.Family).ThenBy(t => t.Type).ToList();
    }

    public List<TypeChangeViewChoice> GetViews()
    {
        EnsureContext();
        var selected = SheetViewScope.SelectedViews(_document, _uiDocument.Selection.GetElementIds());
        using var collector = new FilteredElementCollector(_document).OfClass(typeof(View));
        return collector.Cast<View>().Where(view => SheetViewScope.IsCollectable(_document, view))
            .Select(view => new TypeChangeViewChoice
            {
                UniqueId = view.UniqueId, Label = SheetViewScope.Label(view), Kind = SheetViewScope.Kind(view),
                IsSheet = view is ViewSheet, PlacedViews = view is ViewSheet sheet ? sheet.GetAllPlacedViews().Count : 0,
                Selected = selected.Contains(view.Id)
            })
            .OrderBy(view => view.IsSheet ? 0 : 1)
            .ThenBy(view => view.Label, StringComparer.CurrentCultureIgnoreCase).ThenBy(view => view.UniqueId, StringComparer.Ordinal)
            .ToList();
    }

    public ElementTypeChoice? PickType()
    {
        EnsureContext();
        try
        {
            var reference = _uiDocument.Selection.PickObject(ObjectType.Element, new TypedElementFilter(),
                "Selecciona un elemento para tomar su categoría, tipo o estilo. Esc para cancelar.");
            var element = _document.GetElement(reference);
            var source = element == null ? null : TypeChangeCatalog.SourceFor(element);
            return source?.Choice ?? throw new InvalidOperationException("El elemento seleccionado no tiene un tipo o estilo disponible.");
        }
        catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return null; }
    }

    public void Locate(string uniqueId, bool switchToOwnerView = true)
    {
        EnsureContext();
        var element = _document.GetElement(uniqueId);
        if (element == null) throw new InvalidOperationException("El elemento ya no existe. Actualiza los resultados.");
        var ownerViewId = element is Viewport viewport ? viewport.SheetId : element.OwnerViewId;
        if (switchToOwnerView && _document.GetElement(ownerViewId) is View view && !view.IsTemplate &&
            _uiDocument.ActiveView.Id != view.Id)
            _uiDocument.ActiveView = view;
        _uiDocument.Selection.SetElementIds(new List<ElementId> { element.Id });
        _uiDocument.ShowElements(element.Id);
    }

    private sealed class TypedElementFilter : ISelectionFilter
    {
        public bool AllowElement(Element element) => TypeChangeCatalog.SourceFor(element) != null;
        public bool AllowReference(Reference reference, XYZ position) => false;
    }

    public List<ElementOperationRow> PreviewChanges(TypeChangeConfiguration configuration)
    {
        EnsureContext();
        _changes.Clear();
        _changeConfig = null;
        _changeElements = null;
        TypeChangeStore.Validate(configuration);
        var enabledRules = configuration.Rules.Where(rule => rule.Enabled).ToList();
        var categories = enabledRules.All(rule => rule.CategoryId.HasValue)
            ? new HashSet<long>(enabledRules.Select(rule => rule.CategoryId!.Value)) : null;
        var elements = Collect(configuration, categories);
        bool viewScope = TypeChangeConfiguration.UsesViewList(configuration.Scope);
        var types = TypeChangeCatalog.Load(_document).ToLookup(option => option.Choice.CategoryId);
        var rows = new List<ElementOperationRow>();
        foreach (var element in elements)
        {
            var source = TypeChangeCatalog.SourceFor(element);
            if (source == null) continue;
            var row = NewRow(element, ChangeElementName(element, source), source.Choice.Category);
            rows.Add(row);
            row.Source = source.Label;
            row.ViewName = OwnerViewName(element, viewScope);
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
                var rule = SelectChangeRule(configuration, source, r =>
                {
                    var value = ReadRuleValue(element, source.Definition, row.ElementName, room, r);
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
                var target = ResolveTarget(types[source.Choice.CategoryId], source.Choice.Category, rule);
                row.Destination = target.Label;
                if (target.Definition.Id == source.Definition.Id)
                {
                    row.Status = "Sin cambios";
                    row.Reason = "Ya tiene el tipo de destino.";
                    continue;
                }
                if (!TypeChangeCatalog.CanAssign(element, target.Definition))
                    throw new InvalidOperationException("Revit no admite este tipo o estilo para el elemento.");
                if (element is RoomTag && room == null)
                {
                    row.Reason = string.IsNullOrEmpty(roomIssue) ? "No se pudo comprobar la habitación asociada." : roomIssue;
                    continue;
                }
                var placement = Placement.Capture(element);
                var notice = PreviewNotice(element, source.Definition, target.Definition);
                row.Status = "Por cambiar";
                row.Selected = true;
                row.Reason = DescribeRule(rule, values.TryGetValue(rule, out var read) ? read : null);
                row.Warning = notice;
                if (notice.Length > 0) row.Reason = notice + " " + row.Reason;
                if (viewScope && !element.ViewSpecific)
                {
                    // The reviewed views only located it: a model element's type changes for the whole project.
                    row.Warning = (row.Warning + " " + ModelElementNotice).Trim();
                    row.Reason = ModelElementNotice + " " + row.Reason;
                }
                _changes.Add(new PlanEntry
                {
                    Row = row, ElementUniqueId = element.UniqueId, TargetUniqueId = target.Definition.UniqueId,
                    State = ChangeState(element, source, configuration, placement), Placement = placement, Notice = notice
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
        // Freeze the reviewed batch. Navigation and highlighting must never change what will be applied.
        _changeElements = new HashSet<string>(elements.Select(element => element.UniqueId), StringComparer.Ordinal);
        return rows;
    }

    public int ApplyChanges(TypeChangeConfiguration configuration, IList<ElementOperationRow> rows)
    {
        EnsureWritable();
        TypeChangeStore.Validate(configuration);
        if (_changeConfig == null || _changeElements == null || _changeConfig != JsonConvert.SerializeObject(configuration))
            throw new InvalidOperationException("Cambió la configuración. Genere otra vista previa.");
        var selected = SelectedEntries(rows, _changes, "Por cambiar");
        if (selected.Count == 0) return 0;
        var types = TypeChangeCatalog.Load(_document).ToLookup(option => option.Choice.CategoryId);
        foreach (var entry in selected)
        {
            var element = _document.GetElement(entry.ElementUniqueId);
            if (element == null || !_changeElements.Contains(entry.ElementUniqueId))
                throw Stale(entry);
            var source = TypeChangeCatalog.SourceFor(element);
            if (source == null || entry.State != ChangeState(element, source, configuration, Placement.Capture(element)))
                throw Stale(entry);
            var room = ResolveRoom(element, out _, out _);
            var name = ChangeElementName(element, source);
            var rule = SelectChangeRule(configuration, source, r => ReadRuleValue(element, source.Definition, name, room, r)!);
            if (rule == null) throw Stale(entry);
            var target = ResolveTarget(types[source.Choice.CategoryId], source.Choice.Category, rule).Definition;
            if (target.UniqueId != entry.TargetUniqueId || !TypeChangeCatalog.CanAssign(element, target) ||
                PreviewNotice(element, source.Definition, target) != entry.Notice)
                throw Stale(entry);
        }
        ExecuteAtomic("Kebimsky · Cambiar familias y tipos", () =>
        {
            foreach (var entry in selected)
            {
                var element = _document.GetElement(entry.ElementUniqueId);
                var target = _document.GetElement(entry.TargetUniqueId);
                if (element.Pinned) element.Pinned = false;
                var newId = TypeChangeCatalog.Assign(element, target);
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
                if (final == null || target == null || TypeChangeCatalog.CurrentDefinition(final)?.Id != target.Id || !entry.Placement.Matches(final))
                    throw new InvalidOperationException("Revit no conservó el tipo, estilo, ubicación, contenido o referencia del elemento " + entry.Row.Id + ".");
            }
        });
        foreach (var entry in selected)
        {
            var final = _document.GetElement(entry.FinalUniqueId);
            entry.Row.Id = Id(final.Id);
            entry.Row.UniqueId = final.UniqueId;
            entry.Row.Status = "Cambiado";
            entry.Row.Reason = "Cambio verificado. Puede deshacerlo en Revit.";
            entry.Row.Warning = "";
            entry.Row.Selected = false;
        }
        _changeConfig = null;
        return selected.Count;
    }

    private const string ModelElementNotice = "Elemento de modelo: el cambio de tipo afecta a todo el proyecto, no solo a las vistas revisadas.";

    private string OwnerViewName(Element element, bool viewScope)
    {
        var ownerId = element is Viewport viewport ? viewport.SheetId : element.OwnerViewId;
        if (ownerId != ElementId.InvalidElementId && _document.GetElement(ownerId) is View view) return SheetViewScope.Label(view);
        return viewScope ? "Modelo (todo el proyecto)" : "";
    }

    /// <summary>Views of the sheet-based scopes, after the view-kind filter. Each sheet brings its placed views.</summary>
    private List<View> ResolveScopeViews(TypeChangeConfiguration configuration)
    {
        IEnumerable<View> roots;
        if (configuration.Scope == ElementToolScope.ActiveSheet)
        {
            if (_document.ActiveView is not ViewSheet sheet)
                throw new InvalidOperationException("Abra una lámina en Revit para usar el alcance «Lámina activa».");
            roots = new[] { sheet };
        }
        else
        {
            if (configuration.Views.Count == 0) throw new InvalidOperationException("Marque al menos una vista o lámina.");
            roots = configuration.Views.Select(uniqueId => _document.GetElement(uniqueId) as View ??
                throw new InvalidOperationException("Una de las vistas marcadas ya no existe. Actualice la lista de vistas."));
        }
        var kinds = configuration.ViewKinds.Count == 0 ? null : new HashSet<string>(configuration.ViewKinds, StringComparer.Ordinal);
        var seen = new HashSet<ElementId>();
        var result = new List<View>();
        foreach (var root in roots)
            foreach (var id in SheetViewScope.WithPlacedViews(root))
            {
                if (!seen.Add(id) || _document.GetElement(id) is not View view || !SheetViewScope.IsCollectable(_document, view)) continue;
                if (kinds == null || kinds.Contains(SheetViewScope.Kind(view))) result.Add(view);
            }
        if (result.Count == 0)
            throw new InvalidOperationException(kinds == null
                ? "El alcance no contiene vistas que permitan recopilar elementos."
                : "Ninguna vista del alcance es de los tipos de vista marcados.");
        return result;
    }

    private List<Element> Collect(TypeChangeConfiguration configuration, HashSet<long>? categories = null)
    {
        var scope = configuration.Scope;
        if (categories != null && categories.Count == 0) return new List<Element>();
        IEnumerable<Element> elements;
        if (TypeChangeConfiguration.UsesViewList(scope))
        {
            var found = new Dictionary<ElementId, Element>();
            foreach (var view in ResolveScopeViews(configuration))
            {
                using var collector = new FilteredElementCollector(_document, view.Id);
                collector.WhereElementIsNotElementType();
                if (configuration.ViewOwnedOnly) collector.WherePasses(new ElementOwnerViewFilter(view.Id));
                if (categories != null)
                    collector.WherePasses(new ElementMulticategoryFilter(categories.Select(ElementIds.FromValue).ToList()));
                foreach (var element in collector)
                {
                    if (found.ContainsKey(element.Id)) continue;
                    found.Add(element.Id, element);
                    if (found.Count > MaxElements) break;
                }
                if (found.Count > MaxElements) break;
            }
            elements = found.Values;
        }
        else if (scope == ElementToolScope.Selection)
            elements = _uiDocument.Selection.GetElementIds().Select(_document.GetElement).Where(e => e != null &&
                (categories == null || (e.Category != null && categories.Contains(ElementIds.GetValue(e.Category.Id)))));
        else
        {
            if (scope == ElementToolScope.ActiveView) ValidateView();
            using var collector = scope == ElementToolScope.ActiveView ?
                new FilteredElementCollector(_document, _document.ActiveView.Id) : new FilteredElementCollector(_document);
            collector.WhereElementIsNotElementType();
            if (categories != null)
                collector.WherePasses(new ElementMulticategoryFilter(categories.Select(ElementIds.FromValue).ToList()));
            elements = collector.Take(MaxElements + 1).ToList();
        }
        var result = elements.Take(MaxElements + 1).ToList();
        if (result.Count > MaxElements) throw new InvalidOperationException("El alcance supera 100 000 elementos. Use selección o una vista más acotada.");
        return result.OrderBy(e => ElementIds.GetValue(e.Id)).ToList();
    }

    private static TypeChangeCatalog.Option ResolveTarget(IEnumerable<TypeChangeCatalog.Option> options, string category, TypeChangeRule rule)
    {
        var matches = options.Where(option => option.Choice.Family == rule.TargetFamily &&
            option.Choice.Type == rule.TargetType).ToList();
        if (matches.Count == 0)
        {
            var family = TypeRuleEngine.Normalize(rule.TargetFamily);
            var type = TypeRuleEngine.Normalize(rule.TargetType);
            matches = options.Where(option => TypeRuleEngine.Normalize(option.Choice.Family) == family &&
                TypeRuleEngine.Normalize(option.Choice.Type) == type).ToList();
        }
        if (matches.Count != 1)
            throw new InvalidOperationException(matches.Count == 0 ?
                "El destino no está disponible en la categoría «" + category + "». Compruebe el tipo o estilo y vuelva a analizar." :
                "El destino es ambiguo en la categoría del elemento. Use los nombres exactos.");
        return matches[0];
    }

    private static TypeChangeRule? SelectChangeRule(TypeChangeConfiguration configuration, TypeChangeCatalog.Option source,
        Func<TypeChangeRule, string> readValue) =>
        TypeRuleEngine.SelectRule(configuration, source.Choice.Family, source.Choice.Type, readValue, source.Choice.CategoryId);

    private static string PreviewNotice(Element element, Element source, Element target) =>
        element is Dimension ? DimensionTextChangeChecks.PreviewNotice(element, source, target) :
        DetailSheetChangeChecks.PreviewNotice(element, source, target);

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

    private static string? ReadRuleValue(Element element, Element definition, string name, Room? room, TypeChangeRule rule)
    {
        switch (rule.Field)
        {
            case RuleField.RoomName: return RoomValue(room, BuiltInParameter.ROOM_NAME);
            case RuleField.RoomNumber: return RoomValue(room, BuiltInParameter.ROOM_NUMBER);
            case RuleField.RoomDepartment: return RoomValue(room, BuiltInParameter.ROOM_DEPARTMENT);
            case RuleField.ElementName: return name;
            case RuleField.InstanceParameter: return NamedValue(element, rule.ParameterName);
            case RuleField.TypeParameter: return NamedValue(definition, rule.ParameterName);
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

    private string ChangeElementName(Element element, TypeChangeCatalog.Option source) => element switch
    {
        Dimension or DetailCurve => source.Choice.Type,
        TextNote note => note.Text,
        Viewport viewport => _document.GetElement(viewport.ViewId)?.Name ?? source.Choice.Type,
        _ => element.Name
    };

    private string ChangeState(Element element, TypeChangeCatalog.Option source, TypeChangeConfiguration configuration, Placement placement)
    {
        var room = ResolveRoom(element, out var issue, out var unavailable);
        var name = ChangeElementName(element, source);
        // Follow exactly the evaluated rules, including preceding failed conditions; never read an unreachable rule.
        var values = new List<string?>();
        var selectedRule = SelectChangeRule(configuration, source, r =>
        {
            var value = ReadRuleValue(element, source.Definition, name, room, r);
            values.Add(value);
            return value!;
        });
        return JsonConvert.SerializeObject(new
        {
            element.UniqueId, Type = source.Definition.UniqueId, source.Choice.Family, TypeName = source.Choice.Type,
            Group = Id(element.GroupId), element.Pinned, Position = placement.Stamp,
            Room = room?.UniqueId, issue, unavailable, Values = values,
            RuleIndex = selectedRule == null ? -1 : configuration.Rules.IndexOf(selectedRule)
        });
    }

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

    private static ElementOperationRow NewRow(Element element, string? name = null, string? category = null) => new()
    {
        Id = Id(element.Id), UniqueId = element.UniqueId, ElementName = name ?? element.Name,
        Category = category ?? element.Category?.Name ?? "", Status = "Omitido", Selected = false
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

    private void EnsureContext()
    {
        if (_threadId != Thread.CurrentThread.ManagedThreadId)
            throw new InvalidOperationException("El modelo debe consultarse desde el hilo de Revit.");
        if (!_document.IsValidObject)
            throw new InvalidOperationException("El proyecto de esta ventana se cerró. Abre de nuevo la herramienta en un proyecto activo.");
        var active = new UIApplication(_document.Application).ActiveUIDocument;
        if (_document.IsFamilyDocument || _document.IsLinked || active == null || !active.Document.Equals(_document))
            throw new InvalidOperationException("Abra un proyecto activo fuera del editor de familias.");
    }

    private void EnsureWritable()
    {
        EnsureContext();
        if (_document.IsReadOnly || _document.IsModifiable)
            throw new InvalidOperationException("El proyecto debe ser editable y no tener otra transacción abierta.");
    }

    private void ExecuteAtomic(string name, Action write, Action verify, FailureDefinitionId? expectedWarning = null)
    {
        using var group = new TransactionGroup(_document, name);
        if (group.Start() != TransactionStatus.Started) throw new InvalidOperationException("No se pudo iniciar la operación.");
        try
        {
            var failures = new RejectFailures(expectedWarning);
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
        private readonly FailureDefinitionId? _expectedWarning;
        public readonly List<string> Messages = new();

        public RejectFailures(FailureDefinitionId? expectedWarning) => _expectedWarning = expectedWarning;

        public FailureProcessingResult PreprocessFailures(FailuresAccessor accessor)
        {
            bool reject = false;
            foreach (var failure in accessor.GetFailureMessages())
            {
                if (_expectedWarning != null && failure.GetSeverity() == FailureSeverity.Warning &&
                    _expectedWarning.Equals(failure.GetFailureDefinitionId()))
                {
                    accessor.DeleteWarning(failure);
                    continue;
                }

                var ids = failure.GetFailingElementIds();
                Messages.Add(failure.GetDescriptionText() +
                    (ids.Count == 0 ? "" : " ID " + string.Join(", ", ids.Select(Id)) + "."));
                reject = true;
            }
            return reject ? FailureProcessingResult.ProceedWithRollBack : FailureProcessingResult.Continue;
        }
    }

    private sealed class PlanEntry
    {
        public ElementOperationRow Row = null!;
        public string ElementUniqueId = "";
        public string TargetUniqueId = "";
        public string FinalUniqueId = "";
        public string State = "";
        public string Notice = "";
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
        private string? _ownerView;
        private int? _tagOrientation;
        private int? _leaderCondition;
        private bool? _orphaned;
        private List<TagReferencePlacement>? _tagReferences;
        private string? _annotationState;
        public string Stamp => JsonConvert.SerializeObject(new
        {
            Pinned, Point = Coordinates(_point), End = Coordinates(_end), Midpoint = Coordinates(_midpoint), Rotation = _rotation,
            Room = _roomReference, Leader = _leader, LeaderEnd = Coordinates(_leaderEnd), Elbow = Coordinates(_leaderElbow),
            OwnerView = _ownerView, Orientation = _tagOrientation, LeaderCondition = _leaderCondition, Orphaned = _orphaned,
            Annotation = _annotationState,
            References = _tagReferences?.Select(reference => new
            {
                reference.Reference, reference.Visible, End = Coordinates(reference.End), Elbow = Coordinates(reference.Elbow)
            }).ToArray()
        });
        public static Placement Capture(Element element)
        {
            var p = new Placement { Pinned = element.Pinned };
            p._annotationState = DimensionTextChangeChecks.Capture(element) ?? DetailSheetChangeChecks.Capture(element);
            if (p._annotationState != null) return p;
            if (element is RoomTag tag)
            {
                p._ownerView = Id(tag.OwnerViewId);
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
            else if (element is IndependentTag independentTag)
            {
                p._ownerView = Id(independentTag.OwnerViewId);
                p._point = independentTag.TagHeadPosition;
                p._rotation = independentTag.RotationAngle;
                p._tagOrientation = (int)independentTag.TagOrientation;
                p._orphaned = independentTag.IsOrphaned;
                p._leader = independentTag.HasLeader;
                if (independentTag.HasLeader) p._leaderCondition = (int)independentTag.LeaderEndCondition;
                p._tagReferences = new List<TagReferencePlacement>();
                foreach (var reference in independentTag.GetTaggedReferences())
                {
                    var state = new TagReferencePlacement
                    {
                        Reference = reference.ConvertToStableRepresentation(element.Document),
                        Visible = independentTag.HasLeader && independentTag.IsLeaderVisible(reference)
                    };
                    // The API does not expose an end for attached leaders; their host reference is checked instead.
                    if (state.Visible && !independentTag.IsOrphaned)
                    {
                        if (independentTag.LeaderEndCondition == LeaderEndCondition.Free)
                            state.End = independentTag.GetLeaderEnd(reference);
                        if (independentTag.HasLeaderElbow(reference))
                            state.Elbow = independentTag.GetLeaderElbow(reference);
                    }
                    p._tagReferences.Add(state);
                }
                p._tagReferences = p._tagReferences.OrderBy(reference => reference.Reference, StringComparer.Ordinal).ToList();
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
                _roomReference == other._roomReference && _leader == other._leader && Near(_leaderEnd, other._leaderEnd) && Near(_leaderElbow, other._leaderElbow) &&
                _ownerView == other._ownerView && _tagOrientation == other._tagOrientation && _leaderCondition == other._leaderCondition &&
                _orphaned == other._orphaned && _annotationState == other._annotationState && SameReferences(_tagReferences, other._tagReferences);
        }
        private sealed class TagReferencePlacement
        {
            public string Reference = "";
            public bool Visible;
            public XYZ? End;
            public XYZ? Elbow;
        }
        private static bool SameReferences(List<TagReferencePlacement>? expected, List<TagReferencePlacement>? actual)
        {
            if (expected == null || actual == null) return expected == null && actual == null;
            return expected.Count == actual.Count && expected.Zip(actual, (left, right) =>
                left.Reference == right.Reference && left.Visible == right.Visible &&
                Near(left.End, right.End) && Near(left.Elbow, right.Elbow)).All(equal => equal);
        }
        private static double[]? Coordinates(XYZ? point) => point == null ? null : new[] { point.X, point.Y, point.Z };
        private static bool Near(XYZ? a, XYZ? b) => a == null || b == null ? a == null && b == null : a.DistanceTo(b) < 1e-7;
    }
}
