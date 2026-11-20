using System.Globalization;
using System.Threading;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Electrical;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using Kebimsky.ViewModels;
using RevitCsvBridge.Core;
using ParameterDefinition = RevitCsvBridge.Core.ParameterDefinition;
using ParameterValue = RevitCsvBridge.Core.ParameterValue;

namespace Kebimsky.Services;

/// <summary>Collects host elements and sets the native Revit selection from a modal command.</summary>
internal sealed class RevitElementSelectorService : IElementSelectorService
{
    private readonly UIDocument _uiDocument;
    private readonly Document _document;
    private readonly View _activeView;
    private readonly ViewSheet? _activeSheet;
    private readonly RevitModelService _model;
    private readonly int _threadId = Thread.CurrentThread.ManagedThreadId;
    private readonly Dictionary<ElementId, View> _views;
    private readonly Dictionary<ElementId, IReadOnlyList<SelectionCategory>> _viewCategories = new();
    private IReadOnlyList<SelectionCategory>? _projectCategories;

    internal RevitElementSelectorService(UIDocument uiDocument, string? scopeViewUniqueId = null)
    {
        _uiDocument = uiDocument;
        _document = uiDocument.Document;
        _model = new RevitModelService(_document);
        EnsureContext();
        _activeView = scopeViewUniqueId != null
            ? _document.GetElement(scopeViewUniqueId) as View ?? uiDocument.ActiveView
            : uiDocument.ActiveView;
        _activeSheet = _activeView as ViewSheet;
        var initiallySelected = new HashSet<ElementId>();
        foreach (var id in uiDocument.Selection.GetElementIds())
        {
            switch (_document.GetElement(id))
            {
                case View view: initiallySelected.Add(view.Id); break;
                case Viewport viewport: initiallySelected.Add(viewport.ViewId); break;
                case ScheduleSheetInstance schedule: initiallySelected.Add(schedule.ScheduleId); break;
                case PanelScheduleSheetInstance panel: initiallySelected.Add(panel.ScheduleId); break;
            }
        }

        using var collector = new FilteredElementCollector(_document).OfClass(typeof(View));
        _views = collector.Cast<View>()
            .Where(view => !view.IsTemplate && view is not ViewSheet { IsPlaceholder: true } &&
                FilteredElementCollector.IsViewValidForElementIteration(_document, view.Id))
            .ToDictionary(view => view.Id);
        Views = _views.Values.Select(view => new SelectionView(
            ElementIds.GetValue(view.Id), ViewLabel(view), initiallySelected.Contains(view.Id), view.UniqueId))
            .OrderBy(view => view.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(view => view.Id)
            .ToList();
    }

    public string ActiveViewName => ViewLabel(_activeView);
    public string? ActiveSheetName => _activeSheet == null ? null : ViewLabel(_activeSheet);
    public IReadOnlyList<SelectionView> Views { get; }
    internal string ScopeViewUniqueId => _activeView.UniqueId;

    public IReadOnlyList<SelectionCategory> GetCategories(SelectionScope scope, IReadOnlyCollection<long> viewIds)
    {
        EnsureContext();
        if (scope == SelectionScope.Project)
            return _projectCategories ??= ScanCategories(null);

        return ResolveViews(scope, viewIds).SelectMany(GetViewCategories)
            .GroupBy(category => category.Key, StringComparer.Ordinal)
            .Select(group => group.First())
            .OrderBy(category => category.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    public IReadOnlyList<ParameterDefinition> GetParameters(SelectionScope scope,
        IReadOnlyCollection<long> viewIds, IReadOnlyCollection<string> categoryKeys)
    {
        EnsureContext();
        var definitions = new Dictionary<string, ParameterDefinition>(StringComparer.Ordinal);
        var incompatible = new HashSet<string>(StringComparer.Ordinal);
        var typeParameters = new Dictionary<long, List<ParameterValue>>();
        var taggedParameters = new SelectorTaggedParameters();
        var seenTargets = new HashSet<(Document, ElementId)>();
        void AddDefinitions(IEnumerable<ParameterValue> values, bool tagged)
        {
            foreach (var parameter in values)
            {
                var definition = parameter.Definition;
                if (!definitions.TryGetValue(definition.Identity, out var current))
                    definitions.Add(definition.Identity, definition);
                else if (current.Kind != definition.Kind || current.SpecId != definition.SpecId ||
                    (!tagged && current.UnitId != definition.UnitId))
                    incompatible.Add(definition.Identity);
            }
        }

        var seenElements = new HashSet<ElementId>();
        foreach (var (element, _) in CollectOccurrences(scope, viewIds, categoryKeys))
        {
            if (!seenElements.Add(element.Id)) continue;
            AddDefinitions(_model.CaptureElement(element, null, typeParameters).Parameters, tagged: false);
            foreach (var target in CleanupTagInspection.GetReferencedElements(element))
            {
                if (target.Category != null && seenTargets.Add((target.Document, target.Id)))
                    AddDefinitions(taggedParameters.Read(target), tagged: true);
            }
        }

        return definitions.Values.Where(definition => !incompatible.Contains(definition.Identity))
            .OrderBy(definition => definition.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(definition => definition.Scope)
            .ThenBy(definition => definition.Key, StringComparer.Ordinal)
            .ToList();
    }

    public IReadOnlyList<SelectionMatch> FindMatches(SelectionScope scope,
        IReadOnlyCollection<long> viewIds, IReadOnlyCollection<string> categoryKeys, FilterNode filter)
    {
        EnsureContext();
        var matches = FilterEngine.CreateMatcher(filter);
        var occurrences = CollectOccurrences(scope, viewIds, categoryKeys);
        if (filter.Condition == null && filter.Children.Count == 0)
            return occurrences.Select(occurrence => CreateMatch(occurrence.Element, occurrence.View)).ToList();

        var definitions = FilterParameters(filter).ToList();
        var taggedDefinitions = definitions.Where(SelectorTaggedParameters.IsTagged).ToList();
        var identities = new HashSet<string>(definitions.Where(definition => !SelectorTaggedParameters.IsTagged(definition))
            .Select(definition => definition.Identity), StringComparer.Ordinal);
        var typeParameters = new Dictionary<long, List<ParameterValue>>();
        var taggedParameters = taggedDefinitions.Count == 0 ? null : new SelectorTaggedParameters(taggedDefinitions);
        var matchesWithoutTarget = taggedParameters == null ? matches : FilterEngine.CreateMatcher(filter, allowTaggedConditions: false);
        var results = new List<SelectionMatch>();
        var verdicts = new Dictionary<ElementId, bool>();
        foreach (var (element, view) in occurrences)
        {
            if (!verdicts.TryGetValue(element.Id, out var matched))
            {
                var record = _model.CaptureElement(element, null, typeParameters, identities);
                matched = matchesWithoutTarget(record);
                if (!matched && taggedParameters != null)
                {
                    var originalCount = record.Parameters.Count;
                    foreach (var target in CleanupTagInspection.GetReferencedElements(element))
                    {
                        if (target.Category == null) continue;
                        record.Parameters.AddRange(taggedParameters.Read(target));
                        matched = matches(record);
                        if (matched) break;
                        record.Parameters.RemoveRange(originalCount, record.Parameters.Count - originalCount);
                    }
                }
                verdicts.Add(element.Id, matched);
            }
            if (matched) results.Add(CreateMatch(element, view));
        }
        return results;
    }

    private SelectionMatch CreateMatch(Element element, View? scopedView)
    {
        var view = scopedView;
        if (view == null && element.ViewSpecific) _views.TryGetValue(element.OwnerViewId, out view);
        return new SelectionMatch(ElementIds.GetValue(element.Id), element.Category.Name,
            view == null ? null : ElementIds.GetValue(view.Id), view == null ? "Elementos de modelo" : ViewLabel(view));
    }

    public SelectionExample? PickExample()
    {
        EnsureContext();
        Reference hit;
        try
        {
            hit = _uiDocument.Selection.PickObject(ObjectType.Element, new ExampleSelectionFilter(),
                "Selecciona un elemento de ejemplo en el modelo activo.");
        }
        catch (Autodesk.Revit.Exceptions.OperationCanceledException)
        {
            return null;
        }

        var picked = _document.GetElement(hit);
        if (picked?.Category == null)
            throw new InvalidOperationException("El elemento elegido no tiene una categoría disponible.");
        var type = _document.GetElement(picked.GetTypeId()) as ElementType;
        return new SelectionExample(RevitModelService.CategoryKey(picked.Category), type?.FamilyName ?? "", type?.Name ?? "");
    }

    public void OpenView(long viewId)
    {
        EnsureContext();
        if (!_views.TryGetValue(ElementIds.FromValue(viewId), out var view) || !view.IsValidObject)
            throw new InvalidOperationException("La vista de la coincidencia ya no está disponible.");
        if (view.Id != _uiDocument.ActiveView.Id) _uiDocument.RequestViewChange(view);
    }

    public int ApplySelection(IReadOnlyCollection<long> ids, SelectionApplicationMode mode)
    {
        EnsureContext();
        if (ids.Count == 0) return 0;
        var requested = new HashSet<ElementId>(ids.Select(ElementIds.FromValue));
        var selection = _uiDocument.Selection;
        var previousIds = selection.GetElementIds();
        var previousReferences = selection.GetReferences().ToList();
        if (previousReferences.Count != 0)
        {
            var referencedElements = new HashSet<ElementId>(previousReferences.Select(reference => reference.ElementId));
            previousReferences.AddRange(CreateReferences(previousIds.Where(id => !referencedElements.Contains(id))));
        }
        void RestorePrevious()
        {
            if (previousReferences.Count > 0) selection.SetReferences(previousReferences);
            else selection.SetElementIds(previousIds);
        }

        try
        {
            switch (mode)
            {
                case SelectionApplicationMode.Replace:
                    selection.SetElementIds(requested);
                    if (!selection.GetElementIds().Any(requested.Contains))
                    {
                        RestorePrevious();
                        return 0;
                    }
                    break;
                case SelectionApplicationMode.Add:
                    if (previousReferences.Count == 0)
                    {
                        requested.UnionWith(previousIds);
                        selection.SetElementIds(requested);
                    }
                    else
                    {
                        var wholeElements = new HashSet<ElementId>(previousReferences
                            .Where(reference => IsLocalReference(reference) && reference.ElementReferenceType == ElementReferenceType.REFERENCE_TYPE_NONE)
                            .Select(reference => reference.ElementId));
                        var combined = previousReferences.Concat(CreateReferences(requested.Where(id => !wholeElements.Contains(id)))).ToList();
                        selection.SetReferences(combined);
                    }
                    break;
                case SelectionApplicationMode.Remove:
                    if (previousReferences.Count == 0)
                        selection.SetElementIds(previousIds.Where(id => !requested.Contains(id)).ToList());
                    else
                    {
                        var remaining = previousReferences.Where(reference =>
                            !IsLocalReference(reference) || !requested.Contains(reference.ElementId)).ToList();
                        if (remaining.Count == 0) selection.SetElementIds(new List<ElementId>());
                        else selection.SetReferences(remaining);
                    }
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(mode));
            }
            return CurrentSelectionCount(selection);
        }
        catch
        {
            try { RestorePrevious(); }
            catch (Exception error) { Diagnostics.Write("No se pudo restaurar la selección previa", error); }
            throw;
        }

    }

    private IEnumerable<Reference> CreateReferences(IEnumerable<ElementId> ids) =>
        ids.Select(id => _document.GetElement(id)).Where(element => element != null).Select(element => new Reference(element!));

    private static bool IsLocalReference(Reference reference) => reference.LinkedElementId == ElementId.InvalidElementId;

    private static int CurrentSelectionCount(Selection selection)
    {
        var references = selection.GetReferences().Where(reference => reference.ElementId != ElementId.InvalidElementId).ToList();
        var referencedElements = new HashSet<ElementId>(references.Select(reference => reference.ElementId));
        return references.Select(reference => (reference.ElementId, reference.LinkedElementId)).Distinct().Count() +
            selection.GetElementIds().Count(id => !referencedElements.Contains(id));
    }

    private IReadOnlyList<SelectionCategory> GetViewCategories(ElementId viewId)
    {
        if (!_viewCategories.TryGetValue(viewId, out var categories))
            _viewCategories.Add(viewId, categories = ScanCategories(viewId));
        return categories;
    }

    private IReadOnlyList<SelectionCategory> ScanCategories(ElementId? viewId)
    {
        var categories = new Dictionary<ElementId, SelectionCategory>();
        using var collector = NewCollector(viewId);
        foreach (var element in collector)
        {
            var category = element.Category;
            if (category == null || categories.ContainsKey(category.Id)) continue;
            categories.Add(category.Id, new SelectionCategory(RevitModelService.CategoryKey(category), category.Name,
                CleanupTagInspection.IsTagCategory(category)));
        }
        return categories.Values.OrderBy(category => category.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private IEnumerable<(Element Element, View? View)> CollectOccurrences(SelectionScope scope,
        IReadOnlyCollection<long> viewIds, IReadOnlyCollection<string> categoryKeys)
    {
        if (categoryKeys.Count == 0) yield break;
        var categories = new HashSet<ElementId>(categoryKeys.Select(key =>
            ElementIds.FromValue(long.Parse(key, CultureInfo.InvariantCulture))));
        IReadOnlyList<ElementId?> views;
        if (scope == SelectionScope.Project) views = new ElementId?[] { null };
        else views = ResolveViews(scope, viewIds);
        using var categoryFilter = TryCreateCategoryFilter(categories);
        foreach (var viewId in views)
        {
            var view = viewId == null ? null : _views[viewId];
            using var collector = NewCollector(viewId);
            if (categoryFilter != null) collector.WherePasses(categoryFilter);
            foreach (var element in collector)
            {
                var category = element.Category;
                if (category != null && categories.Contains(category.Id)) yield return (element, view);
            }
        }
    }

    private FilteredElementCollector NewCollector(ElementId? viewId) =>
        (viewId == null ? new FilteredElementCollector(_document) : new FilteredElementCollector(_document, viewId))
        .WhereElementIsNotElementType();

    private IReadOnlyList<ElementId> ResolveViews(SelectionScope scope, IReadOnlyCollection<long> viewIds)
    {
        switch (scope)
        {
            case SelectionScope.ActiveView:
                if (!_views.ContainsKey(_activeView.Id))
                    throw new InvalidOperationException("La vista activa no admite selección por vista. Elija otro alcance.");
                return new[] { _activeView.Id };
            case SelectionScope.ActiveSheet:
                if (_activeSheet == null)
                    throw new InvalidOperationException("Abra una lámina para usar este alcance.");
                return IncludePlacedViews(_activeSheet).ToList();
            case SelectionScope.SelectedViews:
                return viewIds.Select(ElementIds.FromValue).Select(id =>
                    _views.TryGetValue(id, out var view) ? view :
                    throw new InvalidOperationException("Una de las vistas marcadas ya no está disponible. Vuelva a abrir el selector."))
                    .SelectMany(IncludePlacedViews).Distinct().ToList();
            default:
                throw new ArgumentOutOfRangeException(nameof(scope));
        }
    }

    private IEnumerable<ElementId> IncludePlacedViews(View view)
    {
        if (_views.ContainsKey(view.Id)) yield return view.Id;
        if (view is ViewSheet sheet)
            foreach (var viewId in sheet.GetAllPlacedViews())
                if (_views.ContainsKey(viewId)) yield return viewId;
    }

    private static ElementMulticategoryFilter? TryCreateCategoryFilter(ICollection<ElementId> categoryIds)
    {
        try { return new ElementMulticategoryFilter(categoryIds); }
        catch (Autodesk.Revit.Exceptions.ArgumentException)
        {
            // Some categories exposed on elements cannot be passed to the native filter.
            return null;
        }
    }

    private static IEnumerable<ParameterDefinition> FilterParameters(FilterNode filter)
    {
        if (filter.Condition != null) yield return filter.Condition.Parameter;
        foreach (var child in filter.Children)
            foreach (var parameter in FilterParameters(child)) yield return parameter;
    }

    private sealed class ExampleSelectionFilter : ISelectionFilter
    {
        public bool AllowElement(Element element) => element.Category != null && element is not ElementType;
        public bool AllowReference(Reference reference, XYZ position) => false;
    }

    private static string ViewLabel(View view) =>
        view is ViewSheet sheet ? sheet.SheetNumber + " · " + sheet.Name : view.Title;

    private void EnsureContext()
    {
        if (_threadId != Thread.CurrentThread.ManagedThreadId)
            throw new InvalidOperationException("La selección debe ejecutarse desde el hilo de Revit.");
        if (!_document.IsValidObject || _uiDocument.Application.ActiveUIDocument?.Document.Equals(_document) != true)
            throw new InvalidOperationException("El proyecto activo cambió. Vuelva a abrir el selector.");
    }
}
