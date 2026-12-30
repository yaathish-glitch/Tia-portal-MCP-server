using System.ComponentModel;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using TiaMcpServer.Contracts.Hmi;
using TiaMcpServer.Safety.Pipeline;
using TiaMcpServer.Worker;

namespace TiaMcpServer.Hmi;

/// <summary>
/// Dedicated MCP entry point for updating only the colors of an existing button BackColor Singlebit mapping.
/// </summary>
[McpServerToolType]
public sealed class HmiSetSingleBitColorMappingTool
{
    [McpServerTool(Name = "set_singlebit_color_mapping", ReadOnly = false, Destructive = true,
        OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(HmiGuardedWriteResponse))]
    [Description("Update only the Value colors of an existing WinCC Unified HMI button BackColor Singlebit mapping. Requires an existing Bool HMI tag and an already configured Singlebit mapping with exactly two rows. The worker verifies that the existing BackColor dynamization is bound to the requested tag and reads Condition/Relevant to identify OFF and ON rows. It writes and verifies only the two mapping-entry Value colors; it does not bind or rebind the tag and never writes Condition, Relevant, AlternateValue, or other mapping metadata. If the mapping or tag binding cannot be identified unambiguously, it stops without changing mapping values. Uses the guarded HMI write pipeline and does not save the project.")]
    public static Task<CallToolResult> SetSingleBitColorMapping(
        OpennessWorkerClient workerClient,
        WriteExecution execution,
        [Description("Existing WinCC Unified screen name.")] string screenName,
        [Description("Existing HMI button name on that screen.")] string itemName,
        [Description("Existing Bool HMI tag name without the tag-table prefix, for example TRIAL_1.")] string tagName,
        [Description("Zero-based tag bit index, from 0 to 63.")] int bitNumber,
        [Description("Color assigned to BackColor when the selected bit is 0, for example #00FF00.")] string colorWhenBitOff,
        [Description("Color assigned to BackColor when the selected bit is 1, for example #FF0000.")] string colorWhenBitOn,
        [Description("Optional HMI software name when the project contains multiple HMIs.")] string? hmiName = null,
        CancellationToken cancellationToken = default)
    {
        if (bitNumber is < 0 or > 63)
            throw new ArgumentOutOfRangeException(nameof(bitNumber), bitNumber, "bitNumber must be between 0 and 63.");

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
