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
    public HmiMappingEntryApiInfo Api { get; set; } = new();
}

/// <summary>Read-only CLR/API metadata for a live mapping entry; no engineering members are invoked.</summary>
public sealed class HmiMappingEntryApiInfo
{
    public string? RuntimeType { get; set; }
    public string? BaseType { get; set; }
    public List<string> Interfaces { get; set; } = new();
    public List<HmiMappingEntryPropertyInfo> Properties { get; set; } = new();
    public List<string> PublicMethods { get; set; } = new();
    public string? ValueReadStatus { get; set; }
    public string? ValuePropertyType { get; set; }
    public bool? ValueCanRead { get; set; }
    public bool? ValueCanWrite { get; set; }
    public string? ValueSetterVisibility { get; set; }
    public string? ValueRuntimeType { get; set; }
    public string? ValueSetterParameterType { get; set; }
    public string? ValueGetterReadStatus { get; set; }
}

public sealed class HmiMappingEntryPropertyInfo
{
    public string Name { get; set; } = string.Empty;
    public string? PropertyType { get; set; }
    public bool CanRead { get; set; }
    public bool CanWrite { get; set; }
    public string? GetterVisibility { get; set; }
    public string? SetterVisibility { get; set; }
}
