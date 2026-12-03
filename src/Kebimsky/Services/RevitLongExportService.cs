using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitCsvBridge.Core;

namespace Kebimsky.Services
{
    /// <summary>
    ///     Long-format export of every CSRT-* and COBie* parameter (instances and their types).
    ///     Read-only: it never opens a transaction and applies no filling rule.
    /// </summary>
    internal sealed class RevitLongExportService
    {
        private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
        private readonly Document _document;

        internal RevitLongExportService(Document document) { _document = document; }

        internal static bool IsExportedName(string? name) => name != null &&
            (name.StartsWith("CSRT-", StringComparison.OrdinalIgnoreCase) || name.StartsWith("COBie", StringComparison.OrdinalIgnoreCase));

        internal LongExportEstimate Estimate(bool selectionOnly)
        {
            var plan = BuildPlan(selectionOnly, null);
            return new LongExportEstimate { Instances = plan.Owners.Count(o => !o.IsType), Types = plan.Owners.Count(o => o.IsType), Rows = plan.Rows, SelectedElements = plan.Selected.Count };
        }

        /// <summary>Scans the model and returns a job that reads and writes the rows in slices.</summary>
        internal LongExportJob Begin(bool selectionOnly, string csvPath)
        {
            var context = new LongExportContext
            {
                RevitVersion = _document.Application.VersionName + " (" + _document.Application.VersionBuild + ")",
                KebimskyVersion = typeof(RevitLongExportService).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "",
                ModelFile = _document.Title, ModelPath = _document.PathName ?? "",
                Scope = selectionOnly ? "Solo la selección" : "Todo el modelo", IsWorkshared = _document.IsWorkshared
            };
            if (_document.IsWorkshared)
                context.Warn("Modelo compartido: PropietarioActual y EditablePorMi proceden de la copia local y pueden estar desactualizados si no se ha sincronizado.");
            ReadBindings(context);
            var plan = BuildPlan(selectionOnly, context);
            return new LongExportJob(csvPath, Rows(plan, context), context, plan.Rows);
        }

        /// <summary>Lists which categories each exported project or shared parameter is bound to.</summary>
        private void ReadBindings(LongExportContext context)
        {
            try
            {
                var iterator = _document.ParameterBindings.ForwardIterator();
                iterator.Reset();
                while (iterator.MoveNext())
                {
                    var definition = iterator.Key;
                    if (definition == null || !IsExportedName(definition.Name) || !(iterator.Current is ElementBinding elementBinding)) continue;
                    var internalDefinition = definition as InternalDefinition;
                    string guid = internalDefinition != null && _document.GetElement(internalDefinition.Id) is SharedParameterElement shared
                        ? shared.GuidValue.ToString("D").ToLowerInvariant() : "";
                    var binding = new LongExportBinding
                    {
                        Parametro = definition.Name, ParametroGUID = guid, EsCompartido = guid.Length > 0,
                        // Same rule as the ParametroClave column.
                        ParametroClave = guid.Length > 0 ? "shared:" + guid : "id:" + (internalDefinition == null ? "" : ElementIds.GetValue(internalDefinition.Id).ToString(Invariant)),
                        Ambito = elementBinding is TypeBinding ? LongExportWriter.TypeLabel : LongExportWriter.InstanceLabel,
                        TipoDato = definition.GetDataType()?.TypeId ?? "",
                        VariaEnGrupos = internalDefinition?.VariesAcrossGroups
                    };
                    foreach (Category category in elementBinding.Categories)
                        if (category != null)
                            binding.Categorias.Add(new LongExportBindingCategory { Id = ElementIds.GetValue(category.Id).ToString(Invariant), Nombre = category.Name ?? "" });
                    binding.Categorias.Sort((a, b) =>
                    {
                        int byName = string.CompareOrdinal(a.Nombre, b.Nombre);
                        return byName != 0 ? byName : string.CompareOrdinal(a.Id, b.Id);
                    });
                    context.Bindings.Add(binding);
                }
            }
            catch (Exception ex) when (ex is Autodesk.Revit.Exceptions.ApplicationException || ex is InvalidOperationException)
            {
                context.Warn("No se pudo leer el catálogo de vínculos de parámetros: " + ex.Message);
            }
        }

        private sealed class Owner
        {
            internal string UniqueId = "";
            internal ElementId Id = ElementId.InvalidElementId;
            internal bool IsType;
        }

        private sealed class Plan
        {
            internal List<Owner> Owners = new List<Owner>();
            internal HashSet<long> Selected = new HashSet<long>();
            internal Dictionary<long, int> InstancesByType = new Dictionary<long, int>();
            internal long Rows;
        }

        /// <summary>Finds the instances and types that carry at least one exported parameter, ordered by UniqueId.</summary>
        private Plan BuildPlan(bool selectionOnly, LongExportContext? context)
        {
            var plan = new Plan();
            var active = new UIApplication(_document.Application).ActiveUIDocument;
            if (active != null && active.Document.Equals(_document))
                foreach (var id in active.Selection.GetElementIds()) plan.Selected.Add(ElementIds.GetValue(id));
            if (selectionOnly && plan.Selected.Count == 0)
                throw new InvalidOperationException("No hay elementos seleccionados en Revit. Seleccione elementos o exporte todo el modelo.");

            var typeRows = new Dictionary<long, int>();   // exported-parameter count per type, -1 when unreadable
            var includedTypes = new HashSet<long>();
            int scanned = 0;
            using (var collector = new FilteredElementCollector(_document).WhereElementIsNotElementType())
            {
                foreach (var element in collector)
                {
                    if (element == null || !element.IsValidObject) continue;
                    long typeId = ElementIds.GetValue(element.GetTypeId());
                    if (typeId >= 0)
                    {
                        plan.InstancesByType.TryGetValue(typeId, out int instances);
                        plan.InstancesByType[typeId] = instances + 1;
                    }
                    if (selectionOnly && !plan.Selected.Contains(ElementIds.GetValue(element.Id))) continue;
                    scanned++;
                    int own = CountExported(element, context);
                    int fromType = 0;
                    if (typeId >= 0 && !typeRows.TryGetValue(typeId, out fromType))
                    {
                        var type = _document.GetElement(element.GetTypeId());
                        typeRows[typeId] = fromType = type == null ? 0 : CountExported(type, context);
                    }
                    if (own <= 0 && fromType <= 0) continue;
                    plan.Owners.Add(new Owner { UniqueId = element.UniqueId, Id = element.Id });
                    plan.Rows += Math.Max(own, 1);
                    if (fromType > 0 && includedTypes.Add(typeId))
                    {
                        var type = _document.GetElement(element.GetTypeId());
                        plan.Owners.Add(new Owner { UniqueId = type.UniqueId, Id = type.Id, IsType = true });
                        plan.Rows += fromType;
                    }
                }
            }
            if (selectionOnly)
            {
                // A selected type is exported as a type row set; the later process decides what to do with it.
                foreach (long selected in plan.Selected)
                {
                    if (includedTypes.Contains(selected) || !(_document.GetElement(ElementIds.FromValue(selected)) is ElementType type)) continue;
                    scanned++;
                    int count = CountExported(type, context);
                    if (count <= 0) continue;
                    includedTypes.Add(selected);
                    plan.Owners.Add(new Owner { UniqueId = type.UniqueId, Id = type.Id, IsType = true });
                    plan.Rows += count;
                }
            }
            if (context != null) context.ElementsScanned = scanned;
            plan.Owners.Sort((a, b) => string.CompareOrdinal(a.UniqueId, b.UniqueId));
            return plan;
        }

        private static int CountExported(Element owner, LongExportContext? context)
        {
            try
            {
                int count = 0;
                foreach (Parameter parameter in owner.Parameters)
                    if (parameter?.Definition != null && IsExportedName(parameter.Definition.Name)) count++;
                return count;
            }
            catch (Exception ex) when (ex is Autodesk.Revit.Exceptions.ApplicationException || ex is InvalidOperationException)
            {
                context?.Warn("No se pudieron leer los parámetros del elemento " + ElementIds.GetValue(owner.Id).ToString(Invariant) + ": " + ex.Message);
                return 0;
            }
        }

        private IEnumerable<LongExportRow> Rows(Plan plan, LongExportContext context)
        {
            var phases = new Dictionary<long, string>();
            foreach (var owner in plan.Owners)
            {
                List<LongExportRow> rows;
                try { rows = ReadOwner(owner, plan, phases, context); }
                catch (Exception ex) when (ex is Autodesk.Revit.Exceptions.ApplicationException || ex is InvalidOperationException)
                {
                    context.Warn("Elemento " + ElementIds.GetValue(owner.Id).ToString(Invariant) + " no exportado: " + ex.Message);
                    continue;
                }
                foreach (var row in rows) yield return row;
            }
        }

        private List<LongExportRow> ReadOwner(Owner owner, Plan plan, Dictionary<long, string> phases, LongExportContext context)
        {
            var element = _document.GetElement(owner.Id);
            if (element == null || !element.IsValidObject) throw new InvalidOperationException("ya no existe en el modelo.");
            long id = ElementIds.GetValue(element.Id);
            var type = owner.IsType ? element as ElementType : _document.GetElement(element.GetTypeId()) as ElementType;
            var category = element.Category;
            string instances = "";
            if (owner.IsType) { plan.InstancesByType.TryGetValue(id, out int count); instances = count.ToString(Invariant); }

            string phaseId = "", phaseName = "", demolished = "", groupId = "";
            if (!owner.IsType)
            {
                // PHASE_CREATED, as the source add-in reads it; empty when it does not point to a phase.
                var created = element.get_Parameter(BuiltInParameter.PHASE_CREATED);
                if (created != null && created.StorageType == StorageType.ElementId && PhaseName(created.AsElementId(), phases) is string name)
                { phaseId = ElementIds.GetValue(created.AsElementId()).ToString(Invariant); phaseName = name; }
                var removed = element.get_Parameter(BuiltInParameter.PHASE_DEMOLISHED);
                if (removed != null && removed.StorageType == StorageType.ElementId) demolished = PhaseName(removed.AsElementId(), phases) ?? "";
                if (element.GroupId != null && element.GroupId != ElementId.InvalidElementId) groupId = ElementIds.GetValue(element.GroupId).ToString(Invariant);
            }

            string workset = "", ownerName = "", editable = "";
            if (_document.IsWorkshared)
            {
                try
                {
                    workset = _document.GetWorksetTable().GetWorkset(element.WorksetId)?.Name ?? "";
                    ownerName = WorksharingUtils.GetWorksharingTooltipInfo(_document, element.Id)?.Owner ?? "";
                    editable = Bool(WorksharingUtils.GetCheckoutStatus(_document, element.Id) != CheckoutStatus.OwnedByOtherUser);
                }
                catch (Autodesk.Revit.Exceptions.ApplicationException ex)
                {
                    context.Warn("Elemento " + id.ToString(Invariant) + ": no se pudo leer el estado de trabajo compartido (" + ex.Message + ").");
                }
            }

            var rows = new List<LongExportRow>();
            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (Parameter parameter in element.Parameters)
            {
                if (parameter?.Definition == null || !IsExportedName(parameter.Definition.Name)) continue;
                var row = new LongExportRow
                {
                    UniqueId = element.UniqueId, ElementId = id.ToString(Invariant), EsTipo = owner.IsType ? LongExportWriter.TypeLabel : LongExportWriter.InstanceLabel,
                    TipoUniqueId = owner.IsType ? "" : type?.UniqueId ?? "",
                    TipoElementId = owner.IsType || type == null ? "" : ElementIds.GetValue(type.Id).ToString(Invariant),
                    CategoriaId = category == null ? "" : ElementIds.GetValue(category.Id).ToString(Invariant), CategoriaNombre = category?.Name ?? "",
                    Familia = type?.FamilyName ?? "", NombreTipo = type?.Name ?? "",
                    FaseCreacionId = phaseId, FaseCreacionNombre = phaseName, FaseDemolicionNombre = demolished, GrupoId = groupId,
                    Workset = workset, PropietarioActual = ownerName, EditablePorMi = editable,
                    ModeloArchivo = context.ModelFile, Seleccionado = Bool(plan.Selected.Contains(id)), EjemplaresDelTipo = instances,
                    Origen = owner.IsType ? LongExportWriter.TypeLabel : LongExportWriter.InstanceLabel
                };
                try { FillParameter(row, parameter); }
                catch (Exception ex) when (ex is Autodesk.Revit.Exceptions.ApplicationException || ex is InvalidOperationException)
                {
                    context.Warn("Elemento " + id.ToString(Invariant) + ", parámetro «" + parameter.Definition.Name + "» no exportado: " + ex.Message);
                    continue;
                }
                context.Seen(row.ParametroClave, row.Parametro);
                if (!keys.Add(row.ParametroClave))
                {
                    context.Warn("Elemento " + id.ToString(Invariant) + ": el parámetro «" + row.Parametro + "» aparece dos veces con la misma clave; se exportó una vez.");
                    continue;
                }
                rows.Add(row);
            }
            if (!owner.IsType && rows.Count == 0)
            {
                // Its exported parameters are all in the type: keep one row so phase, category, group and selection are not lost.
                rows.Add(new LongExportRow
                {
                    UniqueId = element.UniqueId, ElementId = id.ToString(Invariant), EsTipo = LongExportWriter.InstanceLabel,
                    TipoUniqueId = type?.UniqueId ?? "", TipoElementId = type == null ? "" : ElementIds.GetValue(type.Id).ToString(Invariant),
                    CategoriaId = category == null ? "" : ElementIds.GetValue(category.Id).ToString(Invariant), CategoriaNombre = category?.Name ?? "",
                    Familia = type?.FamilyName ?? "", NombreTipo = type?.Name ?? "",
                    FaseCreacionId = phaseId, FaseCreacionNombre = phaseName, FaseDemolicionNombre = demolished, GrupoId = groupId,
                    Workset = workset, PropietarioActual = ownerName, EditablePorMi = editable,
                    ModeloArchivo = context.ModelFile, Seleccionado = Bool(plan.Selected.Contains(id)),
                    ParametroClave = LongExportWriter.NoInstanceParametersKey, Origen = LongExportWriter.InstanceLabel,
                    StorageType = "None", TieneValor = "false"
                });
            }
            return rows.OrderBy(r => r.Parametro, StringComparer.Ordinal).ThenBy(r => r.ParametroClave, StringComparer.Ordinal).ToList();
        }

        private void FillParameter(LongExportRow row, Parameter parameter)
        {
            var definition = parameter.Definition;
            long parameterId = ElementIds.GetValue(parameter.Id);
            row.Parametro = definition.Name;
            row.EsCompartido = Bool(parameter.IsShared);
            row.ParametroGUID = parameter.IsShared ? parameter.GUID.ToString("D").ToLowerInvariant() : "";
            // Unique within the element: the shared GUID, or the id of the parameter definition in this model.
            row.ParametroClave = parameter.IsShared ? "shared:" + row.ParametroGUID : "id:" + parameterId.ToString(Invariant);
            var dataType = definition.GetDataType();
            row.StorageType = parameter.StorageType.ToString();
            row.TipoDato = dataType?.TypeId ?? "";
            row.EsSiNo = Bool(parameter.StorageType == StorageType.Integer && dataType != null && dataType == SpecTypeId.Boolean.YesNo);
            row.SoloLectura = Bool(parameter.IsReadOnly);
            row.VariaEnGrupos = definition is InternalDefinition internalDefinition ? Bool(internalDefinition.VariesAcrossGroups) : "";
            bool hasValue = parameter.HasValue;
            row.TieneValor = Bool(hasValue);
            if (parameter.StorageType == StorageType.Double && dataType != null && UnitUtils.IsMeasurableSpec(dataType))
                row.UnidadProyecto = parameter.GetUnitTypeId().TypeId;
            if (!hasValue) return;
            switch (parameter.StorageType)
            {
                case StorageType.String:
                    // Exactly as stored, including whitespace-only text.
                    row.ValorCrudo = parameter.AsString() ?? "";
                    break;
                case StorageType.Integer:
                    row.ValorCrudo = parameter.AsInteger().ToString(Invariant);
                    break;
                case StorageType.Double:
                    double number = parameter.AsDouble();
                    // Internal Revit units with round-trip precision.
                    row.ValorCrudo = number.ToString("R", Invariant);
                    if (row.UnidadProyecto.Length > 0)
                        row.ValorEnUnidadProyecto = UnitUtils.ConvertFromInternalUnits(number, parameter.GetUnitTypeId()).ToString("R", Invariant);
                    break;
                case StorageType.ElementId:
                    row.ValorCrudo = ElementIds.GetValue(parameter.AsElementId()).ToString(Invariant);
                    break;
            }
            // Display text depends on the Revit language and project units: reference only.
            row.ValorMostrado = parameter.StorageType == StorageType.String ? "" : parameter.AsValueString() ?? "";
        }

        private string? PhaseName(ElementId id, Dictionary<long, string> cache)
        {
            if (id == null || id == ElementId.InvalidElementId) return null;
            long value = ElementIds.GetValue(id);
            if (cache.TryGetValue(value, out var name)) return name.Length == 0 ? null : name;
            name = (_document.GetElement(id) as Phase)?.Name ?? "";
            cache[value] = name;
            return name.Length == 0 ? null : name;
        }

        private static string Bool(bool value) => value ? "true" : "false";
    }

    /// <summary>
    ///     Runs a long export in slices between Revit idle moments. The model must not change while its rows are
    ///     being read: a change, or closing or leaving the document, stops the export without writing the file.
    /// </summary>
    internal sealed class RevitLongExportSession : ILongExportSession
    {
        private readonly LongExportJob _job;
        private readonly Document _document;
        private readonly Autodesk.Revit.ApplicationServices.Application _application;
        private readonly Action _ensureContext;
        private bool _modelChanged, _subscribed;

        internal RevitLongExportSession(LongExportJob job, Document document, Action ensureContext)
        {
            _job = job; _document = document; _application = document.Application; _ensureContext = ensureContext;
            _application.DocumentChanged += OnDocumentChanged;
            _subscribed = true;
        }

        public double Fraction => _job.Fraction;
        public string Stage => _job.Stage;
        public long RowsWritten => _job.RowsWritten;

        private void OnDocumentChanged(object? sender, Autodesk.Revit.DB.Events.DocumentChangedEventArgs args)
        {
            if (_job.ReadingModel && args.GetDocument().Equals(_document)) _modelChanged = true;
        }

        public bool Step(int maxMilliseconds)
        {
            if (_job.ReadingModel)
            {
                if (!_document.IsValidObject) throw new InvalidOperationException("El modelo se cerró durante la exportación. No se escribió ningún archivo.");
                if (_modelChanged) throw new InvalidOperationException("El modelo cambió durante la exportación, así que se canceló y no se escribió ningún archivo. Vuelva a exportar sin editar el modelo mientras tanto.");
                _ensureContext();
            }
            return _job.Step(maxMilliseconds);
        }

        public LongExportSummary Complete() => _job.Complete();

        public void Dispose()
        {
            if (_subscribed)
            {
                _subscribed = false;
                try { _application.DocumentChanged -= OnDocumentChanged; }
                catch (Autodesk.Revit.Exceptions.ApplicationException) { }
            }
            _job.Dispose();
        }
    }
}
