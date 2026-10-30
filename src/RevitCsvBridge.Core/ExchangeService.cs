using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace RevitCsvBridge.Core
{
    public static class ExchangeService
    {
        public static ExportBundle CreateExport(ModelSnapshot snapshot, Preset preset)
        {
            PresetStore.Validate(preset);
            ValidateSnapshot(snapshot);
            var manifest = new ExportManifest { ModelKey = snapshot.ModelKey, ModelTitle = snapshot.ModelTitle, Delimiter = preset.Delimiter, Columns = preset.Columns.Select(Validation.Clone).ToList() };
            var rows = new List<IEnumerable<string>> { Validation.ReservedHeaders.Concat(manifest.Columns.Select(c => c.Header)).ToList() };
            var categories = new HashSet<string>(preset.CategoryKeys, StringComparer.Ordinal);
            foreach (var element in snapshot.Elements)
            {
                if (categories.Count > 0 && !categories.Contains(element.CategoryKey)) continue;
                if (!FilterEngine.MatchNode(element, preset.Filter)) continue;
                Validation.Require(manifest.Rows.Count < Validation.MaxRows, "La exportación supera 100 000 elementos; acote las categorías o filtros.");
                var exportRow = new ExportRow { UniqueId = element.UniqueId, TypeUniqueId = element.TypeUniqueId };
                var values = new List<string> { element.UniqueId, snapshot.ModelKey, manifest.ExportId };
                var parameters = element.Parameters.ToDictionary(p => p.Definition.Identity, StringComparer.Ordinal);
                foreach (var column in manifest.Columns)
                {
                    ParameterValue parameter;
                    if (!parameters.TryGetValue(column.Parameter.Identity, out parameter)) { values.Add(""); continue; }
                    Validation.Require(Validation.SameDefinition(parameter.Definition, column.Parameter), "El parámetro cambió de tipo o unidad; actualice la columna: " + column.Header);
                    string exported = parameter.HasValue ? Validation.Normalize(parameter.ExportValue, parameter.Definition.Kind) : "";
                    values.Add(exported);
                    exportRow.Cells.Add(new ExportCell { ColumnIdentity = column.Parameter.Identity, OwnerUniqueId = parameter.OwnerUniqueId,
                        RawValue = parameter.RawValue, ExportValue = exported, HasValue = parameter.HasValue,
                        CanWrite = parameter.CanWrite && parameter.Definition.Kind != ValueKind.ElementReference && !parameter.Definition.Key.StartsWith("$", StringComparison.Ordinal) });
                }
                manifest.Rows.Add(exportRow); rows.Add(values);
            }
            ValidateManifest(manifest);
            return new ExportBundle { Manifest = manifest, Csv = CsvCodec.Write(rows, Validation.Delimiter(preset.Delimiter)) };
        }

        public static void Save(string csvPath, ExportBundle bundle)
        {
            if (bundle == null) throw new ArgumentNullException(nameof(bundle));
            ValidateManifest(bundle.Manifest);
            CsvCodec.Parse(bundle.Csv, Validation.Delimiter(bundle.Manifest.Delimiter));
            string csv = Path.GetFullPath(csvPath), sidecar = Path.ChangeExtension(csv, ".revitcsv.json");
            Validation.Require(!string.Equals(csv, sidecar, StringComparison.OrdinalIgnoreCase), "Seleccione un nombre con extensión .csv.");
            string suffix = "." + Guid.NewGuid().ToString("N");
            var destinations = new[] { csv, sidecar };
            var temporary = destinations.Select(p => p + suffix + ".tmp").ToArray();
            var backups = destinations.Select(p => p + suffix + ".bak").ToArray();
            var existed = destinations.Select(File.Exists).ToArray();
            var replaced = new bool[2];
            bool rollbackFailed = false;
            try
            {
                File.WriteAllText(temporary[0], bundle.Csv, new UTF8Encoding(true));
                File.WriteAllText(temporary[1], JsonFiles.Write(bundle.Manifest), new UTF8Encoding(false));
                for (int i = 0; i < 2; i++) if (existed[i]) File.Copy(destinations[i], backups[i], false);
                for (int i = 0; i < 2; i++)
                {
                    if (existed[i]) File.Replace(temporary[i], destinations[i], null);
                    else File.Move(temporary[i], destinations[i]);
                    replaced[i] = true;
                }
            }
            catch (Exception original)
            {
                var rollbackErrors = new List<Exception>();
                for (int i = 1; i >= 0; i--)
                {
                    if (!replaced[i]) continue;
                    try
                    {
                        if (existed[i]) File.Copy(backups[i], destinations[i], true);
                        else File.Delete(destinations[i]);
                    }
                    catch (Exception ex) { rollbackErrors.Add(ex); }
                }
                rollbackFailed = rollbackErrors.Count > 0;
                if (rollbackFailed)
                {
                    rollbackErrors.Insert(0, original);
                    throw new AggregateException("No se pudo restaurar el par CSV/JSON. Conserve los archivos .bak: " + string.Join(", ", backups), rollbackErrors);
                }
                throw;
            }
            finally
            {
                foreach (var path in temporary) TryDelete(path);
                if (!rollbackFailed) foreach (var path in backups) TryDelete(path);
            }
        }
        private static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        public static ExportManifest LoadManifest(string csvPath)
        {
            var manifest = JsonFiles.Read<ExportManifest>(Path.ChangeExtension(csvPath, ".revitcsv.json"), 128 * 1024 * 1024,
                "SchemaVersion", "ExportId", "ModelKey", "ModelTitle", "CreatedUtc", "Delimiter", "Columns", "Rows");
            ValidateManifest(manifest);
            return manifest;
        }
        internal static void ValidateSnapshot(ModelSnapshot snapshot)
        {
            Validation.Require(snapshot != null && snapshot.Elements != null, "No hay una instantánea válida del modelo.");
            Validation.Text(snapshot.ModelKey, "Identificador del modelo");
            Validation.Text(snapshot.ModelTitle, "Título del modelo", 4096, true);
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var element in snapshot.Elements)
            {
                Validation.Require(element != null && element.Parameters != null, "Elemento o lista de parámetros nulos.");
                Validation.Text(element.UniqueId, "UniqueId de elemento");
                Validation.Require(ids.Add(element.UniqueId), "UniqueId de elemento duplicado: " + element.UniqueId);
                Validation.Text(element.TypeUniqueId, "UniqueId del tipo", 4096, true);
                var parameters = new HashSet<string>(StringComparer.Ordinal);
                foreach (var parameter in element.Parameters)
                {
                    Validation.Require(parameter != null, "Valor de parámetro nulo.");
                    Validation.Definition(parameter.Definition);
                    Validation.Require(parameters.Add(parameter.Definition.Identity), "Identificador de parámetro duplicado: " + parameter.Definition.Identity);
                    Validation.Text(parameter.OwnerUniqueId, "Propietario del parámetro");
                    Validation.Require(parameter.OwnerUniqueId == (parameter.Definition.Scope == ParameterScope.Instance ? element.UniqueId : element.TypeUniqueId), "El propietario no corresponde al ámbito del parámetro.");
                    Validation.Text(parameter.RawValue, "Valor original", Validation.MaxFieldLength, true);
                    Validation.Text(parameter.ExportValue, "Valor exportable", Validation.MaxFieldLength, true);
                }
            }
        }
        internal static void ValidateManifest(ExportManifest manifest)
        {
            Validation.Require(manifest != null && manifest.SchemaVersion == 1, "Versión de manifiesto no admitida; se requiere la versión 1.");
            Guid exportId;
            Validation.Require(Guid.TryParseExact(manifest.ExportId, "D", out exportId) && exportId != Guid.Empty, "ExportId no válido.");
            Validation.Text(manifest.ModelKey, "Identificador del modelo");
            Validation.Text(manifest.ModelTitle, "Título del modelo", 4096, true);
            DateTimeOffset date;
            Validation.Require(DateTimeOffset.TryParseExact(manifest.CreatedUtc, "O", CultureInfo.InvariantCulture, DateTimeStyles.None, out date), "Fecha de exportación no válida.");
            Validation.Delimiter(manifest.Delimiter);
            Validation.Columns(manifest.Columns);
            Validation.Require(manifest.Rows != null && manifest.Rows.Count <= Validation.MaxRows, "Filas nulas o demasiadas filas en el manifiesto.");
            var columns = manifest.Columns.ToDictionary(c => c.Parameter.Identity, StringComparer.Ordinal);
            var ids = new HashSet<string>(StringComparer.Ordinal);
            var owners = new Dictionary<string, ExportCell>(StringComparer.Ordinal);
            foreach (var row in manifest.Rows)
            {
                Validation.Require(row != null && row.Cells != null && row.Cells.Count <= columns.Count, "Fila/celdas del manifiesto no válidas.");
                Validation.Text(row.UniqueId, "UniqueId de fila");
                Validation.Text(row.TypeUniqueId, "UniqueId del tipo", 4096, true);
                Validation.Require(ids.Add(row.UniqueId), "UniqueId duplicado en el manifiesto: " + row.UniqueId);
                var cells = new HashSet<string>(StringComparer.Ordinal);
                foreach (var cell in row.Cells)
                {
                    Validation.Require(cell != null && cell.ColumnIdentity != null && columns.ContainsKey(cell.ColumnIdentity), "Celda con columna desconocida.");
                    Validation.Require(cells.Add(cell.ColumnIdentity), "Celda repetida en una fila.");
                    var column = columns[cell.ColumnIdentity];
                    Validation.Text(cell.OwnerUniqueId, "Propietario de celda");
                    Validation.Require(cell.OwnerUniqueId == (column.Parameter.Scope == ParameterScope.Instance ? row.UniqueId : row.TypeUniqueId), "El propietario de la celda no coincide con el elemento/tipo exportado.");
                    Validation.Text(cell.RawValue, "Valor original", Validation.MaxFieldLength, true);
                    Validation.Text(cell.ExportValue, "Valor exportado", Validation.MaxFieldLength, true);
                    if (cell.HasValue) Validation.Normalize(cell.ExportValue, column.Parameter.Kind);
                    else Validation.Require(cell.ExportValue.Length == 0, "Una celda sin valor debe exportarse vacía.");
                    Validation.Require(!cell.CanWrite || (column.Parameter.Kind != ValueKind.ElementReference && !column.Parameter.Key.StartsWith("$", StringComparison.Ordinal)), "Una columna de referencia/sistema no puede ser editable.");
                    string ownerKey = cell.OwnerUniqueId + "\0" + cell.ColumnIdentity;
                    ExportCell previous;
                    if (owners.TryGetValue(ownerKey, out previous))
                        Validation.Require(previous.RawValue == cell.RawValue && previous.HasValue == cell.HasValue && previous.ExportValue == cell.ExportValue && previous.CanWrite == cell.CanWrite, "Valores originales incompatibles para un mismo parámetro de tipo.");
                    else owners.Add(ownerKey, cell);
                }
            }
        }
    }
}
