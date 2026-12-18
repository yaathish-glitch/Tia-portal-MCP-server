using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TiaMcpServer.Contracts.Hmi;

public sealed class HmiButtonEventInfo
{
    [Description("WinCC Unified button event. For JavaScript handlers, use 'Press' for the physical press edge (mapped to the V21 Openness Down event when available); use Tapped for a completed click. For native Function=SetTagValue, use exactly 'Press'.")]
    public string Event { get; set; } = string.Empty;
    /// <summary>JavaScript statements executed when the selected Unified HMI event fires.</summary>
    [Description("JavaScript event-handler body only. Do not use Script for native SetTagValue; use Function, TagName, and Value instead.")]
    public string Script { get; set; } = string.Empty;
    /// <summary>Optional button action. SetTagValue generates a JavaScript Tags(...).Write(...) statement on Press; InvertBitInTag uses the native system function.</summary>
    [Description("Button action name. Use 'SetTagValue' to generate a JavaScript tag write on the Press event; use 'InvertBitInTag' for the native bit-toggle function.")]
    public string? Function { get; set; }
    /// <summary>HMI tag argument for the selected system function.</summary>
    [Description("Existing HMI tag name. For SetTagValue, this is the Tag parameter.")]
    public string? TagName { get; set; }
    /// <summary>Zero-based bit index for InvertBitInTag.</summary>
    public int? BitNumber { get; set; }
    /// <summary>Value to assign when Function is SetTagValue. Accepts a JSON string, number, or boolean.</summary>
    [Description("Value written by the SetTagValue JavaScript statement. Supply a JSON number such as 1, a string, or a boolean.")]
    public System.Text.Json.JsonElement? Value { get; set; }
    /// <summary>Explicitly allow replacing a non-empty script already attached to this same event.</summary>
    [Description("Set true only when intentionally replacing an existing JavaScript handler on this event. Defaults to false; other events are preserved.")]
    public bool OverwriteExistingScript { get; set; } = false;
}

public sealed class HmiButtonBackgroundDynamizationInfo
{
    public string TagName { get; set; } = string.Empty;
    public int BitNumber { get; set; } = 0;
    public string ColorWhenBitOff { get; set; } = string.Empty;
    public string ColorWhenBitOn { get; set; } = string.Empty;
}

public sealed class HmiIoFieldPropertyChangeInfo
{
    public string Property { get; set; } = string.Empty;
    public string Mode { get; set; } = "static";
    public JsonElement? Value { get; set; }
    public string? DynamizationType { get; set; }
    public string? TagName { get; set; }
    /// <summary>Zero-based PLC tag bit used by SingleBit tag dynamization.</summary>
    public int? BitNumber { get; set; }
    /// <summary>Boolean property value when the selected bit is OFF.</summary>
    public bool? ValueWhenBitOff { get; set; }
    /// <summary>Boolean property value when the selected bit is ON.</summary>
    public bool? ValueWhenBitOn { get; set; }
}

public sealed class HmiWriteRequestInfo
{
    public string? HmiName { get; set; }
    public string? TableName { get; set; }
    public string? GroupPath { get; set; }
    public string? ScreenName { get; set; }
    public string? ItemName { get; set; }
    public string? ItemType { get; set; }
    public int? Left { get; set; }
    public int? Top { get; set; }
    public int? Width { get; set; }
    public int? Height { get; set; }
    public string? Text { get; set; }
    public string? BackgroundColor { get; set; }
    /// <summary>Optional outline color for rectangle and ellipse/circle basic shapes.</summary>
    public string? BorderColor { get; set; }
    public HmiButtonBackgroundDynamizationInfo? ButtonBackgroundDynamization { get; set; }
    public string? TagProperty { get; set; }
    public string? TagName { get; set; }
    public string? ButtonAction { get; set; }
    public List<HmiButtonEventInfo>? ButtonEvents { get; set; }
    public List<HmiIoFieldPropertyChangeInfo>? IoFieldProperties { get; set; }
    public string? NewName { get; set; }
    public string? Connection { get; set; }
    public string? PlcTag { get; set; }
    public string? DataType { get; set; }
    public string? AcquisitionCycle { get; set; }
    public string? AlarmName { get; set; }
    public string? AlarmKind { get; set; }
    public string? TriggerTag { get; set; }
    public string? TriggerMode { get; set; }
    public string? Condition { get; set; }
    public string? AlarmClass { get; set; }
    public List<HmiText>? Comment { get; set; }
    public List<HmiText>? DisplayName { get; set; }
    public List<HmiText>? EventText { get; set; }
    public List<HmiText>? InfoText { get; set; }
    public int? BitNumber { get; set; }
    public int? Priority { get; set; }
    public int? ConditionValueInt32 { get; set; }
    public double? ConditionValueDouble { get; set; }

    /// <summary>Earlier successful tag writes, supplied internally for a table delete only.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<HmiWriteTagCandidateInfo>? TagCandidates { get; set; }
}

public sealed record HmiWriteOutcomeInfo
{
    public string ObjectName { get; set; } = string.Empty;
    public List<string> AppliedProperties { get; set; } = new();
    public string? FailedProperty { get; set; }
    public string? Cleanup { get; set; }
    public string? CleanupMessage { get; set; }
}

public static class HmiCleanupStates
{
    public const string NotNeeded = "notNeeded";
    public const string Deleted = "deleted";
    public const string Failed = "failed";
}
