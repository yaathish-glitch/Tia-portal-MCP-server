namespace TiaMcpServer.Contracts.Hmi;

/// <summary>Read-only runtime inspection of the installed SiVArc Openness API.</summary>
public sealed class SiVarcDiagnosticInfo
{
    public string TiaVersion { get; set; } = "Unknown";
    public string? ProjectName { get; set; }
    public string? HmiName { get; set; }
    public string? ScreenName { get; set; }
    public string? ScreenItemName { get; set; }
    public string? ScreenItemType { get; set; }
    public SiVarcAssemblyInfo Assembly { get; set; } = new();
    public List<string> SearchDirectories { get; set; } = new();
    public List<SiVarcTypeInfo> Types { get; set; } = new();
    public List<string> Diagnostics { get; set; } = new();
    public bool ProjectWasModified { get; set; }
}
public sealed class SiVarcAssemblyInfo
{
    public bool Found { get; set; }
    public string? FullName { get; set; }
    public string? Location { get; set; }
    public string? LoadError { get; set; }
}
public sealed class SiVarcTypeInfo
{
    public string TypeName { get; set; } = "";
    public string? AssemblyName { get; set; }
    public List<string> Interfaces { get; set; } = new();
    public List<string> Constructors { get; set; } = new();
    public List<string> Methods { get; set; } = new();
    public List<string> Properties { get; set; } = new();
    public List<string> EnumValues { get; set; } = new();
}