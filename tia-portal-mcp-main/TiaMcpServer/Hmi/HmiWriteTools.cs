using System.ComponentModel;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using TiaMcpServer.Safety.Pipeline;
using TiaMcpServer.Worker;
using TiaMcpServer.Contracts.Hmi;
using TiaMcpServer.Contracts.Worker;

namespace TiaMcpServer.Hmi;

[McpServerToolType]
public class HmiWriteTools
{
    [McpServerTool(Name = "hmi_write", ReadOnly = false, Destructive = true, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(HmiGuardedWriteResponse))]
    [Description("Execute up to 50 ordered Unified HMI writes against one verified already-open project. Omitted dryRun or dryRun:false resolves current HMI targets per item and executes with empty effects. Use dryRun:true for effects, dependencies and preview guards. No confirmation prompt is sent. Operations: create_tag_table, update_tag_table, delete_tag_table, create_tag, update_tag, delete_tag, create_alarm, update_alarm, delete_alarm, create_screen, create_screen_item, update_screen_item. Screen items support button, button, rectangle, ellipse, circle, text and ioField with left, top, width and height coordinates; button and text items accept text in the first active project language. Buttons, rectangles, ellipses/circles and text boxes accept backgroundColor as #RRGGBB; basic shapes use their native BackColor property. Circles use HmiCircle center/radius geometry. Circle is an alias for the native HmiEllipse object. Button and ioField items accept tagName; the default binding property is Visible for buttons and ProcessValue for ioField, or specify tagProperty as Visible, Enabled, or ProcessValue. Rectangle, ellipse/circle and text-box outline color is supplied with borderColor as #RRGGBB. The server creates (or reuses) a tag dynamization and resolves tagName against existing HMI tags. IMPORTANT: When the user requests JavaScript for a button event, Claude MUST generate the complete JavaScript from the user's instructions and send it in buttonEvents[].script. Set event to Press for the physical press event and set overwriteExistingScript:true when replacing an existing handler. Omit buttonEvents[].function, tagName and value for JavaScript handlers. The MCP server must pass the supplied script body to TIA Portal unchanged; TIA Portal creates the export-function wrapper. Do not parse, extract, hardcode, rewrite or substitute JavaScript statements. Do not use native SetTagValue for requests that ask for JavaScript. Native InvertBitInTag remains supported separately with event Press or Down, function InvertBitInTag, tagName and bitNumber. The server resolves tagName against existing HMI tags, including internal HMI tags. For custom button press behavior, have Claude generate JavaScript and send it through buttonEvents[].script; do not use buttonAction to generate JavaScript inside the server. Native bit inversion is available separately through buttonEvents[].function=InvertBitInTag. update_screen_item takes screenName and itemName to update an existing item; for buttons, rectangles and ellipses/circles it accepts backgroundColor as #RRGGBB to change the native BackColor property; for buttons it also accepts text to change the displayed label in the first active project language. These operations also accept tagName with tagProperty to assign a separate button tag, and may target a screen item created earlier in the same call. For I/O fields, create_screen_item and update_screen_item also accept ioFieldProperties: an array of {property, mode, value, dynamizationType, tagName, bitNumber, valueWhenBitOff, valueWhenBitOn}. For Boolean properties, optional bitNumber/valueWhenBitOff/valueWhenBitOn configure Siemens Singlebit tag mapping (bit OFF and ON respectively); ordinary tag bindings omit those fields. Static writes are allowed only when the actual loaded Openness object reports the attribute as writable through GetAttributeInfos; values are converted to Siemens-declared supported types and read back for verification. I/O-field static properties accept the exact WinCC Unified labels 'Background - color', 'Foreground - color', and 'Mode' (also accepts API aliases BackColor, ForeColor, ForegroundColor, Background.Color, Foreground.Color); color values accept '#RRGGBB' strings. Mode maps to IOFieldType and accepts the UI value 'Input/output' or 'Output' (the API enum identifier for Input/output is InputOutput), and Font.Name, Font.Size, Font.Weight, Font.Italic, Font.StrikeOut/Font.Strikethrough, and Font.Underline are written through the nested HmiFontPart. Authorization is read-only for standard HmiIOField in the documented Openness API and is rejected rather than falsely reported as writable. Tag dynamization uses the existing Unified TagDynamization composition path. Other dynamization types, missing attributes, and read-only attributes are rejected explicitly; Runtime-only properties are not assumed to be engineering-writable. Run hmi_read validate and compile the HMI after button actions, because the event handler script is generated through reflection. Tags use connection plus plcTag for PLC binding, or dataType for an internal tag. Alarms require alarmKind (discrete or analog). Supply multilingual text as culture/text pairs using plain text; eventText must have no line breaks and the server wraps it as markup. Never send pre-wrapped EventText. Later items may target objects created or renamed earlier in the same call. Stops on first failure without rollback or automatic replay; failed items retain available appliedProperties, failedProperty and create cleanup in their typed result. TIA Portal enforces names, references and binding rules: a rejection fails the item as engineering_rejected (EngineeringTargetInvocationException) or worker_operation_failed (other Siemens exceptions) with engineeringError; portal_lost takes precedence. Completed items are verified trusted or superseded without read-back; run hmi_read validate on written objects and compile the HMI device in TIA Portal, to find dangling references. Inspect affected objects with hmi_read before retrying. This tool never saves, downloads or controls a device.")]
    public static Task<CallToolResult> HmiWrite(OpennessWorkerClient workerClient, WriteExecution execution,
        [Description("Ordered Unified HMI writes.")] HmiWriteOperationRequest[] operations,
        [Description("True previews without mutation; omitted or false executes.")] bool dryRun = false,
        CancellationToken cancellationToken = default)
        => execution.RunAsync(new HmiWriteDomain(workerClient), new WriteCall<HmiWriteOperationRequest>(
            operations ?? [], dryRun), cancellationToken: cancellationToken);

    [McpServerTool(Name = "update_existing_button_singlebit_colors", ReadOnly = false, Destructive = true, OpenWorld = false,
        UseStructuredContent = true)]
    [Description("Update only the two existing BackColor SingleBit mapping-entry Value properties on an existing Unified HMI button. Requires hmiName, screenName, buttonName and the existing SingleBit bitNumber (0-63). Defaults: offColor #FF0000 (red), onColor #00FF00 (green). The tool refuses to create or recreate a dynamization, change the tag, ConditionType, Condition, Relevant, flashing, or AlternateValue. It validates the existing BackColor TagDynamization and both mapping entries, writes the two System.Drawing.Color values, and verifies readback. It does not save the project; use save_project explicitly if you want to persist all pending project changes.")]
    public static Task<WorkerCallResult> UpdateExistingButtonSingleBitColors(
        OpennessWorkerClient workerClient,
        [Description("Exact Unified HMI software/device name.")] string hmiName,
        [Description("Existing Unified screen name.")] string screenName,
        [Description("Existing button name on the screen.")] string buttonName,
        [Description("Zero-based SingleBit mapping bit number (0-63).")] int bitNumber = 0,
        [Description("Color for bit OFF as #RRGGBB. Defaults to red (#FF0000).")] string offColor = "#FF0000",
        [Description("Color for bit ON as #RRGGBB. Defaults to green (#00FF00).")] string onColor = "#00FF00")
    {
        if (bitNumber is < 0 or > 63)
            return Task.FromResult(WorkerCallResult.Fail(WorkerFailureCategories.ValidationError, "bitNumber must be between 0 and 63."));
        if (!IsHexColor(offColor) || !IsHexColor(onColor))
            return Task.FromResult(WorkerCallResult.Fail(WorkerFailureCategories.ValidationError, "offColor and onColor must be #RRGGBB hex colors."));
        return workerClient.WriteHmiAsync("hmi_update_button_singlebit_colors", new HmiWriteRequestInfo
        {
            HmiName = hmiName,
            ScreenName = screenName,
            ItemName = buttonName,
            BitNumber = bitNumber,
            OffColor = offColor,
            OnColor = onColor
        });
    }

    private static bool IsHexColor(string? value) =>
        value is { Length: 7 } && value[0] == '#' && value.Skip(1).All(Uri.IsHexDigit);


}