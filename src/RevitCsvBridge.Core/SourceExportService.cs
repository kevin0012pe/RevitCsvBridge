using System;
using System.Collections.Generic;
using System.Linq;

namespace RevitCsvBridge.Core
{
    public sealed class SourceExport
    {
        public ModelSourceInfo Source { get; set; } = new ModelSourceInfo();
        public ExportBundle Bundle { get; set; } = new ExportBundle();
    }

    /// <summary>Exports each source document independently, using its exact parameter identities and units.</summary>
    public static class SourceExportService
    {
        public static List<SourceExport> CreateExports(IEnumerable<SourceSnapshot> snapshots, Preset preset)
        {
            Validation.Require(snapshots != null, "No hay una lista válida de modelos seleccionados.");
            PresetStore.Validate(preset);
            var result = new List<SourceExport>();
            var models = new HashSet<string>(StringComparer.Ordinal);
            var sourceModels = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var source in snapshots)
            {
                Validation.Require(source != null && source.Source != null, "Falta la identidad de un modelo seleccionado.");
                Validation.Text(source.Source.Id, "Identificador del modelo seleccionado");
                Validation.Text(source.Source.Name, "Nombre del modelo seleccionado");
                Validation.Require(source.Source.IsAvailable, "El modelo seleccionado ya no está disponible: " + source.Source.Name);
                ExchangeService.ValidateSnapshot(source.Snapshot);
                string previousModel;
                if (sourceModels.TryGetValue(source.Source.Id, out previousModel))
                    Validation.Require(previousModel == source.Snapshot.ModelKey, "Una misma fuente identifica modelos distintos: " + source.Source.Name);
                else sourceModels.Add(source.Source.Id, source.Snapshot.ModelKey);
                // Several link placements (or aliases) can refer to the same source document.
                if (!models.Add(source.Snapshot.ModelKey)) continue;

                var localPreset = ForSource(source, preset);
                result.Add(new SourceExport
                {
                    Source = new ModelSourceInfo
                    {
                        Id = source.Source.Id, Name = source.Source.Name, Details = source.Source.Details,
                        IsHost = source.Source.IsHost, IsAvailable = source.Source.IsAvailable
                    },
                    Bundle = ExchangeService.CreateExport(source.Snapshot, localPreset)
                });
            }
            return result;
        }

        private static Preset ForSource(SourceSnapshot source, Preset preset)
        {
            var categories = new HashSet<string>(preset.CategoryKeys, StringComparer.Ordinal);
            var definitions = source.Snapshot.Elements
                .Where(e => categories.Count == 0 || categories.Contains(e.CategoryKey))
                .SelectMany(e => e.Parameters).Select(p => p.Definition)
                .GroupBy(p => p.Identity, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
            return new Preset
            {
                SchemaVersion = preset.SchemaVersion, Id = preset.Id, Name = preset.Name,
                CategoryKeys = new List<string>(preset.CategoryKeys), Delimiter = preset.Delimiter,
                EmptyCellPolicy = preset.EmptyCellPolicy,
                Columns = preset.Columns.Select(c => new ExportColumn
                {
                    Header = c.Header, Parameter = ResolveDefinition(c.Parameter, definitions, source.Source.Name, false)
                }).ToList(),
                Filter = CloneFilter(preset.Filter, definitions, source.Source.Name)
            };
        }

        private static ParameterDefinition ResolveDefinition(ParameterDefinition selected,
            Dictionary<string, List<ParameterDefinition>> definitions, string sourceName, bool filter)
        {
            List<ParameterDefinition> matches;
            if (!definitions.TryGetValue(selected.Identity, out matches)) return Validation.Clone(selected);
            var local = matches[0];
            foreach (var definition in matches)
            {
                Validation.Require(definition.Kind == selected.Kind && definition.SpecId == selected.SpecId && definition.Scope == selected.Scope,
                    "El tipo de dato o la especificación de «" + selected.Name + "» no coincide en el modelo «" + sourceName + "». Revise la selección de parámetros.");
                Validation.Require(Validation.SameDefinition(local, definition),
                    "El parámetro «" + selected.Name + "» tiene definiciones o unidades incompatibles dentro del modelo «" + sourceName + "».");
            }
            if (filter)
                Validation.Require(local.UnitId == selected.UnitId,
                    "La unidad del filtro «" + selected.Name + "» es distinta en el modelo «" + sourceName + "». Unifique las unidades o exporte ese modelo con un filtro propio.");
            return Validation.Clone(local);
        }

        private static FilterNode CloneFilter(FilterNode node,
            Dictionary<string, List<ParameterDefinition>> definitions, string sourceName)
        {
            var copy = new FilterNode { MatchAll = node.MatchAll };
            if (node.Condition != null)
            {
                var condition = node.Condition;
                copy.Condition = new FilterCondition
                {
                    Parameter = ResolveDefinition(condition.Parameter, definitions, sourceName, true),
                    Operator = condition.Operator, Value = condition.Value,
                    CaseSensitive = condition.CaseSensitive, NumericTolerance = condition.NumericTolerance
                };
            }
            else copy.Children = node.Children.Select(child => CloneFilter(child, definitions, sourceName)).ToList();
            return copy;
        }
    }
}
