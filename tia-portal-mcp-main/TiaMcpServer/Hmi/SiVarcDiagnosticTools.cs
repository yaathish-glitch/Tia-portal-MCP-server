using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using TiaMcpServer.Worker;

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