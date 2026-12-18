namespace TiaMcpServer.Contracts.Hmi;

/// <summary>Read-only inspection result for one Unified HMI screen item.</summary>
public sealed class HmiScreenItemInspectionInfo
{
    public string Screen { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string ItemType { get; set; } = string.Empty;
    public long? Left { get; set; }
    public long? Top { get; set; }
    public long? Width { get; set; }
    public long? Height { get; set; }
    public bool? Visible { get; set; }
    public bool? Enabled { get; set; }

    /// <summary>Null when the installed V21 API does not expose a readable text property.</summary>
    public string? Text { get; set; }

    /// <summary>Null when the installed V21 API does not expose readable appearance properties.</summary>
    public string? BackgroundColor { get; set; }
    public string? BorderColor { get; set; }

    /// <summary>Native event/function configuration is reported unavailable unless a supported API is present.</summary>
    public List<string> Events { get; set; } = new();
    public List<string> UnsupportedProperties { get; set; } = new();
    public bool ProjectWasModified { get; set; }
}