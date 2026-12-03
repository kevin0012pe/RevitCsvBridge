using System;
using System.Collections.Generic;

namespace RevitCsvBridge.Core
{
    public interface IModelGateway
    {
        List<ModelSourceInfo> GetSources();
        List<CategoryInfo> GetCategoriesForSources(IEnumerable<string> sourceIds);
        List<SourceSnapshot> CaptureSources(IEnumerable<string> sourceIds, IEnumerable<string> categoryKeys);
        List<CategoryInfo> GetCategories();
        ModelSnapshot Capture(IEnumerable<string> categoryKeys);
        ModelSnapshot CaptureForImport(ExportManifest manifest);
        void EnrichTypeImpact(ImportPlan plan);
        int Apply(ImportPlan plan);
    }
    public enum ParameterScope { Instance, Type }
    public enum ValueKind { Text, Integer, Number, Boolean, ElementReference }
    public enum FilterOperator { Equal, NotEqual, Contains, StartsWith, Greater, GreaterOrEqual, Less, LessOrEqual, IsEmpty, HasValue, IsMissing }
    public enum EmptyCellPolicy { Keep, ClearText }
    public sealed class ModelSourceInfo
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string Details { get; set; } = "";
        public bool IsHost { get; set; }
        public bool IsAvailable { get; set; } = true;
    }
    public sealed class SourceSnapshot
    {
        public ModelSourceInfo Source { get; set; } = new ModelSourceInfo();
        public ModelSnapshot Snapshot { get; set; } = new ModelSnapshot();
    }
    public sealed class CategoryInfo
    {
        public string Key { get; set; } = "";
        public string Name { get; set; } = "";
        /// <summary>False for annotation, analytical and internal categories; used only to filter the list.</summary>
        public bool IsModel { get; set; } = true;
        /// <summary>Revit BuiltInCategory name (for example OST_Viewers); used to tell apart categories with the same name.</summary>
        public string BuiltInName { get; set; } = "";
        /// <summary>True when Revit can list the category in a schedule, sheet list or view list.</summary>
        public bool IsSchedulable { get; set; } = true;
    }
    public sealed class ParameterDefinition
    {
        public string Key { get; set; } = "";
        public string Name { get; set; } = "";
        public ParameterScope Scope { get; set; }
        public ValueKind Kind { get; set; }
        public string SpecId { get; set; } = "";
        public string UnitId { get; set; } = "";
        public string UnitLabel { get; set; } = "";
        public string Identity => Scope + ":" + Key;
    }
    public sealed class ParameterValue
    {
        public ParameterDefinition Definition { get; set; } = new ParameterDefinition();
        public string OwnerUniqueId { get; set; } = "";
        public string RawValue { get; set; } = "";
        public string ExportValue { get; set; } = "";
        public bool HasValue { get; set; }
        public bool CanWrite { get; set; }
    }
    public sealed class ElementRecord
    {
        public string UniqueId { get; set; } = "";
        public string Id { get; set; } = "";
        public string CategoryKey { get; set; } = "";
        public string CategoryName { get; set; } = "";
        public string Family { get; set; } = "";
        public string TypeName { get; set; } = "";
        public string TypeUniqueId { get; set; } = "";
        public List<ParameterValue> Parameters { get; set; } = new List<ParameterValue>();
    }
    public sealed class ModelSnapshot
    {
        public string ModelKey { get; set; } = "";
        public string ModelTitle { get; set; } = "";
        public List<ElementRecord> Elements { get; set; } = new List<ElementRecord>();
    }
    // A node is either a group (Condition == null) or a condition (Children must be empty).
    public sealed class FilterNode
    {
        public bool MatchAll { get; set; } = true;
        public List<FilterNode> Children { get; set; } = new List<FilterNode>();
        public FilterCondition Condition { get; set; }
    }
    public sealed class FilterCondition
    {
        public ParameterDefinition Parameter { get; set; } = new ParameterDefinition();
        public FilterOperator Operator { get; set; }
        public string Value { get; set; } = "";
        public bool CaseSensitive { get; set; }
        public double NumericTolerance { get; set; } = 0.000000001;
    }
    public sealed class ExportColumn
    {
        public string Header { get; set; } = "";
        public ParameterDefinition Parameter { get; set; } = new ParameterDefinition();
    }
    public sealed class Preset
    {
        public int SchemaVersion { get; set; } = 1;
        public string Id { get; set; } = Guid.NewGuid().ToString("D");
        public string Name { get; set; } = "Nuevo preset";
        public List<string> CategoryKeys { get; set; } = new List<string>();
        public FilterNode Filter { get; set; } = new FilterNode();
        public List<ExportColumn> Columns { get; set; } = new List<ExportColumn>();
        public string Delimiter { get; set; } = ",";
        public EmptyCellPolicy EmptyCellPolicy { get; set; } = EmptyCellPolicy.Keep;
    }
    public sealed class ExportCell
    {
        public string ColumnIdentity { get; set; } = "";
        public string OwnerUniqueId { get; set; } = "";
        public string RawValue { get; set; } = "";
        public string ExportValue { get; set; } = "";
        public bool HasValue { get; set; }
        public bool CanWrite { get; set; }
    }
    public sealed class ExportRow
    {
        public string UniqueId { get; set; } = "";
        public string TypeUniqueId { get; set; } = "";
        public List<ExportCell> Cells { get; set; } = new List<ExportCell>();
    }
    public sealed class ExportManifest
    {
        public int SchemaVersion { get; set; } = 1;
        public string ExportId { get; set; } = Guid.NewGuid().ToString("D");
        public string ModelKey { get; set; } = "";
        public string ModelTitle { get; set; } = "";
        public string CreatedUtc { get; set; } = DateTime.UtcNow.ToString("O");
        public string Delimiter { get; set; } = ",";
        public List<ExportColumn> Columns { get; set; } = new List<ExportColumn>();
        public List<ExportRow> Rows { get; set; } = new List<ExportRow>();
    }
    public sealed class ExportBundle
    {
        public string Csv { get; set; } = "";
        public ExportManifest Manifest { get; set; } = new ExportManifest();
    }
    public sealed class ImportIssue
    {
        public int Row { get; set; }
        public string ElementId { get; set; } = "";
        public string Column { get; set; } = "";
        public string Message { get; set; } = "";
    }
    public sealed class ParameterChange
    {
        public string ElementUniqueId { get; set; } = "";
        public string ElementId { get; set; } = "";
        public string OwnerUniqueId { get; set; } = "";
        public ParameterDefinition Parameter { get; set; } = new ParameterDefinition();
        public string Header { get; set; } = "";
        public string ExpectedRawValue { get; set; } = "";
        public bool ExpectedHasValue { get; set; }
        public string OldValue { get; set; } = "";
        public string NewValue { get; set; } = "";
        public int AffectedInstances { get; set; } = 1;
    }
    public sealed class ImportPlan
    {
        public string ModelKey { get; set; } = "";
        public List<ParameterChange> Changes { get; set; } = new List<ParameterChange>();
        public List<ImportIssue> Issues { get; set; } = new List<ImportIssue>();
        public int UnchangedCells { get; set; }
        public bool CanApply => Issues.Count == 0 && Changes.Count > 0;
        /// <summary>Apply option: dismiss new Revit warnings (never errors) instead of rolling back.</summary>
        public bool AcceptWarnings { get; set; }
        /// <summary>Filled by the adapter after a successful apply with the warnings it dismissed.</summary>
        public List<string> AcceptedWarnings { get; set; } = new List<string>();
    }
}
