using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;
using TiaMcpServer.Contracts.Hmi;
using TiaMcpServer.OperationBatches;

namespace TiaMcpServer.Hmi;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class HmiWriteOperationRequest : IOperationBatchItem
{
    public string OperationId { get; set; } = string.Empty;
    public string Operation { get; set; } = string.Empty;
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
    public string? BorderColor { get; set; }
    public string? FontName { get; set; }
    public int? FontSize { get; set; }
    public bool? Italic { get; set; }
    public string? Strikethrough { get; set; }
    public bool? Underline { get; set; }
    public string? FontWeight { get; set; }
    public string? ForegroundColor { get; set; }
    public HmiButtonBackgroundDynamizationInfo? ButtonBackgroundDynamization { get; set; }
    [JsonIgnore]
    public bool InitializeButtonSingleBitMapping { get; set; }
    public string? TagProperty { get; set; }
    public string? TagName { get; set; }
    public string? ButtonAction { get; set; }
    [Description("Configure button event handlers. For native SetTagValue, use exactly { event: 'Press', function: 'SetTagValue', tagName: '<existing HMI tag>', value: 1 }. This creates the native system-function entry on the actual Press event. Never use Click left mouse button or a JavaScript Tapped handler as a substitute.")]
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
    public JsonElement? ConditionValue { get; set; }
}
