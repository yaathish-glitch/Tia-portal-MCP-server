namespace TiaMcpServer.Contracts.Hmi;

/// <summary>Parameters of one HMI read forwarded to the worker.</summary>
public class HmiQueryInfo
{
    public string? HmiName { get; set; }
    public string? Language { get; set; }
    public int? Offset { get; set; }
    public int? Limit { get; set; }
    public string? GroupPath { get; set; }
    public string? TableName { get; set; }
    public string? TagName { get; set; }
    public string? DataLogName { get; set; }
    public string? AlarmName { get; set; }
    public string? AlarmKind { get; set; }
    public string? ScreenName { get; set; }
    public string? ItemName { get; set; }
    public string? Category { get; set; }
    public string? Name { get; set; }
    public string? SnapshotId { get; set; }
}