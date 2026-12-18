using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using TiaMcpServer.Worker;
using TiaMcpServer.Contracts.Hmi;

namespace TiaMcpServer.Hmi;

[McpServerToolType]
public sealed class SiVarcDiagnosticTools
{
    [McpServerTool(Name = "hmi_diagnose_sivarc_api", ReadOnly = true, Destructive = false, OpenWorld = false, UseStructuredContent = true)]
    [Description("Read-only inspection of the installed Siemens SiVArc API. Reports assembly version/location and public types, properties, methods and enums related to PluginProvider, HMI events, and native system functions. Does not create, update, delete, or save project objects.")]
    public static async Task<CallToolResult> Diagnose(
        OpennessWorkerClient workerClient,
        [Description("Optional Unified HMI software or device name.")] string? hmiName = null,
        [Description("Optional screen name to identify in the diagnostic.")] string? screenName = null,
        [Description("Optional existing screen item name; requires screenName.")] string? screenItemName = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var result = await workerClient.DiagnoseSiVarcApiAsync(hmiName, screenName, screenItemName).ConfigureAwait(false);
        if (!result.Success)
        {
            var failure = new { tool = "hmi_diagnose_sivarc_api", success = false, category = result.FailureCategory, error = result.Error };
            return new CallToolResult
            {
                IsError = true,
                Content = [new TextContentBlock { Text = JsonSerializer.Serialize(failure) }],
                StructuredContent = JsonSerializer.SerializeToElement(failure)
            };
        }

        var payload = JsonSerializer.Deserialize<JsonElement>(result.Payload ?? "{}");
        return new CallToolResult
        {
            IsError = false,
            Content = [new TextContentBlock { Text = payload.GetRawText() }],
            StructuredContent = payload
        };
    }

    [McpServerTool(Name = "hmi_inspect_unified_event_api", ReadOnly = true, Destructive = false, OpenWorld = false, UseStructuredContent = true)]
    [Description("Read-only reflection inventory of public Siemens TIA Portal V21 Unified HMI event-handler and system-function API types across Siemens.Engineering assemblies in the active PublicAPI directory. Reports public constructors, methods, properties, interfaces and enum values. Does not modify or save the project.")]
    public static async Task<CallToolResult> InspectUnifiedEventApi(
        OpennessWorkerClient workerClient,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var result = await workerClient.ReadHmiAsync("hmi_inspect_unified_event_api", new HmiQueryInfo())
            .ConfigureAwait(false);

        if (!result.Success)
        {
            var failure = new
            {
                tool = "hmi_inspect_unified_event_api",
                success = false,
                category = result.FailureCategory,
                error = result.Error,
                projectWasModified = false
            };
            return new CallToolResult
            {
                IsError = true,
                Content = [new TextContentBlock { Text = JsonSerializer.Serialize(failure) }],
                StructuredContent = JsonSerializer.SerializeToElement(failure)
            };
        }

        var payload = JsonSerializer.Deserialize<JsonElement>(result.Payload ?? "{}");
        return new CallToolResult
        {
            IsError = false,
            Content = [new TextContentBlock { Text = payload.GetRawText() }],
            StructuredContent = payload
        };
    }

    [McpServerTool(Name = "hmi_inspect_screen_item", ReadOnly = true, Destructive = false, OpenWorld = false, UseStructuredContent = true)]
    [Description("Inspect one existing WinCC Unified screen item by exact screen and item name. Returns geometry, visibility and enabled state. Text, appearance, and native event details are explicitly marked unsupported when the installed TIA Portal API does not expose them. This operation is read-only and never saves or modifies the project.")]
    public static async Task<CallToolResult> InspectScreenItem(
        OpennessWorkerClient workerClient,
        [Description("Existing screen name.")] string screenName,
        [Description("Existing screen item name.")] string itemName,
        [Description("Optional Unified HMI software or device name.")] string? hmiName = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(screenName) || string.IsNullOrWhiteSpace(itemName))
            return InspectionError("screenName and itemName are required and must not be blank.");

        cancellationToken.ThrowIfCancellationRequested();
        var result = await workerClient.ReadHmiAsync("hmi_inspect_screen_item", new HmiQueryInfo
        {
            HmiName = hmiName,
            ScreenName = screenName,
            ItemName = itemName
        }).ConfigureAwait(false);

        if (!result.Success)
        {
            var failure = new
            {
                tool = "hmi_inspect_screen_item",
                success = false,
                category = result.FailureCategory,
                error = result.Error,
                projectWasModified = false
            };
            return new CallToolResult
            {
                IsError = true,
                Content = [new TextContentBlock { Text = JsonSerializer.Serialize(failure) }],
                StructuredContent = JsonSerializer.SerializeToElement(failure)
            };
        }

        var payload = JsonSerializer.Deserialize<JsonElement>(result.Payload ?? "{}");
        return new CallToolResult
        {
            IsError = false,
            Content = [new TextContentBlock { Text = payload.GetRawText() }],
            StructuredContent = payload
        };
    }

    private static CallToolResult InspectionError(string message)
    {
        var failure = new { tool = "hmi_inspect_screen_item", success = false, category = "validation_error", error = message, projectWasModified = false };
        return new CallToolResult
        {
            IsError = true,
            Content = [new TextContentBlock { Text = JsonSerializer.Serialize(failure) }],
            StructuredContent = JsonSerializer.SerializeToElement(failure)
        };
    }

    internal static CallToolResult Error(string message)
    {
        var failure = new { tool = "hmi_diagnose_sivarc_api", success = false, category = "validation_error", error = message };
        return new CallToolResult
        {
            IsError = true,
            Content = [new TextContentBlock { Text = JsonSerializer.Serialize(failure) }],
            StructuredContent = JsonSerializer.SerializeToElement(failure)
        };
    }
}