using System.ComponentModel;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using TiaMcpServer.Contracts.Hmi;
using TiaMcpServer.Safety.Pipeline;
using TiaMcpServer.Worker;

namespace TiaMcpServer.Hmi;

/// <summary>
/// Dedicated MCP entry point for a button BackColor SingleBit mapping.
/// Reuses the established guarded HMI write path and Siemens Openness implementation.
/// </summary>
[McpServerToolType]
public sealed class HmiSetSingleBitColorMappingTool
{
    [McpServerTool(Name = "set_singlebit_color_mapping", ReadOnly = false, Destructive = true,
        OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(HmiGuardedWriteResponse))]
    [Description("Update only the Value colors of an existing WinCC Unified HMI button BackColor Singlebit mapping. Requires screenName, itemName, tagName (an existing Bool HMI tag), bitNumber (0-63), colorWhenBitOff and colorWhenBitOn (HTML colors such as #00FF00 and #FF0000). The existing mapping must already contain exactly two Singlebit rows whose Condition and Relevant metadata identify OFF and ON for the selected bit. The tool reads those fields but never writes Condition, Relevant, AlternateValue, or any other mapping metadata; it writes and verifies only MappingTableEntryBitmask.Value. If the existing mapping cannot be identified unambiguously, it stops without changing mapping values. Uses the guarded hmi_write pipeline and does not save the project.")]
    public static Task<CallToolResult> SetSingleBitColorMapping(
        OpennessWorkerClient workerClient,
        WriteExecution execution,
        [Description("Existing WinCC Unified screen name.")] string screenName,
        [Description("Existing HMI button name on that screen.")] string itemName,
        [Description("Existing Bool HMI tag name, including internal tags where applicable.")] string tagName,
        [Description("Zero-based tag bit index, from 0 to 63.")] int bitNumber,
        [Description("Color assigned to BackColor when the selected bit is 0, for example #00FF00.")] string colorWhenBitOff,
        [Description("Color assigned to BackColor when the selected bit is 1, for example #FF0000.")] string colorWhenBitOn,
        [Description("Optional HMI software name when the project contains multiple HMIs.")] string? hmiName = null,
        CancellationToken cancellationToken = default)
    {
        var operation = new HmiWriteOperationRequest
        {
            OperationId = "set-singlebit-color-mapping",
            Operation = "update_screen_item",
            HmiName = hmiName,
            ScreenName = screenName,
            ItemName = itemName,
            ButtonBackgroundDynamization = new HmiButtonBackgroundDynamizationInfo
            {
                TagName = tagName,
                BitNumber = bitNumber,
                ColorWhenBitOff = colorWhenBitOff,
                ColorWhenBitOn = colorWhenBitOn,
                ValueOnly = true
            }
        };

        return execution.RunAsync(new HmiWriteDomain(workerClient),
            new WriteCall<HmiWriteOperationRequest>([operation], false),
            cancellationToken: cancellationToken);
    }
}
