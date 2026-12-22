using System.ComponentModel;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using TiaMcpServer.Safety.Pipeline;
using TiaMcpServer.Worker;

namespace TiaMcpServer.Hmi;

/// <summary>
/// Style-only tool for native Unified Text: General > Font (name and size)
/// and Appearance > Foreground - color. It does not alter I/O-field behavior.
/// </summary>
[McpServerToolType]
public sealed class HmiSetTextStyleTool
{
    [McpServerTool(Name = "hmi_set_text_style", ReadOnly = false, Destructive = true,
        OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(HmiGuardedWriteResponse))]
    [Description("Set only General > Font (fontName and fontSize) and Appearance > Foreground - color on an existing native WinCC Unified Text object (HmiText). Does not modify text content, geometry, italic, strikethrough, underline, weight, or I/O fields.")]
    public static Task<CallToolResult> SetTextStyle(
        OpennessWorkerClient workerClient,
        WriteExecution execution,
        [Description("Existing WinCC Unified screen name.")] string screenName,
        [Description("Name of the existing native Text object (HmiText).")] string itemName,
        [Description("General > Font > Name, for example Arial.")] string? fontName = null,
        [Description("General > Font > Size in points.")] int? fontSize = null,
        [Description("Appearance > Foreground - color, as HTML color such as #FFFFFF.")] string? foregroundColor = null,
        [Description("Optional HMI software name when the project contains multiple HMIs.")] string? hmiName = null,
        CancellationToken cancellationToken = default)
    {
        var operation = new HmiWriteOperationRequest
        {
            OperationId = "set-native-text-style",
            Operation = "update_screen_item",
            HmiName = hmiName,
            ScreenName = screenName,
            ItemName = itemName,
            FontName = fontName,
            FontSize = fontSize,
            ForegroundColor = foregroundColor
        };

        return execution.RunAsync(new HmiWriteDomain(workerClient),
            new WriteCall<HmiWriteOperationRequest>([operation], false),
            cancellationToken: cancellationToken);
    }
}
