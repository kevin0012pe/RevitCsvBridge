using System;
using System.Collections.Generic;
using System.Linq;

namespace RevitCsvBridge.Core
{
    /// <summary>Creates a side-effect-free change set. Any issue blocks the entire plan.</summary>
    public static class ImportPlanner
    {
        private sealed class Proposal
        {
            internal string Value;
            internal int Row;
            internal string ElementId;
            internal string Header;
            internal ParameterChange Change;
        }

        public static ImportPlan Create(string csv, ExportManifest manifest, ModelSnapshot current, EmptyCellPolicy policy, bool validateModelChanges = true)
        {
            var plan = new ImportPlan { ModelKey = current?.ModelKey ?? "" };
            try
            {
                ExchangeService.ValidateManifest(manifest);
                ExchangeService.ValidateSnapshot(current);
                Validation.Require(Enum.IsDefined(typeof(EmptyCellPolicy), policy), "Política de celdas vacías no válida.");
                Validation.Require(current.ModelKey == manifest.ModelKey, "El archivo pertenece a otro modelo. Abra el documento original.");
                var table = CsvCodec.Parse(csv, Validation.Delimiter(manifest.Delimiter));
                Validation.Require(table.Count > 0, "El CSV está vacío o no tiene encabezados.");
                var header = table[0];
                var allowed = new HashSet<string>(Validation.ReservedHeaders.Concat(manifest.Columns.Select(c => c.Header)), StringComparer.Ordinal);
                var uniqueHeaders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var h in header)
                {
                    Validation.Require(uniqueHeaders.Add(h), "Encabezado ambiguo o duplicado: " + h);
                    Validation.Require(allowed.Contains(h), "Encabezado desconocido o renombrado: " + h);
                }
                foreach (var h in Validation.ReservedHeaders) Validation.Require(header.Contains(h), "Falta la columna obligatoria: " + h);
                var indexes = header.Select((h, i) => new { h, i }).ToDictionary(x => x.h, x => x.i, StringComparer.Ordinal);
                var rowsById = manifest.Rows.ToDictionary(r => r.UniqueId, StringComparer.Ordinal);
                var currentById = current.Elements.ToDictionary(e => e.UniqueId, StringComparer.Ordinal);
                var seenRows = new HashSet<string>(StringComparer.Ordinal);
                var selectedColumns = manifest.Columns.Where(c => indexes.ContainsKey(c.Header)).ToList();
                var proposals = new Dictionary<string, Proposal>(StringComparer.Ordinal);
                for (int r = 1; r < table.Count; r++)
                {
                    var fields = table[r];
                    int rowNumber = r + 1;
                    if (fields.Count != header.Count) { Issue(plan, rowNumber, "", "", "La cantidad de campos no coincide con el encabezado."); continue; }
                    string uid = fields[indexes["__UniqueId"]];
                    if (!seenRows.Add(uid)) { Issue(plan, rowNumber, uid, "__UniqueId", "El elemento aparece más de una vez en el CSV."); continue; }
                    if (fields[indexes["__ModelKey"]] != manifest.ModelKey || fields[indexes["__ExportId"]] != manifest.ExportId)
                    { Issue(plan, rowNumber, uid, "", "Los identificadores de modelo/exportación fueron modificados o pertenecen a otro archivo."); continue; }
                    ExportRow originalRow;
                    if (!rowsById.TryGetValue(uid, out originalRow)) { Issue(plan, rowNumber, uid, "__UniqueId", "El elemento no pertenece a esta exportación."); continue; }
                    ElementRecord element;
                    if (!currentById.TryGetValue(uid, out element)) { Issue(plan, rowNumber, uid, "__UniqueId", "El elemento ya no existe en el modelo."); continue; }
                    var originals = originalRow.Cells.ToDictionary(c => c.ColumnIdentity, StringComparer.Ordinal);
                    var values = element.Parameters.ToDictionary(p => p.Definition.Identity, StringComparer.Ordinal);
                    foreach (var column in selectedColumns)
                    {
                        string proposed = fields[indexes[column.Header]];
                        ExportCell baseline;
                        ParameterValue existing;
                        originals.TryGetValue(column.Parameter.Identity, out baseline);
                        values.TryGetValue(column.Parameter.Identity, out existing);
                        if (baseline == null)
                        {
                            if (proposed.Length > 0) Issue(plan, rowNumber, element.Id, column.Header, "El parámetro no existía en este elemento al exportar; no se puede asignar por nombre.");
                            else plan.UnchangedCells++;
                            continue;
                        }
                        if (existing == null) { Issue(plan, rowNumber, element.Id, column.Header, "El parámetro ya no existe en el elemento."); continue; }
                        if (!Validation.SameDefinition(existing.Definition, column.Parameter))
                        { Issue(plan, rowNumber, element.Id, column.Header, "Cambió el tipo de dato, la especificación o la unidad del parámetro."); continue; }
                        if (existing.OwnerUniqueId != baseline.OwnerUniqueId || (column.Parameter.Scope == ParameterScope.Type && element.TypeUniqueId != originalRow.TypeUniqueId))
                        { Issue(plan, rowNumber, element.Id, column.Header, "El elemento cambió de tipo o de propietario del parámetro."); continue; }
                        if (validateModelChanges && (existing.RawValue != baseline.RawValue || existing.HasValue != baseline.HasValue))
                        { Issue(plan, rowNumber, element.Id, column.Header, "El valor del modelo cambió desde la exportación; vuelva a exportar."); continue; }
                        try
                        {
                            string exported = baseline.HasValue ? Validation.Normalize(baseline.ExportValue, column.Parameter.Kind) : "";
                            string original = validateModelChanges ? exported : existing.HasValue ? Validation.Normalize(existing.ExportValue, column.Parameter.Kind) : "";
                            bool canWrite = baseline.CanWrite && existing.CanWrite && column.Parameter.Kind != ValueKind.ElementReference && !column.Parameter.Key.StartsWith("$", StringComparison.Ordinal);
                            // Read-only columns describe the export; unchanged CSV values must not restore stale metadata.
                            string reference = !validateModelChanges && !canWrite ? exported : original;
                            string target;
                            if (proposed.Length == 0 && (policy == EmptyCellPolicy.Keep || reference.Length == 0)) target = reference;
                            else if (proposed.Length == 0)
                            {
                                Validation.Require(column.Parameter.Kind == ValueKind.Text, "Solo se pueden vaciar parámetros de texto; para números indique un valor o elija conservar vacíos.");
                                target = "";
                            }
                            else target = Validation.Normalize(proposed, column.Parameter.Kind);
                            if (!validateModelChanges && !canWrite)
                            {
                                Validation.Require(string.Equals(target, exported, StringComparison.Ordinal), "El parámetro es de solo lectura o no admite importación.");
                                target = original;
                            }
                            bool changed = !string.Equals(target, original, StringComparison.Ordinal);
                            Validation.Require(!changed || canWrite, "El parámetro es de solo lectura o no admite importación.");
                            var proposal = new Proposal { Value = target, Row = rowNumber, ElementId = element.Id, Header = column.Header };
                            if (changed)
                            {
                                proposal.Change = new ParameterChange
                                {
                                    ElementUniqueId = element.UniqueId, ElementId = element.Id, OwnerUniqueId = existing.OwnerUniqueId,
                                    Parameter = Validation.Clone(column.Parameter), Header = column.Header, ExpectedRawValue = existing.RawValue,
                                    ExpectedHasValue = existing.HasValue, OldValue = validateModelChanges ? baseline.ExportValue : existing.ExportValue, NewValue = target
                                };
                            }
                            else plan.UnchangedCells++;
                            string key = existing.OwnerUniqueId + "\0" + column.Parameter.Identity;
                            Proposal previous;
                            if (proposals.TryGetValue(key, out previous))
                            {
                                if (!string.Equals(previous.Value, target, StringComparison.Ordinal))
                                    Issue(plan, rowNumber, element.Id, column.Header, "Asignaciones incompatibles al mismo parámetro de tipo; la fila " + previous.Row + " propone otro valor (incluido conservar el original).");
                            }
                            else proposals.Add(key, proposal);
                        }
                        catch (FormatException ex) { Issue(plan, rowNumber, element.Id, column.Header, ex.Message); }
                    }
                }
                plan.Changes = proposals.Values.Where(p => p.Change != null).Select(p => p.Change)
                    .OrderBy(c => c.OwnerUniqueId, StringComparer.Ordinal).ThenBy(c => c.Parameter.Identity, StringComparer.Ordinal).ToList();
            }
            catch (FormatException ex) { Issue(plan, 0, "", "", ex.Message); }
            return plan;
        }
        private static void Issue(ImportPlan plan, int row, string id, string column, string message)
        {
            if (plan.Issues.Count >= 1000) return;
            if (plan.Issues.Count == 999) message = "Se alcanzó el límite de 1000 errores. Corrija el archivo y vuelva a validar.";
            plan.Issues.Add(new ImportIssue { Row = row, ElementId = id, Column = column, Message = message });
        }
    }
}
