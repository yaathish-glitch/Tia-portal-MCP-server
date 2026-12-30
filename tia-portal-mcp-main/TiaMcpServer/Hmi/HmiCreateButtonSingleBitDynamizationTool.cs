using System.ComponentModel;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using TiaMcpServer.Safety.Pipeline;
using TiaMcpServer.Worker;

namespace TiaMcpServer.Hmi;

/// <summary>
/// Dedicated entry point for creating a new button BackColor SingleBit dynamization
/// without overwriting an existing BackColor mapping.
/// </summary>
[McpServerToolType]
public sealed class HmiCreateButtonSingleBitDynamizationTool
{
    [McpServerTool(Name = "create_singlebit_color_mapping", ReadOnly = false,
        Destructive = true, OpenWorld = false, UseStructuredContent = true,
        OutputSchemaType = typeof(HmiGuardedWriteResponse))]
    [Description("Create a new native WinCC Unified HmiButton BackColor SingleBit color dynamization on an existing button. Resolves an existing Bool HMI tag, creates a new BackColor TagDynamization, sets MappingTable.ConditionType to Singlebit, creates the two native BitDynamizationType.SingleBit entries, assigns OFF/ON conditions and colors, and verifies Condition, Relevant and Value readback. It refuses to overwrite an existing BackColor dynamization. This targets the primary BackColor property, not AlternateBackColor. It uses the guarded HMI write pipeline and does not save the project.")]
    public static Task<CallToolResult> CreateButtonSingleBitDynamization(
        OpennessWorkerClient workerClient,
        WriteExecution execution,
        [Description("Existing WinCC Unified screen name.")] string screenName,
        [Description("Name of the existing HmiButton to configure.")] string itemName,
        [Description("Existing Bool HMI tag name. Use the tag name without its table prefix, for example TRIAL_1.")] string tagName,
        [Description("Zero-based bit index from 0 through 63.")] int bitNumber,
        [Description("Color assigned when the selected bit is 0, as #RRGGBB.")] string colorWhenBitOff,
        [Description("Color assigned when the selected bit is 1, as #RRGGBB.")] string colorWhenBitOn,
        [Description("Optional HMI software name when the project contains multiple HMIs.")] string? hmiName = null,
        CancellationToken cancellationToken = default)
    {
        if (bitNumber is < 0 or > 63)
            throw new ArgumentOutOfRangeException(nameof(bitNumber), bitNumber, "bitNumber must be between 0 and 63.");

        var operation = new HmiWriteOperationRequest
        {
            OperationId = "create-button-singlebit-color-dynamization",
            Operation = "update_screen_item",
            HmiName = hmiName,
            ScreenName = screenName,
            ItemName = itemName,
            ButtonBackgroundDynamization = new TiaMcpServer.Contracts.Hmi.HmiButtonBackgroundDynamizationInfo
            {
                TagName = tagName,
                BitNumber = bitNumber,
                ColorWhenBitOff = colorWhenBitOff,
                ColorWhenBitOn = colorWhenBitOn
            },
            InitializeButtonSingleBitMapping = true
            }
        };

        return execution.RunAsync(new HmiWriteDomain(workerClient),
            new WriteCall<HmiWriteOperationRequest>([operation], false),
            cancellationToken: cancellationToken);
    }
}
