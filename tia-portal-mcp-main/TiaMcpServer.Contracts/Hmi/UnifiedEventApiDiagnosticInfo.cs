namespace TiaMcpServer.Contracts.Hmi;

/// <summary>Read-only inventory of Unified HMI event and system-function APIs across installed Siemens PublicAPI assemblies.</summary>
public sealed class UnifiedEventApiDiagnosticInfo
{
    public string TiaVersion { get; set; } = "Unknown";
    public string PublicApiDirectory { get; set; } = "";
    public List<string> AssembliesScanned { get; set; } = new();
    public List<string> AssemblyLoadErrors { get; set; } = new();
    public List<SiVarcTypeInfo> RelevantTypes { get; set; } = new();
    public List<string> Diagnostics { get; set; } = new();
    public int RelevantTypeCount { get; set; }
    public string? DiagnosticFilePath { get; set; }
    public bool ProjectWasModified { get; set; }
}