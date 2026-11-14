using System.Collections.Generic;

namespace Kebimsky.TitleBlocks.Models;

/// <summary>A serializable capture of instance values from the two supported groups.</summary>
public sealed class TitleBlockSnapshot
{
    public int SchemaVersion { get; set; } = 1;
    public long SourceId { get; set; }
    public string SourceUniqueId { get; set; } = string.Empty;
    public long SourceTypeId { get; set; }
    public long OwnerViewId { get; set; }
    public string SourceFamily { get; set; } = string.Empty;
    public string SourceType { get; set; } = string.Empty;
    public string SheetNumber { get; set; } = string.Empty;
    public string SheetName { get; set; } = string.Empty;
    public string ProjectTitle { get; set; } = string.Empty;
    public string ProjectPath { get; set; } = string.Empty;
    public LocationSnapshot? Location { get; set; }
    public bool Pinned { get; set; }
    public List<ParameterSnapshot> Parameters { get; set; } = new();
    public Dictionary<string, int> Counts { get; set; } = new();
}

public sealed class ParameterSnapshot
{
    public string Name { get; set; } = string.Empty;
    public string Group { get; set; } = string.Empty;
    public string Kind { get; set; } = string.Empty;
    public string Identity { get; set; } = string.Empty;
    public string Spec { get; set; } = string.Empty;
    public int Value { get; set; }
}

public sealed class LocationSnapshot
{
    public double X { get; set; }
    public double Y { get; set; }
    public double Z { get; set; }
    public double Rotation { get; set; }
}

public sealed class TransferResult
{
    public long ElementId { get; set; }
    public long TargetTypeId { get; set; }
    public int Total { get; set; }
    public Dictionary<string, int> Counts { get; set; } = new();
    public bool Verified { get; set; }
}
