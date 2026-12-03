using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Autodesk.Revit.DB;
using RevitCsvBridge.Core;
using ParameterDefinition = RevitCsvBridge.Core.ParameterDefinition;
using ParameterValue = RevitCsvBridge.Core.ParameterValue;
using ElementRecord = RevitCsvBridge.Core.ElementRecord;

namespace Kebimsky.Services
{
    /// <summary>Project-only Revit adapter. Construct and call on the external command's Revit thread.</summary>
    public sealed class RevitModelService : IModelGateway, ILongExportSource
    {
        public LongExportEstimate EstimateLongExport(bool selectionOnly)
        {
            EnsureHostContext();
            return new RevitLongExportService(_document).Estimate(selectionOnly);
        }

        public ILongExportSession BeginLongExport(bool selectionOnly, string csvPath)
        {
            EnsureHostContext();
            var job = new RevitLongExportService(_document).Begin(selectionOnly, csvPath);
            try { return new RevitLongExportSession(job, _document, EnsureHostContext); }
            catch { job.Dispose(); throw; }
        }

        private readonly Document _document;
        private readonly int _threadId;
        private readonly RevitParameterAccessor _parameters;
        private readonly bool _allowLinkedRead;
        private Dictionary<string, string> _listedSourceFingerprints = new Dictionary<string, string>(StringComparer.Ordinal);

        public RevitModelService(Document document) : this(document, false)
        {
        }

        internal RevitModelService(Document document, bool allowLinkedRead)
        {
            _document = document ?? throw new ArgumentNullException(nameof(document));
            _threadId = Thread.CurrentThread.ManagedThreadId;
            _parameters = new RevitParameterAccessor(document);
            _allowLinkedRead = allowLinkedRead;
            EnsureContext();
        }

        public List<ModelSourceInfo> GetSources()
        {
            var sources = ResolveSources();
            _listedSourceFingerprints = sources.ToDictionary(s => s.Info.Id, s => s.Fingerprint, StringComparer.Ordinal);
            return sources.Select(s => s.Info).ToList();
        }

        public List<CategoryInfo> GetCategoriesForSources(IEnumerable<string> sourceIds)
        {
            var sources = DistinctModelSources(ResolveSelectedSources(sourceIds));
            return sources.SelectMany(source => SourceService(source).GetCategories(sources.Count > 1))
                .GroupBy(category => category.Key, StringComparer.Ordinal).Select(group => group.First())
                .OrderBy(category => category.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        public List<SourceSnapshot> CaptureSources(IEnumerable<string> sourceIds, IEnumerable<string> categoryKeys)
        {
            var sources = DistinctModelSources(ResolveSelectedSources(sourceIds));
            if (sources.Count == 0) throw new InvalidOperationException("Seleccione al menos un modelo de origen para exportar.");
            var selectedCategories = new HashSet<string>(categoryKeys ?? Enumerable.Empty<string>(), StringComparer.Ordinal);
            var categoriesBySource = sources.ToDictionary(source => source.Info.Id,
                source => SourceService(source).GetCategories(sources.Count > 1).Select(category => category.Key).ToList(), StringComparer.Ordinal);
            if (sources.Count > 1)
            {
                var allowed = new HashSet<string>(categoriesBySource.Values.SelectMany(keys => keys), StringComparer.Ordinal);
                if (selectedCategories.Any(key => !allowed.Contains(key)))
                    throw new InvalidOperationException("Con varios modelos solo se admiten categorías integradas de Revit. Para categorías locales o importadas seleccione un único modelo; si la categoría ya no existe, actualice la lista.");
            }
            var snapshots = new List<SourceSnapshot>();
            foreach (var source in sources)
            {
                // A linked document gets its own parameter accessor and type cache; IDs are never combined across RVTs.
                var service = SourceService(source);
                var snapshot = service.NewSnapshot();
                var available = categoriesBySource[source.Info.Id];
                var included = selectedCategories.Count == 0 ? available : available.Where(selectedCategories.Contains).ToList();
                if (included.Count > 0) snapshot = service.Capture(included);
                snapshots.Add(new SourceSnapshot { Source = source.Info, Snapshot = snapshot });
            }
            return snapshots;
        }

        private List<ResolvedSource> DistinctModelSources(List<ResolvedSource> sources)
            => sources.Count <= 1 ? sources : sources.GroupBy(source => SourceService(source).GetModelKey(), StringComparer.Ordinal)
                .Select(group => group.First()).ToList();

        private RevitModelService SourceService(ResolvedSource source)
        {
            if (source.Document == null || !source.Document.IsValidObject)
                throw new InvalidOperationException("El modelo de origen «" + source.Info.Name + "» ya no está disponible. Actualice la lista de modelos.");
            return source.Info.IsHost ? this : new RevitModelService(source.Document, true);
        }

        private List<ResolvedSource> ResolveSelectedSources(IEnumerable<string> sourceIds)
        {
            var selected = new HashSet<string>(sourceIds ?? Enumerable.Empty<string>(), StringComparer.Ordinal);
            var sources = ResolveSources();
            var byId = sources.ToDictionary(source => source.Info.Id, StringComparer.Ordinal);
            foreach (var id in selected)
            {
                if (id == null || !byId.TryGetValue(id, out var source))
                    throw new InvalidOperationException("Uno de los modelos seleccionados ya no existe. Actualice la lista de modelos.");
                if (!source.Info.IsAvailable)
                    throw new InvalidOperationException("El modelo «" + source.Info.Name + "» no está disponible: " + source.Info.Details);
                if (_listedSourceFingerprints.TryGetValue(id, out var listed) && !string.Equals(listed, source.Fingerprint, StringComparison.Ordinal))
                    throw new InvalidOperationException("El origen del modelo «" + source.Info.Name + "» cambió. Actualice la lista de modelos y vuelva a analizar.");
            }
            return sources.Where(source => selected.Contains(source.Info.Id)).ToList();
        }

        private List<ResolvedSource> ResolveSources()
        {
            EnsureHostContext();
            var sources = new List<ResolvedSource>
            {
                new ResolvedSource
                {
                    Info = new ModelSourceInfo
                    {
                        Id = "host", Name = _document.Title, IsHost = true,
                        Details = string.IsNullOrWhiteSpace(_document.PathName) ? "Modelo activo; aún no guardado" : "Modelo activo · " + _document.PathName
                    },
                    Document = _document, Fingerprint = SourceFingerprint(_document)
                }
            };
            List<RevitLinkInstance> instances;
            using (var collector = new FilteredElementCollector(_document).OfClass(typeof(RevitLinkInstance)))
                instances = collector.Cast<RevitLinkInstance>().ToList();
            var byType = instances.ToLookup(instance => ElementIds.GetValue(instance.GetTypeId()));
            using (var collector = new FilteredElementCollector(_document).OfClass(typeof(RevitLinkType)))
            {
                foreach (var type in collector.Cast<RevitLinkType>().Where(type => !type.IsNestedLink).OrderBy(type => type.Name, StringComparer.CurrentCultureIgnoreCase))
                {
                    var placements = byType[ElementIds.GetValue(type.Id)].ToList();
                    var linked = placements.Select(instance => instance.GetLinkDocument()).FirstOrDefault(document => document != null && document.IsValidObject);
                    bool available = linked != null && !linked.IsFamilyDocument;
                    string path = linked?.PathName ?? "";
                    string status = "";
                    if (type.IsExternalFileReference())
                    {
                        var reference = ExternalFileUtils.GetExternalFileReference(_document, type.Id);
                        if (string.IsNullOrWhiteSpace(path))
                            path = ModelPathUtils.ConvertModelPathToUserVisiblePath(reference.GetAbsolutePath());
                        status = reference.GetLinkedFileStatus().ToString();
                    }
                    string details = placements.Count.ToString(CultureInfo.InvariantCulture) + " instancia(s) · " + (string.IsNullOrWhiteSpace(path) ? type.Name : path);
                    if (!available)
                    {
                        string reason = placements.Count == 0 ? "Sin instancias colocadas" : !RevitLinkType.IsLoaded(_document, type.Id) ? "Vínculo descargado o no encontrado" : "Documento vinculado no disponible";
                        details = reason + (status.Length == 0 ? "" : " (" + status + ")") + " · " + details;
                    }
                    sources.Add(new ResolvedSource
                    {
                        Info = new ModelSourceInfo { Id = type.UniqueId, Name = linked?.Title ?? type.Name, Details = details, IsAvailable = available },
                        Document = linked,
                        Fingerprint = available ? SourceFingerprint(linked!) : "unavailable\n" + path
                    });
                }
            }
            return sources;
        }

        private static string SourceFingerprint(Document document)
        {
            string location = document.PathName;
            if (document.IsModelInCloud)
            {
                var cloud = document.GetCloudModelPath();
                location = "cloud:" + cloud.GetProjectGUID().ToString("D") + ":" + cloud.GetModelGUID().ToString("D");
            }
            return (document.ProjectInformation?.UniqueId ?? "") + "\n" + location;
        }

        private sealed class ResolvedSource
        {
            internal ModelSourceInfo Info = new ModelSourceInfo();
            internal Document? Document;
            internal string Fingerprint = "";
        }

        public List<CategoryInfo> GetCategories() => GetCategories(false);

        private List<CategoryInfo> GetCategories(bool onlyBuiltIn)
        {
            EnsureContext();
            using (var collector = new FilteredElementCollector(_document).WhereElementIsNotElementType())
                return collector.Where(IsEligible).Select(e => e.Category)
                    .Where(category => !onlyBuiltIn || category.BuiltInCategory != BuiltInCategory.INVALID)
                    .GroupBy(c => ElementIds.GetValue(c.Id))
                    .Select(g => new CategoryInfo { Key = CategoryKey(g.First()), Name = g.First().Name, IsModel = IsModelCategory(g.First()), IsSchedulable = IsSchedulableCategory(g.First()),
                        BuiltInName = g.First().BuiltInCategory == BuiltInCategory.INVALID ? "" : g.First().BuiltInCategory.ToString() })
                    .OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        public ModelSnapshot Capture(IEnumerable<string> categoryKeys)
        {
            EnsureContext();
            var selected = new HashSet<string>(categoryKeys ?? Enumerable.Empty<string>(), StringComparer.Ordinal);
            var snapshot = NewSnapshot();
            var typeParameters = new Dictionary<long, List<ParameterValue>>();
            using (var collector = new FilteredElementCollector(_document).WhereElementIsNotElementType())
            {
                if (selected.Count > 0)
                {
                    var categoryIds = selected.Select(key => ElementIds.FromValue(long.Parse(key, CultureInfo.InvariantCulture))).ToList();
                    collector.WherePasses(new ElementMulticategoryFilter(categoryIds));
                }
                foreach (var element in collector.Where(IsEligible))
                {
                    if (selected.Count != 0 && !selected.Contains(CategoryKey(element.Category))) continue;
                    snapshot.Elements.Add(CaptureElement(element, null, typeParameters));
                }
            }
            snapshot.Elements = snapshot.Elements.OrderBy(e => long.Parse(e.Id, CultureInfo.InvariantCulture)).ToList();
            return snapshot;
        }

        public ModelSnapshot CaptureForImport(ExportManifest manifest)
        {
            EnsureHostContext();
            if (manifest == null) throw new ArgumentNullException(nameof(manifest));
            if (manifest.Columns == null || manifest.Rows == null)
                throw new FormatException("El manifiesto de la exportación está incompleto.");
            var snapshot = NewSnapshot();
            if (!string.Equals(snapshot.ModelKey, manifest.ModelKey, StringComparison.Ordinal))
                throw new InvalidOperationException("Este archivo fue exportado desde otro modelo o ubicación. Abra el modelo de origen.");
            var definitions = manifest.Columns.ToDictionary(c => c.Parameter.Identity, c => c.Parameter, StringComparer.Ordinal);
            var typeParameters = new Dictionary<long, List<ParameterValue>>();
            foreach (var row in manifest.Rows)
            {
                var element = _document.GetElement(row.UniqueId);
                // Missing/deleted rows are reported by ImportPlanner; never replace them by a numeric ID/name.
                if (element != null && IsEligible(element))
                    snapshot.Elements.Add(CaptureElement(element, definitions, typeParameters));
            }
            return snapshot;
        }

        public void EnrichTypeImpact(ImportPlan plan)
        {
            EnsureHostContext();
            if (plan == null) throw new ArgumentNullException(nameof(plan));
            var counts = CountTypeInstances(plan.Changes.Where(c => c.Parameter.Scope == ParameterScope.Type)
                .Select(c => c.OwnerUniqueId));
            foreach (var change in plan.Changes)
                change.AffectedInstances = change.Parameter.Scope == ParameterScope.Type && counts.TryGetValue(change.OwnerUniqueId, out var count)
                    ? count : 1;
        }

        public int Apply(ImportPlan plan)
        {
            EnsureHostContext();
            if (plan == null) throw new ArgumentNullException(nameof(plan));
            if (plan.Issues == null || plan.Changes == null || plan.Issues.Count != 0)
                throw new InvalidOperationException("La importación contiene errores. Corríjalos y vuelva a generar la vista previa.");
            if (plan.Changes.Count == 0) return 0;
            if (_document.IsReadOnly || _document.IsModifiable)
                throw new InvalidOperationException("El documento debe estar editable y sin otra transacción abierta para importar.");
            if (!string.Equals(GetModelKey(), plan.ModelKey, StringComparison.Ordinal))
                throw new InvalidOperationException("El modelo cambió desde la vista previa. Vuelva a validar el archivo.");

            var counts = CountTypeInstances(plan.Changes.Where(c => c.Parameter.Scope == ParameterScope.Type).Select(c => c.OwnerUniqueId));
            var uniqueTargets = new HashSet<string>(StringComparer.Ordinal);
            var assignments = new List<Assignment>();
            foreach (var change in plan.Changes)
            {
                if (change == null || change.Parameter == null)
                    throw new InvalidOperationException("La vista previa contiene un cambio incompleto.");
                if (!uniqueTargets.Add(change.OwnerUniqueId + "|" + change.Parameter.Identity))
                    throw new InvalidOperationException("La vista previa contiene asignaciones repetidas para un mismo parámetro.");
                var assignment = ValidateChange(change);
                if (change.Parameter.Scope == ParameterScope.Type &&
                    (!counts.TryGetValue(change.OwnerUniqueId, out var count) || count != change.AffectedInstances))
                    throw new InvalidOperationException("Cambió la cantidad de instancias del tipo «" + assignment.Owner.Name +
                        "». Vuelva a generar y revisar la vista previa.");
                assignments.Add(assignment);
            }

            plan.AcceptedWarnings = new List<string>();
            var failures = new ImportFailures(plan.AcceptWarnings);
            using var group = new TransactionGroup(_document, "Importar parámetros CSV");
            if (group.Start() != TransactionStatus.Started)
                throw new InvalidOperationException("Revit no pudo iniciar el grupo de importación.");
            using (var transaction = new Transaction(_document, "Importar parámetros CSV"))
            {
                if (transaction.Start() != TransactionStatus.Started)
                    throw new InvalidOperationException("Revit no pudo iniciar la transacción de importación.");
                try
                {
                    var options = transaction.GetFailureHandlingOptions();
                    options.SetFailuresPreprocessor(failures);
                    options.SetClearAfterRollback(true);
                    options.SetForcedModalHandling(true);
                    transaction.SetFailureHandlingOptions(options);
                    foreach (var assignment in assignments)
                        RevitParameterAccessor.Set(assignment.Parameter, assignment.Value);
                    _document.Regenerate();
                    foreach (var assignment in assignments)
                    {
                        // Regeneration can change formula-dependent values or invalidate owners.
                        var current = ResolveOwner(assignment.Change);
                        var parameter = _parameters.Resolve(current, assignment.Change.Parameter);
                        if (!RevitParameterAccessor.EqualsAssigned(parameter, assignment.Value))
                            throw new InvalidOperationException("Revit no conservó el valor solicitado de «" +
                                assignment.Change.Parameter.Name + "» en el elemento " + assignment.Change.ElementId + ".");
                    }
                    var status = transaction.Commit();
                    if (status != TransactionStatus.Committed || transaction.GetStatus() != TransactionStatus.Committed)
                    {
                        var detail = failures.Messages.Count == 0 ? status.ToString() : string.Join(Environment.NewLine, failures.Messages);
                        throw new InvalidOperationException("Revit no confirmó la importación. Estado: " + status + "." +
                            Environment.NewLine + detail);
                    }
                    // Commit can run model updaters. Check the final values before keeping the group.
                    foreach (var assignment in assignments)
                    {
                        var owner = ResolveOwner(assignment.Change);
                        var parameter = _parameters.Resolve(owner, assignment.Change.Parameter);
                        if (!RevitParameterAccessor.EqualsAssigned(parameter, assignment.Value))
                            throw new InvalidOperationException("Un actualizador de Revit cambió «" + assignment.Change.Parameter.Name +
                                "» al confirmar. Se revertirá toda la importación.");
                    }
                    if (group.Assimilate() != TransactionStatus.Committed)
                        throw new InvalidOperationException("Revit no confirmó el grupo de importación. Revise el estado del documento.");
                    // The preprocessor can run more than once per commit; report each warning once.
                    plan.AcceptedWarnings = failures.AcceptedWarnings.Distinct(StringComparer.Ordinal).ToList();
                    return assignments.Count;
                }
                catch (Exception error)
                {
                    if (transaction.GetStatus() == TransactionStatus.Started)
                    {
                        var rollback = transaction.RollBack();
                        if (rollback != TransactionStatus.RolledBack)
                            throw new InvalidOperationException("La importación falló y Revit no confirmó la reversión (" + rollback +
                                "). Revise el estado del documento. Causa: " + error.Message, error);
                    }
                    if (group.GetStatus() == TransactionStatus.Started && group.RollBack() != TransactionStatus.RolledBack)
                        throw new InvalidOperationException("No se pudo confirmar la reversión completa. Revise el modelo. Causa: " + error.Message, error);
                    throw;
                }
            }
        }

        private Assignment ValidateChange(ParameterChange change)
        {
            var owner = ResolveOwner(change);
            var parameter = _parameters.Resolve(owner, change.Parameter);
            var current = _parameters.Read(owner, parameter, change.Parameter.Scope, change.Parameter);
            if (current.Definition.Kind != change.Parameter.Kind ||
                !string.Equals(current.Definition.SpecId, change.Parameter.SpecId, StringComparison.Ordinal))
                throw new InvalidOperationException("Cambió el tipo de dato de «" + change.Parameter.Name + "». Vuelva a exportar.");
            if (!current.CanWrite)
                throw new InvalidOperationException("El parámetro «" + change.Parameter.Name + "» es de solo lectura.");
            if (current.HasValue != change.ExpectedHasValue ||
                !string.Equals(current.RawValue, change.ExpectedRawValue, StringComparison.Ordinal))
                throw new InvalidOperationException("El valor de «" + change.Parameter.Name + "» cambió después de la vista previa. Vuelva a validar.");
            return new Assignment
            {
                Change = change, Owner = owner, Parameter = parameter,
                Value = _parameters.ParseNewValue(current.Definition, change.NewValue)
            };
        }

        private Element ResolveOwner(ParameterChange change)
        {
            var element = _document.GetElement(change.ElementUniqueId);
            if (element == null || !IsEligible(element))
                throw new InvalidOperationException("El elemento " + change.ElementId + " ya no existe o no pertenece al alcance admitido.");
            Element? owner;
            switch (change.Parameter.Scope)
            {
                case ParameterScope.Instance: owner = element; break;
                case ParameterScope.Type: owner = _document.GetElement(element.GetTypeId()) as ElementType; break;
                default: throw new InvalidOperationException("El alcance del parámetro no es válido.");
            }
            if (owner == null || !string.Equals(owner.UniqueId, change.OwnerUniqueId, StringComparison.Ordinal))
                throw new InvalidOperationException("Cambió el propietario o el tipo del elemento " + change.ElementId + ". Vuelva a validar.");
            return owner;
        }

        internal ElementRecord CaptureElement(Element element, IReadOnlyDictionary<string, ParameterDefinition>? definitions,
            IDictionary<long, List<ParameterValue>> typeParameterCache, ISet<string>? includedIdentities = null)
        {
            var type = _document.GetElement(element.GetTypeId()) as ElementType;
            var record = new ElementRecord
            {
                UniqueId = element.UniqueId, Id = ElementIds.GetValue(element.Id).ToString(CultureInfo.InvariantCulture),
                CategoryKey = CategoryKey(element.Category), CategoryName = element.Category.Name,
                TypeUniqueId = type?.UniqueId ?? "", TypeName = type?.Name ?? "", Family = type?.FamilyName ?? ""
            };
            record.Parameters.AddRange(_parameters.ReadAll(element, ParameterScope.Instance, definitions, includedIdentities));
            if (type != null)
            {
                if (!typeParameterCache.TryGetValue(ElementIds.GetValue(type.Id), out var typeParameters))
                {
                    typeParameters = _parameters.ReadAll(type, ParameterScope.Type, definitions, includedIdentities);
                    typeParameterCache[ElementIds.GetValue(type.Id)] = typeParameters;
                }
                record.Parameters.AddRange(typeParameters);
            }
            AddVirtual(record, "$id", "ID", record.Id, includedIdentities);
            AddVirtual(record, "$uniqueId", "UniqueId", record.UniqueId, includedIdentities);
            AddVirtual(record, "$family", "Familia", record.Family, includedIdentities);
            AddVirtual(record, "$type", "Tipo", record.TypeName, includedIdentities);
            AddVirtual(record, "$category", "Categoría", record.CategoryName, includedIdentities);
            return record;
        }

        private Dictionary<string, int> CountTypeInstances(IEnumerable<string> ownerUniqueIds)
        {
            var counts = ownerUniqueIds.Distinct(StringComparer.Ordinal).ToDictionary(uid => uid, uid => 0, StringComparer.Ordinal);
            var ids = new Dictionary<long, string>();
            foreach (var uid in counts.Keys)
                if (_document.GetElement(uid) is ElementType type) ids[ElementIds.GetValue(type.Id)] = uid;
            if (ids.Count == 0) return counts;
            using (var collector = new FilteredElementCollector(_document).WhereElementIsNotElementType())
                foreach (var element in collector)
                    if (ids.TryGetValue(ElementIds.GetValue(element.GetTypeId()), out var uid)) counts[uid]++;
            return counts;
        }

        private ModelSnapshot NewSnapshot() => new ModelSnapshot { ModelKey = GetModelKey(), ModelTitle = _document.Title };

        private string GetModelKey()
        {
            string location;
            if (_document.IsModelInCloud)
            {
                var cloud = _document.GetCloudModelPath();
                location = "cloud:" + cloud.GetProjectGUID().ToString("D") + ":" + cloud.GetModelGUID().ToString("D");
            }
            else
            {
                if (string.IsNullOrWhiteSpace(_document.PathName))
                    throw new InvalidOperationException("Guarde el proyecto antes de exportar o importar parámetros.");
                var path = _document.PathName;
                if (_document.IsWorkshared)
                {
                    var central = _document.GetWorksharingCentralModelPath();
                    if (central != null && !central.Empty) path = ModelPathUtils.ConvertModelPathToUserVisiblePath(central);
                }
                // Revit Server URIs are not filesystem paths. Windows file paths are case insensitive.
                location = path.StartsWith("RSN://", StringComparison.OrdinalIgnoreCase)
                    ? path.TrimEnd('/', '\\').ToUpperInvariant()
                    : Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).ToUpperInvariant();
            }
            var project = _document.ProjectInformation;
            if (project == null) throw new InvalidOperationException("El documento no contiene información de proyecto válida.");
            using (var sha = SHA256.Create())
                return "revitcsv-v1:" + BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(project.UniqueId + "\n" + location)))
                    .Replace("-", "").ToLowerInvariant();
        }

        private void EnsureContext()
        {
            if (Thread.CurrentThread.ManagedThreadId != _threadId)
                throw new InvalidOperationException("El acceso al modelo debe ejecutarse en el hilo del comando de Revit.");
            if (!_document.IsValidObject || _document.IsFamilyDocument || (_document.IsLinked && !_allowLinkedRead))
                throw new InvalidOperationException("Abra un proyecto RVT activo. Los documentos vinculados solo se admiten como fuentes de exportación.");
        }

        private void EnsureHostContext()
        {
            EnsureContext();
            if (_allowLinkedRead || _document.IsLinked)
                throw new InvalidOperationException("La importación solo está disponible en el modelo activo. Abra el RVT de origen para importar sus parámetros.");
            var active = new Autodesk.Revit.UI.UIApplication(_document.Application).ActiveUIDocument;
            if (active == null || !active.Document.Equals(_document))
                throw new InvalidOperationException("El modelo activo cambió. Cierre la herramienta y ábrala desde el proyecto que desea utilizar.");
        }

        private static bool IsEligible(Element element) => element != null && element.IsValidObject &&
            !(element is ElementType) && !(element is RevitLinkInstance) && element.Category != null;

        // Internal categories such as <Boceto> are model-typed but never useful for parameter exchange.
        private static bool IsModelCategory(Category category) =>
            category.CategoryType == CategoryType.Model && !category.Name.StartsWith("<", StringComparison.Ordinal);

        // Revit's own list for schedules, plus sheets and views (sheet list and view list).
        private static bool IsSchedulableCategory(Category category)
        {
            if (category.BuiltInCategory == BuiltInCategory.OST_Sheets || category.BuiltInCategory == BuiltInCategory.OST_Views) return true;
            try { return ViewSchedule.IsValidCategoryForSchedule(category.Id); }
            catch (Autodesk.Revit.Exceptions.ApplicationException) { return false; }
        }

        internal static string CategoryKey(Category category) => ElementIds.GetValue(category.Id).ToString(CultureInfo.InvariantCulture);

        private static void AddVirtual(ElementRecord record, string key, string name, string text, ISet<string>? includedIdentities)
        {
            if (includedIdentities != null && !includedIdentities.Contains(ParameterScope.Instance + ":" + key)) return;
            record.Parameters.Add(new ParameterValue
            {
                Definition = new ParameterDefinition { Key = key, Name = name, Scope = ParameterScope.Instance, Kind = ValueKind.Text },
                OwnerUniqueId = record.UniqueId, RawValue = text, ExportValue = text, HasValue = true, CanWrite = false
            });
        }

        private sealed class Assignment
        {
            internal ParameterChange Change = null!;
            internal Element Owner = null!;
            internal Parameter Parameter = null!;
            internal object Value = null!;
        }

        private sealed class ImportFailures : IFailuresPreprocessor
        {
            private readonly bool _acceptWarnings;
            internal readonly List<string> Messages = new List<string>();
            internal readonly List<string> AcceptedWarnings = new List<string>();

            internal ImportFailures(bool acceptWarnings) { _acceptWarnings = acceptWarnings; }

            public FailureProcessingResult PreprocessFailures(FailuresAccessor failuresAccessor)
            {
                bool reject = false;
                foreach (var failure in failuresAccessor.GetFailureMessages())
                {
                    var text = Describe(failure);
                    // Errors always roll back. Warnings are dismissed only when the user chose so; never resolve or delete elements.
                    if (_acceptWarnings && failure.GetSeverity() == FailureSeverity.Warning)
                    {
                        failuresAccessor.DeleteWarning(failure);
                        AcceptedWarnings.Add(text);
                    }
                    else
                    {
                        reject = true;
                        Messages.Add(failure.GetSeverity() + ": " + text);
                    }
                }
                return reject ? FailureProcessingResult.ProceedWithRollBack : FailureProcessingResult.Continue;
            }

            private static string Describe(FailureMessageAccessor failure)
            {
                var ids = failure.GetFailingElementIds().Select(id => ElementIds.GetValue(id).ToString(CultureInfo.InvariantCulture)).Take(20).ToList();
                return failure.GetDescriptionText() + (ids.Count == 0 ? "" : " (ID: " + string.Join(", ", ids) + ")");
            }
        }
    }
}
