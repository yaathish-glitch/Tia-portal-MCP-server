using System.Globalization;
using System.Numerics;
using System.Text.Json;
using TiaMcpServer.Contracts.Hmi;
using TiaMcpServer.Contracts.Safety;
using TiaMcpServer.Contracts.Shared;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.OperationBatches;

namespace TiaMcpServer.Hmi;

/// <summary>Pure request validation and normalization before any worker activity.</summary>
public static class HmiWriteCatalog
{
    private sealed record Spec(string[] Required, string[] Optional);
    private static Spec Op(string required, string optional = "") =>
        new(required.Split(' ', StringSplitOptions.RemoveEmptyEntries), optional.Split(' ', StringSplitOptions.RemoveEmptyEntries));

    private static readonly IReadOnlyDictionary<string, Spec> Specs = new Dictionary<string, Spec>(StringComparer.Ordinal)
    {
        ["create_tag_table"] = Op("tableName", "groupPath"),
        ["update_tag_table"] = Op("tableName newName"),
        ["delete_tag_table"] = Op("tableName"),
        ["create_tag"] = Op("tableName tagName", "connection plcTag dataType comment displayName acquisitionCycle"),
        ["update_tag"] = Op("tagName", "newName plcTag connection dataType comment displayName acquisitionCycle"),
        ["delete_tag"] = Op("tagName"),
        ["create_alarm"] = Op("alarmKind alarmName triggerTag", "condition conditionValue alarmClass priority eventText infoText bitNumber triggerMode"),
        ["update_alarm"] = Op("alarmKind alarmName", "newName triggerTag condition conditionValue alarmClass priority eventText infoText bitNumber triggerMode"),
        ["delete_alarm"] = Op("alarmKind alarmName"),
        ["create_screen"] = Op("screenName"),
        ["create_screen_item"] = Op("screenName itemName itemType left top width height", "text backgroundColor borderColor fontName fontSize italic strikethrough underline fontWeight foregroundColor buttonBackgroundDynamization tagName tagProperty buttonAction buttonEvents ioFieldProperties"),
        ["update_screen_item"] = Op("screenName itemName", "text backgroundColor borderColor fontName fontSize italic strikethrough underline fontWeight foregroundColor buttonBackgroundDynamization tagName tagProperty buttonAction buttonEvents ioFieldProperties"),
    };

    private static readonly (string Name, Func<HmiWriteOperationRequest, object?> Get)[] Fields =
    {
        ("tableName", r => r.TableName),
        ("groupPath", r => r.GroupPath),
        ("screenName", r => r.ScreenName),
        ("itemName", r => r.ItemName),
        ("itemType", r => r.ItemType),
        ("left", r => r.Left),
        ("top", r => r.Top),
        ("width", r => r.Width),
        ("height", r => r.Height),
        ("text", r => r.Text),
        ("backgroundColor", r => r.BackgroundColor),
        ("borderColor", r => r.BorderColor),
        ("fontName", r => r.FontName),
        ("fontSize", r => r.FontSize),
        ("italic", r => r.Italic),
        ("strikethrough", r => r.Strikethrough),
        ("underline", r => r.Underline),
        ("fontWeight", r => r.FontWeight),
        ("foregroundColor", r => r.ForegroundColor),
        ("buttonBackgroundDynamization", r => r.ButtonBackgroundDynamization),
        ("tagProperty", r => r.TagProperty),
        ("tagName", r => r.TagName),
        ("buttonAction", r => r.ButtonAction),
        ("buttonEvents", r => r.ButtonEvents),
        ("ioFieldProperties", r => r.IoFieldProperties),
        ("newName", r => r.NewName),
        ("connection", r => r.Connection),
        ("plcTag", r => r.PlcTag),
        ("dataType", r => r.DataType),
        ("acquisitionCycle", r => r.AcquisitionCycle),
        ("alarmName", r => r.AlarmName),
        ("alarmKind", r => r.AlarmKind),
        ("triggerTag", r => r.TriggerTag),
        ("triggerMode", r => r.TriggerMode),
        ("condition", r => r.Condition),
        ("alarmClass", r => r.AlarmClass),
        ("comment", r => r.Comment),
        ("displayName", r => r.DisplayName),
        ("eventText", r => r.EventText),
        ("infoText", r => r.InfoText),
        ("bitNumber", r => r.BitNumber),
        ("priority", r => r.Priority),
        ("conditionValue", r => r.ConditionValue),
    };

    public static IReadOnlyList<string> OperationNames { get; } = Specs.Keys.ToArray();

    public static OperationValidation ValidateWrite(IReadOnlyList<HmiWriteOperationRequest>? operations)
    {
        if (OperationBatchRules.CheckCount(operations?.Count ?? 0) is { } countError)
            return OperationValidation.Invalid(WorkerFailureCategories.ValidationError, countError);
        var errors = new List<string>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var r in operations!)
        {
            if (OperationBatchRules.CheckItem(r, ids) is { } itemError) { errors.Add(itemError); continue; }
            void Error(string message) => errors.Add($"Operation '{r.Operation}' (operationId '{r.OperationId}'): {message}");
            if (r.Operation is null || !Specs.TryGetValue(r.Operation, out var spec))
            { Error("Unknown operation."); continue; }
            foreach (var (name, get) in Fields)
            {
                var value = get(r);
                if (value is not null && !spec.Required.Contains(name) && !spec.Optional.Contains(name))
                    Error($"'{name}' is not valid for this operation.");
                if (spec.Required.Contains(name) && (value is null || value is string s && string.IsNullOrWhiteSpace(s)))
                    Error($"'{name}' is required.");
                if (value is string str && string.IsNullOrWhiteSpace(str))
                    Error($"'{name}' must be nonblank when supplied.");
            }
            if (r.HmiName is not null && string.IsNullOrWhiteSpace(r.HmiName)) Error("'hmiName' must be nonblank.");
            if (r.GroupPath is not null && r.GroupPath.Split('/').Any(string.IsNullOrWhiteSpace))
                Error("'groupPath' must have no empty segment.");
            if (r.NewName is not null && !ValidName(r.NewName)) Error("'newName' is invalid.");
            if (r.ScreenName is not null && !ValidName(r.ScreenName)) Error("'screenName' is invalid.");
            if (r.ItemName is not null && !ValidName(r.ItemName)) Error("'itemName' is invalid.");
            if (r.Operation == "create_screen_item")
            {
                if (r.ItemType is not ("button" or "rectangle" or "ellipse" or "circle" or "text" or "ioField"))
                    Error("'itemType' must be button, rectangle, ellipse/circle, text, or ioField.");
                if (r.Left < 0 || r.Top < 0) Error("'left' and 'top' must be zero or greater.");
                if (r.Width <= 0 || r.Height <= 0) Error("'width' and 'height' must be positive.");
                if (r.ItemType is "button" or "text" && string.IsNullOrWhiteSpace(r.Text)) Error("'text' is required for button and text items.");
                if (r.Text is not null && r.ItemType is not ("button" or "text")) Error("'text' is currently supported only for button and text items.");
                if (r.BackgroundColor is not null && r.ItemType is not ("button" or "rectangle" or "ellipse" or "circle" or "text")) Error("'backgroundColor' is supported for buttons, basic shapes, and text boxes.");
                if (r.BorderColor is not null && r.ItemType is not ("rectangle" or "ellipse" or "circle" or "text")) Error("'borderColor' is supported for rectangles, ellipses/circles, and text boxes.");
                if (r.BackgroundColor is not null && !IsHtmlColor(r.BackgroundColor)) Error("'backgroundColor' must be a named HTML color or a hex color such as #RRGGBB.");
                if (r.BorderColor is not null && !IsHtmlColor(r.BorderColor)) Error("'borderColor' must be a named HTML color or a hex color such as #RRGGBB.");
                var hasTextStyle = r.FontName is not null || r.FontSize is not null || r.Italic is not null ||
                    r.Strikethrough is not null || r.Underline is not null || r.FontWeight is not null ||
                    r.ForegroundColor is not null;
                if (hasTextStyle && r.ItemType != "text")
                    Error("Font and foreground properties are supported only for native text items.");
                if (r.FontSize is <= 0) Error("'fontSize' must be greater than zero.");
                if (r.ForegroundColor is not null && !IsHtmlColor(r.ForegroundColor))
                    Error("'foregroundColor' must be a named HTML color or a hex color such as #RRGGBB.");
                if (r.ButtonBackgroundDynamization is not null && r.ItemType != "button") Error("'buttonBackgroundDynamization' is supported only for button items.");
                if (r.TagProperty is not null && r.ItemType is not ("button" or "ioField")) Error("'tagProperty' is currently supported only for button and ioField items.");
                if (r.TagName is not null && r.ItemType is not ("button" or "ioField")) Error("'tagName' is currently supported only for button and ioField items.");
                if (r.ItemType == "button" && r.TagProperty == "ProcessValue") Error("Buttons do not have a ProcessValue property; ProcessValue tag dynamization is an I/O-field feature.");
                if (r.ButtonAction is not null && r.ItemType != "button") Error("'buttonAction' is supported only for button items.");
            }
            if (r.ButtonEvents is not null)
            {
                if (r.Operation is not ("create_screen_item" or "update_screen_item"))
                    Error("'buttonEvents' is valid only for screen-item operations.");
                if (r.Operation == "create_screen_item" && r.ItemType != "button")
                    Error("'buttonEvents' is supported only for button items.");
                if (r.ButtonEvents.Count == 0 || r.ButtonEvents.Count > 32)
                    Error("'buttonEvents' must contain between 1 and 32 event handlers.");
                var eventNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var handler in r.ButtonEvents)
                {
                    if (handler is null || string.IsNullOrWhiteSpace(handler.Event))
                    { Error("'buttonEvents' entries require a nonblank event."); continue; }
                    if (handler.Function is null)
                    {
                        if (string.IsNullOrWhiteSpace(handler.Script))
                            Error("'buttonEvents' entries require a nonblank script body or a supported function.");
                        if (handler.Script?.Length > 32768)
                            Error("'buttonEvents' script bodies must not exceed 32768 characters.");
                        if (handler.TagName is not null || handler.BitNumber is not null)
                            Error("Tag and bitNumber are valid only with a supported button event function.");
                    }
                    else
                    {
                        if (handler.Function == "InvertBitInTag")
                        {
                            if (handler.Event is not ("Press" or "Release" or "Down" or "Up"))
                                Error("'InvertBitInTag' is currently available only for press/release events.");
                            if (string.IsNullOrWhiteSpace(handler.TagName))
                                Error("'InvertBitInTag' requires tagName.");
                            if (handler.BitNumber is null || handler.BitNumber < 0 || handler.BitNumber > 255)
                                Error("'InvertBitInTag' requires bitNumber from 0 to 255.");
                            if (handler.Value is not null)
                                Error("'InvertBitInTag' does not accept value.");
                        }
                        else if (handler.Function == "SetTagValue")
                        {
                            // Do not alias Click/Tapped/Down/Press-key events: this function must be
                            // attached to the actual WinCC Unified Press event requested by the caller.
                            if (handler.Event != "Press")
                                Error("'SetTagValue' requires the exact 'Press' event. Click, Tapped, Down, Release and other events are not substitutes.");
                            if (string.IsNullOrWhiteSpace(handler.TagName))
                                Error("'SetTagValue' requires tagName.");
                            if (handler.Value is null || handler.Value.Value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined or JsonValueKind.Array or JsonValueKind.Object)
                                Error("'SetTagValue' requires value as a JSON string, number, or boolean.");
                            if (handler.BitNumber is not null)
                                Error("'SetTagValue' does not accept bitNumber.");
                        }
                        else
                        {
                            Error("'buttonEvents.function' supports only InvertBitInTag and SetTagValue.");
                        }
                        if (!string.IsNullOrWhiteSpace(handler.Script))
                            Error("A button event entry cannot combine function with a custom script.");
                    }
                    if (!eventNames.Add(handler.Event))
                        Error("'buttonEvents' cannot contain duplicate event names.");
                }
                if (r.ButtonAction is not null)
                    Error("'buttonEvents' cannot be combined with 'buttonAction'.");
            }
            if (r.Operation == "update_screen_item" && r.TagName is null && r.ButtonEvents is null && r.IoFieldProperties is null && r.Text is null && r.BackgroundColor is null && r.BorderColor is null && r.FontName is null && r.FontSize is null && r.Italic is null && r.Strikethrough is null && r.Underline is null && r.FontWeight is null && r.ForegroundColor is null && r.ButtonBackgroundDynamization is null)
                Error("An update_screen_item operation requires tagName, buttonEvents, or ioFieldProperties.");
            if (r.IoFieldProperties is { } propertyChanges)
            {
                if (r.Operation is not ("create_screen_item" or "update_screen_item")) Error("'ioFieldProperties' is valid only for screen-item operations.");
                if (r.Operation == "create_screen_item" && r.ItemType != "ioField") Error("'ioFieldProperties' is supported only for ioField items.");
                if (propertyChanges.Count == 0 || propertyChanges.Count > 64) Error("'ioFieldProperties' must contain between 1 and 64 entries.");
                var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var change in propertyChanges)
                {
                    if (change is null || string.IsNullOrWhiteSpace(change.Property)) { Error("Each ioFieldProperties entry requires property."); continue; }
                    if (!names.Add(change.Property)) Error("'ioFieldProperties' cannot contain duplicate properties.");
                    if (change.Mode is not ("static" or "dynamization")) Error("ioFieldProperties mode must be static or dynamization.");
                    if (change.Mode == "static" && (change.Value is null || change.Value.Value.ValueKind == JsonValueKind.Undefined)) Error($"Static property '{change.Property}' requires value.");
                    if (change.Mode == "dynamization" && (change.DynamizationType != "tag" || string.IsNullOrWhiteSpace(change.TagName))) Error($"Dynamization for '{change.Property}' currently requires type tag and tagName.");
                    if (change.Mode == "dynamization" && change.BitNumber is < 0 or > 63) Error($"Single-bit dynamization bitNumber for '{change.Property}' must be between 0 and 63.");
                    var hasSingleBitSettings = change.BitNumber is not null || change.ValueWhenBitOff is not null || change.ValueWhenBitOn is not null;
                    if (change.Mode == "dynamization" && hasSingleBitSettings && (change.ValueWhenBitOff is null || change.ValueWhenBitOn is null || change.BitNumber is null)) Error($"Single-bit mapping for '{change.Property}' requires bitNumber, valueWhenBitOff, and valueWhenBitOn.");
                    if (change.Mode == "static" && (change.TagName is not null || change.DynamizationType is not null || change.BitNumber is not null || change.ValueWhenBitOff is not null || change.ValueWhenBitOn is not null)) Error($"Static property '{change.Property}' cannot include dynamization fields.");
                }
            }
            if (r.Operation is "create_screen_item" or "update_screen_item")
            {
                // Item type is only known to the worker on update, so button/ioField fit is checked there.
                if (r.TagProperty is not null && r.TagName is null) Error("'tagProperty' requires 'tagName'.");
                if (r.TagName is not null && r.TagProperty is not (null or "Visible" or "Enabled" or "ProcessValue")) Error("'tagProperty' must be Visible, Enabled, or ProcessValue.");
                if (r.ButtonBackgroundDynamization is { } buttonDyn)
            {
                if (r.Operation is not ("create_screen_item" or "update_screen_item")) Error("'buttonBackgroundDynamization' is valid only for screen-item operations.");
                if (r.Operation == "create_screen_item" && r.ItemType != "button") Error("'buttonBackgroundDynamization' is supported only for button items.");
                if (string.IsNullOrWhiteSpace(buttonDyn.TagName)) Error("'buttonBackgroundDynamization.tagName' is required.");
                if (buttonDyn.BitNumber < 0 || buttonDyn.BitNumber > 63) Error("'buttonBackgroundDynamization.bitNumber' must be between 0 and 63.");
                if (!IsHtmlColor(buttonDyn.ColorWhenBitOff)) Error("'buttonBackgroundDynamization.colorWhenBitOff' must be a named HTML color or #RRGGBB.");
                if (!IsHtmlColor(buttonDyn.ColorWhenBitOn)) Error("'buttonBackgroundDynamization.colorWhenBitOn' must be a named HTML color or #RRGGBB.");
            }
            if (r.IoFieldProperties is not null && (r.TagName is not null || r.ButtonEvents is not null || r.ButtonAction is not null || r.ButtonBackgroundDynamization is not null)) Error("'ioFieldProperties' cannot be combined with legacy tagName, buttonEvents, or buttonAction in the same operation.");
                if (r.ButtonAction is not null)
                {
                    if (r.ButtonAction is not ("setBit" or "resetBit" or "invertBit")) Error("'buttonAction' must be setBit, resetBit, or invertBit.");
                    if (r.TagName is null) Error("'buttonAction' requires 'tagName'.");
                    if (r.TagProperty is not null) Error("'buttonAction' cannot be combined with 'tagProperty'; send a separate update_screen_item for the binding.");
                }
            }
            var createdName = r.Operation switch
            {
                "create_tag_table" => r.TableName, "create_tag" => r.TagName, "create_alarm" => r.AlarmName,
                "create_screen" => r.ScreenName, "create_screen_item" => r.ItemName, _ => null,
            };
            if (createdName is not null && !ValidName(createdName)) Error("New object name is invalid.");
            if (r.Operation is "create_tag" or "update_tag")
            {
                if (r.Connection is not null && r.PlcTag is null) Error("'connection' requires 'plcTag'.");
                if (r.Operation == "create_tag" && r.PlcTag is null && r.DataType is null) Error("Create requires plcTag or dataType.");
            }
            if (r.AlarmKind is not null && r.AlarmKind is not ("discrete" or "analog")) Error("'alarmKind' must be discrete or analog.");
            if (r.AlarmKind == "analog")
            {
                if (r.BitNumber is not null || r.TriggerMode is not null) Error("Analog alarms cannot specify bitNumber or triggerMode.");
                if (r.Operation == "create_alarm" && (r.Condition is null || r.ConditionValue is null))
                    Error("Analog create requires condition and conditionValue.");
            }
            if (r.AlarmKind == "discrete" && (r.Condition is not null || r.ConditionValue is not null))
                Error("Discrete alarms cannot specify condition or conditionValue.");
            if (r.AcquisitionCycle is not null && r.AcquisitionCycle is not ("T100ms" or "T250ms" or "T500ms" or "T1s" or "T2s" or "T5s" or "T10s"))
                Error("'acquisitionCycle' is invalid.");
            if (r.TriggerMode is not null && r.TriggerMode is not ("OnRisingEdge" or "OnFallingEdge")) Error("'triggerMode' is invalid.");
            if (r.Condition is not null && r.Condition is not ("LowerLimit" or "UpperLimit" or "Equal" or "NotEqual" or "LowerLimitOrEqual" or "UpperLimitOrEqual"))
                Error("'condition' is invalid.");
            if (r.Priority is < 0 or > 255) Error("'priority' must be 0 to 255.");
            if (r.BitNumber is < 0) Error("'bitNumber' must be nonnegative.");
            if (r.ConditionValue is { } number && !TryNumber(number, out _)) Error("'conditionValue' must be a finite JSON number.");
            foreach (var (name, texts) in new[] { ("comment", r.Comment), ("displayName", r.DisplayName), ("eventText", r.EventText), ("infoText", r.InfoText) })
            {
                if (texts is null) continue;
                if (texts.Count == 0) Error($"'{name}' must not be empty.");
                var cultures = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var text in texts)
                {
                    if (text is null || text.Text is null || CultureNameRules.CanonicalName(text.Culture) is not { } culture)
                    { Error($"'{name}' requires culture and text."); continue; }
                    if (!cultures.Add(culture)) Error($"'{name}' contains duplicate culture.");
                    if (text.Text.StartsWith("<body", StringComparison.OrdinalIgnoreCase)) Error("Send plain text; the server adds markup.");
                    if (name == "eventText" && text.Text.IndexOfAny(['\r', '\n']) >= 0) Error("'eventText' cannot contain line breaks.");
                }
            }
        }
        return errors.Count == 0
            ? OperationValidation.Valid
            : OperationValidation.Invalid(WorkerFailureCategories.ValidationError, string.Join("\n", errors));
    }

    private static bool ValidName(string name) =>
        !string.IsNullOrWhiteSpace(name) && name == name.Trim() && !name.Any(c => char.IsControl(c) || c is '.' or '"');

    private static bool IsHtmlColor(string value) =>
        value.Length == 7 && value[0] == '#' && value.AsSpan(1).ToString().All(Uri.IsHexDigit);

    private static bool TryNumber(JsonElement number, out double value)
    {
        value = 0;
        return number.ValueKind == JsonValueKind.Number && number.TryGetDouble(out value) && double.IsFinite(value);
    }

    public static IReadOnlyList<string> ValidateAccessMode(IReadOnlyList<HmiWriteOperationRequest> operations, McpAccessMode mode) =>
        operations.Where(r => r is not null && r.Operation is not null && Specs.ContainsKey(r.Operation)
            && !OperationPolicyCatalog.IsAllowed(mode, HmiOperationCatalog.WorkerMethod(r.Operation)))
            .Select(r => $"Operation '{r.Operation}' (operationId '{r.OperationId}') is not permitted in {McpAccessModeNames.ToName(mode)} mode.").ToArray();

    internal static bool IsTargetOnlyUpdate(HmiWriteOperationRequest item)
        => item.Operation is "update_tag" or "update_alarm"
            && !Fields.Any(field => Specs[item.Operation].Optional.Contains(field.Name) && field.Get(item) is not null);

    public static string WrapEventText(string plain) => "<body><p>" + plain.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;") + "</p></body>";

    internal static string? NormalizePlcTag(string? value)
    {
        if (value is null || !value.StartsWith('"')) return value;
        var end = value.IndexOf('"', 1);
        return end > 1 && end + 1 < value.Length && value[end + 1] == '.'
            ? value[1..end] + value[(end + 1)..] : value;
    }

    public static HmiWriteRequestInfo ToWorkerRequest(HmiWriteOperationRequest r)
    {
        var result = new HmiWriteRequestInfo
        {
            HmiName = r.HmiName,
            TableName = r.TableName,
            GroupPath = r.GroupPath,
            ScreenName = r.ScreenName,
            ItemName = r.ItemName,
            ItemType = r.ItemType,
            Left = r.Left,
            Top = r.Top,
            Width = r.Width,
            Height = r.Height,
            Text = r.Text,
            BackgroundColor = r.BackgroundColor,
            BorderColor = r.BorderColor,
            FontName = r.FontName,
            FontSize = r.FontSize,
            Italic = r.Italic,
            Strikethrough = r.Strikethrough,
            Underline = r.Underline,
            FontWeight = r.FontWeight,
            ForegroundColor = r.ForegroundColor,
            ButtonBackgroundDynamization = r.ButtonBackgroundDynamization,
            InitializeButtonSingleBitMapping = r.InitializeButtonSingleBitMapping,
            TagProperty = r.TagProperty,
            TagName = r.TagName,
            ButtonAction = r.ButtonAction,
            ButtonEvents = r.ButtonEvents?.Select(e => new HmiButtonEventInfo
            {
                Event = e.Event, Script = e.Script, Function = e.Function, TagName = e.TagName, BitNumber = e.BitNumber, Value = e.Value
            }).ToList(),
            IoFieldProperties = r.IoFieldProperties,
            NewName = r.NewName,
            Connection = r.Connection,
            PlcTag = r.PlcTag,
            DataType = r.DataType,
            AcquisitionCycle = r.AcquisitionCycle,
            AlarmName = r.AlarmName,
            AlarmKind = r.AlarmKind,
            TriggerTag = r.TriggerTag,
            TriggerMode = r.TriggerMode,
            Condition = r.Condition,
            AlarmClass = r.AlarmClass,
            Comment = r.Comment,
            DisplayName = r.DisplayName,
            InfoText = r.InfoText,
            EventText = r.EventText?.Select(t => new HmiText(t.Culture, WrapEventText(t.Text))).ToList(),
            BitNumber = r.BitNumber,
            Priority = r.Priority,
        };
        if (r.ConditionValue is { } number)
        {
            if (!TryNumber(number, out var value)) throw new ArgumentException("conditionValue must be a finite JSON number.");
            // Classify the exact token before Double rounding can hide a fractional component.
            if (BigInteger.TryParse(number.GetRawText(), NumberStyles.Float, CultureInfo.InvariantCulture, out var integer)
                && integer >= int.MinValue && integer <= int.MaxValue)
                result.ConditionValueInt32 = (int)integer;
            else result.ConditionValueDouble = value;
        }
        return result;
    }
}
