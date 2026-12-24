namespace TiaMcpServer.Contracts.Hmi;

/// <summary>Read-only snapshot of one screen item's configured dynamizations.</summary>
public sealed class HmiScreenItemDynamizationListInfo
{
    public string Screen { get; set; } = string.Empty;
    public string Item { get; set; } = string.Empty;
    public string ItemType { get; set; } = string.Empty;
    public List<HmiScreenItemDynamizationInfo> Dynamizations { get; set; } = new();
    public bool IsComplete { get; set; } = true;
    public bool ProjectWasModified { get; set; }
    public List<string> Messages { get; set; } = new();
}

public sealed class HmiScreenItemDynamizationInfo
{
    public string? PropertyName { get; set; }
    public string? DynamizationType { get; set; }
    public string? Tag { get; set; }
    public string? ValueConverterType { get; set; }
    public string? MappingTableType { get; set; }
    public string? ConditionType { get; set; }
    public List<HmiDynamizationMappingEntryInfo> Entries { get; set; } = new();
}

public sealed class HmiDynamizationMappingEntryInfo
{
    public string? EntryType { get; set; }
    public string? Condition { get; set; }
    public string? Relevant { get; set; }
    public string? Value { get; set; }
}
