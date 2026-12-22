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
    [Description("Create one native static Text object (HmiText in Siemens.Engineering.HmiUnified.UI.Shapes) on an existing WinCC Unified screen. This is NOT a TextBox, IO field, or Button. Required: screenName, itemName, text, left, top, width, height. Optional font settings map to General > Font > Name, Size, Italic, Strikethrough, Underline, Weight, and Appearance > Foreground - color. Omitted style values retain TIA Portal defaults. Uses the existing guarded HMI write pipeline and saves the engineering project using the same behavior as create_screen_item.")]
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
        [Description("General > Font > Name, for example Siemens Sans or Arial.")] string? fontName = null,
        [Description("General > Font > Size in points.")] int? fontSize = null,
        [Description("General > Font > Italic.")] bool? italic = null,
        [Description("General > Font > Strikethrough.")] string? strikethrough = null,
        [Description("General > Font > Underline.")] bool? underline = null,
        [Description("General > Font > Weight, for example Normal or Bold.")] string? fontWeight = null,
        [Description("Appearance > Foreground - color, as HTML color such as #FF0000.")] string? foregroundColor = null,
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
            Height = height,
            FontName = fontName,
            FontSize = fontSize,
            Italic = italic,
            Strikethrough = strikethrough,
            Underline = underline,
            FontWeight = fontWeight,
            ForegroundColor = foregroundColor
        };

        return execution.RunAsync(new HmiWriteDomain(workerClient),
            new WriteCall<HmiWriteOperationRequest>([operation], false),
            cancellationToken: cancellationToken);
    }
}
