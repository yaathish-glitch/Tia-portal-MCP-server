using System.ComponentModel;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using TiaMcpServer.Safety.Pipeline;
using TiaMcpServer.Worker;

namespace TiaMcpServer.Hmi;

/// <summary>
/// Dedicated, single-purpose native Unified Text creation tool.
/// It deliberately routes through the existing guarded HMI write pipeline so project
/// resolution, worker dispatch, execution reporting, and authorization remain shared.
/// </summary>
[McpServerToolType]
public sealed class HmiCreateTextTool
{
    [McpServerTool(Name = "hmi_create_text", ReadOnly = false, Destructive = true,
        OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(HmiGuardedWriteResponse))]
    [Description("Create one native static Text object (HmiText in Siemens.Engineering.HmiUnified.UI.Shapes) on an existing WinCC Unified screen. This is NOT a TextBox, IO field, or Button. Required: screenName, itemName, text, left, top, width, height. Optional hmiName selects the HMI when multiple HMIs exist. Uses the existing guarded HMI write pipeline and saves the engineering project using the same behavior as create_screen_item. Does not save as a separate file, download, or control a device.")]
    public static Task<CallToolResult> CreateText(
        OpennessWorkerClient workerClient,
        WriteExecution execution,
        [Description("Existing WinCC Unified screen name.")] string screenName,
        [Description("Unique name for the native Text object.")] string itemName,
        [Description("Static text displayed by the object.")] string text,
        [Description("Horizontal position in screen coordinates.")] int left,
        [Description("Vertical position in screen coordinates.")] int top,
        [Description("Object width in screen coordinates.")] int width,
        [Description("Object height in screen coordinates.")] int height,
        [Description("Optional HMI software name when the project contains multiple HMIs.")] string? hmiName = null,
        CancellationToken cancellationToken = default)
    {
        var operation = new HmiWriteOperationRequest
        {
            OperationId = "create-native-text",
            Operation = "create_screen_item",
            HmiName = hmiName,
            ScreenName = screenName,
            ItemName = itemName,
            ItemType = "text",
            Text = text,
            Left = left,
            Top = top,
            Width = width,
            Height = height
        };

        return execution.RunAsync(new HmiWriteDomain(workerClient),
            new WriteCall<HmiWriteOperationRequest>([operation], dryRun: false),
            cancellationToken: cancellationToken);
    }
}
