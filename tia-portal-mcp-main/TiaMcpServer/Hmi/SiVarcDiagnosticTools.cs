using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using TiaMcpServer.Worker;
using TiaMcpServer.Contracts.Hmi;
using TiaMcpServer.Json;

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
            return StructuredResult(failure, isError: true);
        }

        var payload = JsonSerializer.Deserialize<JsonElement>(result.Payload ?? "{}");
        return StructuredResult(payload, isError: false);
    }

    [McpServerTool(Name = "hmi_inspect_unified_event_api", ReadOnly = true, Destructive = false, OpenWorld = false, UseStructuredContent = true)]
    [Description("One-call, read-only inspection focused on WinCCUnified, WinCC, WinCC.Extension and Sivarc APIs. Scans all four automatically, saves the complete report to a local JSON file, and returns only the 35 highest-relevance types to conserve context tokens. Does not modify or save the project.")]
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
            return StructuredResult(failure, isError: true);
        }

        var payload = JsonSerializer.Deserialize<JsonElement>(result.Payload ?? "{}");
        return StructuredResult(payload, isError: false);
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
            return StructuredResult(failure, isError: true);
        }

        var payload = JsonSerializer.Deserialize<JsonElement>(result.Payload ?? "{}");
        return StructuredResult(payload, isError: false);
    }

    private static CallToolResult InspectionError(string message)
    {
        var failure = new { tool = "hmi_inspect_screen_item", success = false, category = "validation_error", error = message, projectWasModified = false };
        return StructuredResult(failure, isError: true);
    }

    internal static CallToolResult Error(string message)
    {
        var failure = new { tool = "hmi_diagnose_sivarc_api", success = false, category = "validation_error", error = message };
        return StructuredResult(failure, isError: true);
    }

    private static CallToolResult StructuredResult<T>(T payload, bool isError)
    {
        var text = CanonicalJson.Serialize(payload);
        return new CallToolResult
        {
            IsError = isError,
            Content = [new TextContentBlock { Text = text }],
            StructuredContent = CanonicalJson.ToElement(payload)
        };
    }
}