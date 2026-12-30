using System.Text.Json;
using TiaMcpServer.Contracts.Hmi;
using TiaMcpServer.Hmi;
using Xunit;

namespace TiaMcpServer.Tests.Hmi;

public class HmiWriteCatalogTests
{
    [Theory]
    [InlineData("en-us", true)]
    [InlineData("en", true)]
    [InlineData("zz-ZZ", true)]
    [InlineData("", false)]
    [InlineData(" ", false)]
    [InlineData("not a culture", false)]
    public void TextCultureValidation_PreservesAcceptedPayload(string culture, bool valid)
    {
        var text = new HmiText(culture, "  text\nwith\r\nwhitespace  ");
        var item = new HmiWriteOperationRequest { OperationId = "a", Operation = "update_tag", TagName = "Tag", Comment = [text] };
        Assert.Equal(valid, HmiWriteCatalog.ValidateWrite([item]).IsValid);
        Assert.Equal(culture, item.Comment[0].Culture);
        Assert.Equal(text.Text, item.Comment[0].Text);
    }

    [Fact]
    public void TextCultures_RejectCanonicalDuplicates()
    {
        var item = new HmiWriteOperationRequest { OperationId = "a", Operation = "update_tag", TagName = "Tag",
            Comment = [new("en-US", "a"), new("en-us", "b")] };
        Assert.False(HmiWriteCatalog.ValidateWrite([item]).IsValid);
    }
    [Theory]
    [InlineData(256)]
    [InlineData(257)]
    [InlineData(200000)]
    public void OperationNameDiagnosticLimit_PreservesBoundaryAndBoundsUnknownNames(int length)
    {
        var name = new string('n', length);
        var item = new HmiWriteOperationRequest { OperationId = "id", Operation = name };

        var validation = HmiWriteCatalog.ValidateWrite([item]);

        Assert.False(validation.IsValid);
        Assert.Equal("validation_error", validation.Category);
        if (length <= 256)
            Assert.Contains(name, validation.Error);
        else
        {
            Assert.Equal("Each operation name must be at most 256 characters.", validation.Error);
            Assert.DoesNotContain(name, validation.Error);
        }
    }

    [Fact]
    public void WorkerMethods_EqualSharedWriteList()
    {
        var methods = HmiWriteCatalog.OperationNames.Select(HmiOperationCatalog.WorkerMethod).ToList();
        Assert.True(methods.ToHashSet(StringComparer.Ordinal).SetEquals(HmiWriteMethods.All));
        Assert.Equal(12, methods.Count);
    }

    private static HmiWriteOperationRequest Read(string fields) =>
        JsonSerializer.Deserialize<HmiWriteOperationRequest>(
            "{\"operationId\":\"one\"," + fields + "}",
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase })!;

    [Theory]
    [InlineData("\"operation\":\"create_tag_table\",\"tableName\":\"T\"", true)]
    [InlineData("\"operation\":\"create_tag_table\",\"tableName\":\"T\",\"tagName\":\"X\"", false)]
    [InlineData("\"operation\":\"create_tag\",\"tableName\":\"T\",\"tagName\":\"X\",\"dataType\":\"Bool\"", true)]
    [InlineData("\"operation\":\"create_tag\",\"tableName\":\"T\",\"tagName\":\"X\",\"connection\":\"C\",\"plcTag\":\"DB.M\"", true)]
    [InlineData("\"operation\":\"update_tag\",\"tagName\":\"X\",\"connection\":\"C\"", false)]
    [InlineData("\"operation\":\"create_tag\",\"tableName\":\"T\",\"tagName\":\"X\",\"connection\":\"C\",\"plcTag\":\"DB.M\",\"dataType\":\"Bool\"", true)]
    [InlineData("\"operation\":\"create_tag\",\"tableName\":\"T\",\"tagName\":\"X\",\"plcTag\":\"DB.M\"", true)]
    [InlineData("\"operation\":\"create_tag\",\"tableName\":\"T\",\"tagName\":\"X\"", false)]
    [InlineData("\"operation\":\"create_tag\",\"tableName\":\"T\",\"tagName\":\"X\",\"connection\":\"C\"", false)]
    [InlineData("\"operation\":\"update_tag\",\"tagName\":\"X\",\"plcTag\":\"DB.M\",\"dataType\":\"Bool\"", true)]
    [InlineData("\"operation\":\"delete_tag\",\"tagName\":\"T.M\"", true)]
    [InlineData("\"operation\":\"create_alarm\",\"alarmKind\":\"discrete\",\"alarmName\":\"A\",\"triggerTag\":\"T.M\"", true)]
    [InlineData("\"operation\":\"create_alarm\",\"alarmKind\":\"analog\",\"alarmName\":\"A\",\"triggerTag\":\"T\",\"condition\":\"Equal\",\"conditionValue\":50", true)]
    [InlineData("\"operation\":\"update_alarm\",\"alarmKind\":\"analog\",\"alarmName\":\"A\",\"bitNumber\":0", false)]
    [InlineData("\"operation\":\"update_alarm\",\"alarmKind\":\"discrete\",\"alarmName\":\"A\",\"condition\":\"Equal\"", false)]
    [InlineData("\"operation\":\"update_tag\",\"tagName\":\"X\",\"acquisitionCycle\":\"T3s\"", false)]
    [InlineData("\"operation\":\"update_alarm\",\"alarmKind\":\"discrete\",\"alarmName\":\"A\",\"priority\":256", false)]
    [InlineData("\"operation\":\"update_alarm\",\"alarmKind\":\"discrete\",\"alarmName\":\"A\",\"bitNumber\":-1", false)]
    public void FieldRules(string fields, bool valid) =>
        Assert.Equal(valid, HmiWriteCatalog.ValidateWrite([Read(fields)]).IsValid);

    [Theory]
    [InlineData("50", 50, null)]
    [InlineData("50.0", 50, null)]
    [InlineData("50.5", null, 50.5)]
    [InlineData("3e9", null, 3e9)]
    [InlineData("50.000000000000000001", null, 50.0)]
    [InlineData("2147483647.000000001", null, 2147483647.0)]
    [InlineData("-2147483648.000000001", null, -2147483648.0)]
    [InlineData("2147483647", 2147483647, null)]
    [InlineData("-2147483648", -2147483648, null)]
    [InlineData("2147483648", null, 2147483648.0)]
    [InlineData("-2147483649", null, -2147483649.0)]
    [InlineData("5e1", 50, null)]
    [InlineData("500e-1", 50, null)]
    [InlineData("50.00e+0", 50, null)]
    [InlineData("-0.0", 0, null)]
    [InlineData("1e-400", null, 0.0)]
    [InlineData("-1e-400", null, -0.0)]
    public void ConditionValue_UsesSpecifiedNumericType(string json, int? integer, double? real)
    {
        var op = Read("\"operation\":\"update_alarm\",\"alarmKind\":\"analog\",\"alarmName\":\"A\",\"conditionValue\":" + json);
        Assert.True(HmiWriteCatalog.ValidateWrite([op]).IsValid);
        var worker = HmiWriteCatalog.ToWorkerRequest(op);
        Assert.Equal(integer, worker.ConditionValueInt32);
        Assert.Equal(real, worker.ConditionValueDouble);
    }

    [Theory]
    [InlineData("\"50\"")]
    [InlineData("1e400")]
    public void ConditionValue_RejectsNonFiniteOrNonNumber(string json) =>
        Assert.False(HmiWriteCatalog.ValidateWrite([Read("\"operation\":\"update_alarm\",\"alarmKind\":\"analog\",\"alarmName\":\"A\",\"conditionValue\":" + json)]).IsValid);

    [Theory]
    [InlineData("")]
    [InlineData(" X")]
    [InlineData("X ")]
    [InlineData("X.M")]
    [InlineData("X\"M")]
    [InlineData("X\nM")]
    public void NewNames_AreRestricted(string name)
    {
        var op = new HmiWriteOperationRequest { OperationId = "one", Operation = "create_tag_table", TableName = name };
        Assert.False(HmiWriteCatalog.ValidateWrite([op]).IsValid);
        op.Operation = "update_tag_table"; op.TableName = "T"; op.NewName = name;
        Assert.False(HmiWriteCatalog.ValidateWrite([op]).IsValid);
    }

    [Theory]
    [InlineData("a&b<c>", "<body><p>a&amp;b&lt;c&gt;</p></body>")]
    [InlineData("żółć \"quoted\" 'apostrophe'", "<body><p>żółć \"quoted\" 'apostrophe'</p></body>")]
    [InlineData("&quot; &apos; &amp; &#34; <p>", "<body><p>&amp;quot; &amp;apos; &amp;amp; &amp;#34; &lt;p&gt;</p></body>")]
    public void EventText_EscapesOnlyXmlTextCharacters(string plain, string expected) =>
        Assert.Equal(expected, HmiWriteCatalog.WrapEventText(plain));

    [Fact]
    public void EmptyTextArray_IsRejected_EmptyStringAllowed()
    {
        var op = new HmiWriteOperationRequest { OperationId = "one", Operation = "update_tag", TagName = "T", Comment = [] };
        Assert.False(HmiWriteCatalog.ValidateWrite([op]).IsValid);
        op.Comment = [new HmiText("en-US", "")];
        Assert.True(HmiWriteCatalog.ValidateWrite([op]).IsValid);
        op.Comment = [new HmiText("en-US", "a"), new HmiText("en-US", "b")];
        Assert.False(HmiWriteCatalog.ValidateWrite([op]).IsValid);
        op.Comment = [new HmiText("en-US", "<body><p>a</p></body>")];
        Assert.False(HmiWriteCatalog.ValidateWrite([op]).IsValid);
        op.Comment = null; op.Operation = "update_alarm"; op.TagName = null; op.AlarmName = "A"; op.AlarmKind = "discrete";
        op.EventText = [new HmiText("en-US", "a\nb")];
        Assert.False(HmiWriteCatalog.ValidateWrite([op]).IsValid);
    }

    [Fact]
    public void BatchLimitsAndUnknownJsonFields_AreRejected()
    {
        var op = Read("\"operation\":\"delete_tag\",\"tagName\":\"T\"");
        Assert.False(HmiWriteCatalog.ValidateWrite(Enumerable.Repeat(op, 51).ToArray()).IsValid);
        Assert.False(HmiWriteCatalog.ValidateWrite([op, op]).IsValid);
        Assert.Throws<JsonException>(() => Read("\"operation\":\"delete_tag\",\"mystery\":1"));
    }

    private static HmiWriteOperationRequest DeleteTag(string id) =>
        new() { OperationId = id, Operation = "delete_tag", TagName = "T" };

    [Theory]
    [InlineData("null batch", "Batch must contain at least one operation.")]
    [InlineData("empty batch", "Batch must contain at least one operation.")]
    [InlineData("51 items", "Batch exceeds the maximum of 50 operations (received 51).")]
    [InlineData("null item", "Batch contains a null operation.")]
    [InlineData("blank id", "Each operation requires a unique operationId.")]
    [InlineData("257-character id", "Each operationId must be at most 256 characters.")]
    [InlineData("duplicate id", "Duplicate operationId 'x'.")]
    public void EnvelopeMessages_UseSharedWording(string batchCase, string expected)
    {
        HmiWriteOperationRequest[]? batch = batchCase switch
        {
            "null batch" => null,
            "empty batch" => [],
            "51 items" => Enumerable.Range(0, 51).Select(i => DeleteTag($"id{i}")).ToArray(),
            "null item" => [null!],
            "blank id" => [DeleteTag(" ")],
            "257-character id" => [DeleteTag(new string('i', 257))],
            "duplicate id" => [DeleteTag("x"), DeleteTag("x")],
            _ => throw new ArgumentOutOfRangeException(nameof(batchCase)),
        };

        Assert.Equal(expected, HmiWriteCatalog.ValidateWrite(batch).Error);
    }

    [Fact]
    public void OversizedOperationId_IsNeverEchoed()
    {
        var id = new string('o', 300);
        var item = DeleteTag(id);
        item.TableName = "NotValidForDeleteTag";

        var error = HmiWriteCatalog.ValidateWrite([item]).Error;

        Assert.DoesNotContain(id, error);
        Assert.Equal("Each operationId must be at most 256 characters.", error);
    }

    [Theory]
    [InlineData("create_tag_table", "TableName", "GroupPath")]
    [InlineData("update_tag_table", "TableName NewName", "")]
    [InlineData("delete_tag_table", "TableName", "")]
    [InlineData("create_tag", "TableName TagName", "Connection PlcTag DataType Comment DisplayName AcquisitionCycle")]
    [InlineData("update_tag", "TagName", "NewName PlcTag Connection DataType Comment DisplayName AcquisitionCycle")]
    [InlineData("delete_tag", "TagName", "")]
    [InlineData("create_alarm", "AlarmKind AlarmName TriggerTag", "Condition ConditionValue AlarmClass Priority EventText InfoText BitNumber TriggerMode")]
    [InlineData("update_alarm", "AlarmKind AlarmName", "NewName TriggerTag Condition ConditionValue AlarmClass Priority EventText InfoText BitNumber TriggerMode")]
    [InlineData("delete_alarm", "AlarmKind AlarmName", "")]
    [InlineData("create_screen", "ScreenName", "")]
    [InlineData("create_screen_item", "ScreenName ItemName ItemType Left Top Width Height", "Text BackgroundColor BorderColor FontName FontSize Italic Strikethrough Underline FontWeight ForegroundColor ButtonBackgroundDynamization TagName TagProperty ButtonAction ButtonEvents IoFieldProperties")]
    public void OperationFieldSets_RejectEveryForeignField(string operation, string required, string optional)
    {
        var allowed = (required + " " + optional).Split(' ');
        foreach (var property in typeof(HmiWriteOperationRequest).GetProperties()
            .Where(p => p.Name is not ("Operation" or "OperationId" or "HmiName")))
        {
            if (allowed.Contains(property.Name)) continue;
            var op = new HmiWriteOperationRequest
            {
                OperationId = "one", Operation = operation,
                TableName = required.Contains("TableName") ? "Table" : null,
                TagName = required.Contains("TagName") ? "Tag" : null,
                AlarmName = required.Contains("AlarmName") ? "Alarm" : null,
                AlarmKind = required.Contains("AlarmKind") ? "discrete" : null,
                ScreenName = required.Contains("ScreenName") ? "Screen" : null,
                ItemName = required.Contains("ItemName") ? "Item" : null,
                ItemType = required.Contains("ItemType") ? "rectangle" : null,
                Left = required.Contains("Left") ? 10 : null,
                Top = required.Contains("Top") ? 20 : null,
                Width = required.Contains("Width") ? 100 : null,
                Height = required.Contains("Height") ? 50 : null,
                TriggerTag = required.Contains("TriggerTag") ? "Tag" : null,
                NewName = required.Contains("NewName") ? "Renamed" : null,
                DataType = operation == "create_tag" ? "Bool" : null,
            };
            Assert.True(HmiWriteCatalog.ValidateWrite([op]).IsValid, operation);
            object value = property.PropertyType == typeof(string) ? "Extra"
                : property.PropertyType == typeof(List<HmiText>) ? new List<HmiText> { new("en-US", "text") }
                : property.PropertyType == typeof(JsonElement?) ? JsonSerializer.SerializeToElement(50)
                : property.PropertyType.IsGenericType && property.PropertyType.GetGenericTypeDefinition() == typeof(List<>)
                    ? Activator.CreateInstance(property.PropertyType)!
                : property.PropertyType.IsValueType ? Activator.CreateInstance(Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType)!
                : Activator.CreateInstance(property.PropertyType)
                    ?? System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(property.PropertyType);
            property.SetValue(op, value);
            Assert.False(HmiWriteCatalog.ValidateWrite([op]).IsValid, operation + "." + property.Name);
        }
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("ProcessValue", true)]
    [InlineData("Visible", true)]
    [InlineData("Enabled", true)]
    [InlineData("BackColor", false)]
    public void IoFieldTagProperties_AcceptProcessValueAndExplicitDynamizations(string? property, bool valid)
    {
        var create = new HmiWriteOperationRequest
        {
            OperationId = "create", Operation = "create_screen_item", ScreenName = "Main", ItemName = "Level",
            ItemType = "ioField", Left = 10, Top = 10, Width = 120, Height = 32,
            TagName = "LevelTag", TagProperty = property,
        };
        var update = new HmiWriteOperationRequest
        {
            OperationId = "update", Operation = "update_screen_item", ScreenName = "Main", ItemName = "Level",
            TagName = "LevelTag", TagProperty = property,
        };

        Assert.Equal(valid, HmiWriteCatalog.ValidateWrite([create]).IsValid);
        Assert.Equal(valid, HmiWriteCatalog.ValidateWrite([update]).IsValid);
    }

    [Fact]
    public void ButtonEvents_AreAcceptedForButtonCreateAndUpdate()
    {
        var handlers = new List<HmiButtonEventInfo>
        {
            new HmiButtonEventInfo { Event = "Down", Function = "InvertBitInTag", TagName = "StatusWord", BitNumber = 0 },
            new HmiButtonEventInfo { Event = "Release", Function = "InvertBitInTag", TagName = "StatusWord", BitNumber = 3 },
            new HmiButtonEventInfo { Event = "Tapped", Script = "return true;", OverwriteExistingScript = true },
            new HmiButtonEventInfo { Event = "Press", Script = "Tags(\"TRIAL_2\").Write(1);" },
        };
        var create = new HmiWriteOperationRequest
        {
            OperationId = "create", Operation = "create_screen_item", ScreenName = "Main", ItemName = "Start",
            ItemType = "button", Left = 10, Top = 10, Width = 100, Height = 40, Text = "Start",
            ButtonEvents = handlers,
        };
        Assert.True(HmiWriteCatalog.ValidateWrite([create]).IsValid);
        var update = new HmiWriteOperationRequest
        {
            OperationId = "update", Operation = "update_screen_item", ScreenName = "Main", ItemName = "Start",
            ButtonEvents = handlers,
        };
        Assert.True(HmiWriteCatalog.ValidateWrite([update]).IsValid);
        var workerEvents = HmiWriteCatalog.ToWorkerRequest(update).ButtonEvents!;
        Assert.Equal("Down", workerEvents[0].Event);
        Assert.Equal("InvertBitInTag", workerEvents[0].Function);
        Assert.Equal("StatusWord", workerEvents[0].TagName);
        Assert.Equal(0, workerEvents[0].BitNumber);
        Assert.Equal("Release", workerEvents[1].Event);
        Assert.Equal(3, workerEvents[1].BitNumber);
        Assert.True(workerEvents[2].OverwriteExistingScript);
        Assert.Equal("Press", workerEvents[3].Event);
        Assert.Equal("Tags(\"TRIAL_2\").Write(1);", workerEvents[3].Script);
        var emptyUpdate = new HmiWriteOperationRequest
        {
            OperationId = "empty", Operation = "update_screen_item", ScreenName = "Main", ItemName = "Start",
        };
        Assert.False(HmiWriteCatalog.ValidateWrite([emptyUpdate]).IsValid);
    }

    [Fact]
    public void ButtonEventFunctions_AllowPressReleaseAndNativeDownUpEvents()
    {
        HmiWriteOperationRequest Create(params HmiButtonEventInfo[] events) => new()
        {
            OperationId = "create", Operation = "create_screen_item", ScreenName = "Main", ItemName = "Start",
            ItemType = "button", Left = 10, Top = 10, Width = 100, Height = 40, Text = "Start",
            ButtonEvents = events.ToList(),
        };

        var pressOnly = Create(new HmiButtonEventInfo { Event = "Press", Function = "InvertBitInTag", TagName = "TagA", BitNumber = 0 });
        var releaseOnly = Create(new HmiButtonEventInfo { Event = "Release", Function = "InvertBitInTag", TagName = "TagB", BitNumber = 7 });
        var both = Create(
            new HmiButtonEventInfo { Event = "Press", Function = "InvertBitInTag", TagName = "TagA", BitNumber = 0 },
            new HmiButtonEventInfo { Event = "Release", Function = "InvertBitInTag", TagName = "TagB", BitNumber = 7 });

        Assert.True(HmiWriteCatalog.ValidateWrite([pressOnly]).IsValid);
        Assert.True(HmiWriteCatalog.ValidateWrite([releaseOnly]).IsValid);
        Assert.True(HmiWriteCatalog.ValidateWrite([both]).IsValid);

        var nativeEvents = Create(
            new HmiButtonEventInfo { Event = "Down", Function = "InvertBitInTag", TagName = "TagA", BitNumber = 0 },
            new HmiButtonEventInfo { Event = "Up", Function = "InvertBitInTag", TagName = "TagB", BitNumber = 7 });
        Assert.True(HmiWriteCatalog.ValidateWrite([nativeEvents]).IsValid);
    }

    [Fact]
    public void ButtonEventFunctions_RejectUnsupportedEventFunctionAndMissingArguments()
    {
        HmiWriteOperationRequest Base() => new()
        {
            OperationId = "create", Operation = "create_screen_item", ScreenName = "Main", ItemName = "Start",
            ItemType = "button", Left = 10, Top = 10, Width = 100, Height = 40, Text = "Start",
            ButtonEvents = [new HmiButtonEventInfo { Event = "Press", Function = "InvertBitInTag", TagName = "TagA", BitNumber = 0 }],
        };
        var item = Base(); item.ButtonEvents![0].Event = "Activated";
        Assert.False(HmiWriteCatalog.ValidateWrite([item]).IsValid);
        item = Base(); item.ButtonEvents![0].Function = "SetBitInTag";
        Assert.False(HmiWriteCatalog.ValidateWrite([item]).IsValid);
        item = Base(); item.ButtonEvents![0].TagName = null;
        Assert.False(HmiWriteCatalog.ValidateWrite([item]).IsValid);
        item = Base(); item.ButtonEvents![0].BitNumber = null;
        Assert.False(HmiWriteCatalog.ValidateWrite([item]).IsValid);
        item = Base(); item.ButtonEvents![0].BitNumber = 256;
        Assert.False(HmiWriteCatalog.ValidateWrite([item]).IsValid);
    }

    [Fact]
    public void SetTagValueButtonEvent_RequiresExactPressAndPreservesValueToWorker()
    {
        var value = JsonSerializer.SerializeToElement(1);
        var create = new HmiWriteOperationRequest
        {
            OperationId = "create", Operation = "create_screen_item", ScreenName = "SHAPES1",
            ItemName = "BUTTON_SET_TRIAL_2", ItemType = "button", Left = 10, Top = 10, Width = 100, Height = 40, Text = "Set value",
            ButtonEvents = [new HmiButtonEventInfo
            {
                Event = "Press", Function = "SetTagValue", TagName = "TRIAL_2", Value = value
            }]
        };

        Assert.True(HmiWriteCatalog.ValidateWrite([create]).IsValid);
        var workerEvent = Assert.Single(HmiWriteCatalog.ToWorkerRequest(create).ButtonEvents!);
        Assert.Equal("Press", workerEvent.Event);
        Assert.Equal("SetTagValue", workerEvent.Function);
        Assert.Equal("TRIAL_2", workerEvent.TagName);
        Assert.Equal(JsonValueKind.Number, workerEvent.Value!.Value.ValueKind);
        Assert.Equal("1", workerEvent.Value.Value.GetRawText());

        foreach (var invalidEvent in new[] { "Click", "Tapped", "Down", "Release", "PressKey", "ClickLeftMouseButton" })
        {
            create.ButtonEvents![0].Event = invalidEvent;
            Assert.False(HmiWriteCatalog.ValidateWrite([create]).IsValid, invalidEvent);
        }
    }

    [Fact]
    public void SetTagValueButtonEvent_RejectsMissingOrUnsupportedValue()
    {
        HmiWriteOperationRequest Create(JsonElement? value) => new()
        {
            OperationId = "create", Operation = "create_screen_item", ScreenName = "SHAPES1",
            ItemName = "BUTTON_SET_TRIAL_2", ItemType = "button", Left = 10, Top = 10, Width = 100, Height = 40, Text = "Set value",
            ButtonEvents = [new HmiButtonEventInfo
            {
                Event = "Press", Function = "SetTagValue", TagName = "TRIAL_2", Value = value
            }]
        };

        Assert.False(HmiWriteCatalog.ValidateWrite([Create(null)]).IsValid);
        Assert.False(HmiWriteCatalog.ValidateWrite([Create(JsonSerializer.SerializeToElement((string?)null))]).IsValid);
        Assert.False(HmiWriteCatalog.ValidateWrite([Create(JsonSerializer.SerializeToElement(new[] { 1, 2 }))]).IsValid);
        Assert.False(HmiWriteCatalog.ValidateWrite([Create(JsonSerializer.SerializeToElement(new { value = 1 }))]).IsValid);
        Assert.True(HmiWriteCatalog.ValidateWrite([Create(JsonSerializer.SerializeToElement(true))]).IsValid);
        Assert.True(HmiWriteCatalog.ValidateWrite([Create(JsonSerializer.SerializeToElement("ON"))]).IsValid);
    }

    [Fact]
    public void ButtonEvents_RejectInvalidOrConflictingDefinitions()
    {
        HmiWriteOperationRequest Base() => new()
        {
            OperationId = "create", Operation = "create_screen_item", ScreenName = "Main", ItemName = "Start",
            ItemType = "button", Left = 10, Top = 10, Width = 100, Height = 40, Text = "Start",
            ButtonEvents = [new() { Event = "Tapped", Script = "return true;" }],
        };
        var item = Base();
        item.ButtonEvents!.Add(new() { Event = "tapped", Script = "return false;" });
        Assert.False(HmiWriteCatalog.ValidateWrite([item]).IsValid);
        item = Base(); item.ButtonEvents![0].Script = " ";
        Assert.False(HmiWriteCatalog.ValidateWrite([item]).IsValid);
        item = Base(); item.ButtonAction = "setBit"; item.TagName = "X";
        Assert.False(HmiWriteCatalog.ValidateWrite([item]).IsValid);
        item = Base(); item.ItemType = "rectangle";
        Assert.False(HmiWriteCatalog.ValidateWrite([item]).IsValid);
    }
    [Fact]
    public void WorkerRequest_NormalizesEventTextAndPreservesOriginalSelector()
    {
        var op = new HmiWriteOperationRequest
        {
            OperationId = "one", Operation = "update_alarm", HmiName = "alias", AlarmName = "A", AlarmKind = "discrete",
            EventText = [new("en-US", "a&b<c")], InfoText = [new("en-US", "a&b<c")],
        };
        var result = HmiWriteCatalog.ToWorkerRequest(op);
        Assert.Equal("alias", result.HmiName);
        Assert.Equal("<body><p>a&amp;b&lt;c</p></body>", result.EventText![0].Text);
        Assert.Equal("a&b<c", result.InfoText![0].Text);
        Assert.Equal("a&b<c", op.EventText[0].Text);
    }    [Fact]
    public void PartialOutcome_SurvivesWorkerEnvelopeAndHostResultCopy()
    {
        var outcome = new HmiWriteOutcomeInfo
        {
            ObjectName = "Tag", AppliedProperties = ["Name", "Connection"],
            FailedProperty = "PlcTag", Cleanup = "deleted", CleanupMessage = null,
        };
        var failure = new TiaMcpServer.OpennessWorker.Worker.WorkerOperationException(
            TiaMcpServer.Contracts.Worker.WorkerFailureCategories.WorkerOperationFailed,
            "setter failed", hmiWriteOutcome: outcome);
        var wire = TiaMcpServer.Contracts.Json.WorkerJson.SerializePayload(new TiaMcpServer.Contracts.Worker.WorkerResponse
        {
            Success = false, HmiWriteOutcome = failure.HmiWriteOutcome,
            Error = failure.Message, FailureCategory = failure.FailureCategory,
        });
        var decoded = JsonSerializer.Deserialize<TiaMcpServer.Contracts.Worker.WorkerResponse>(
            wire, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
        Assert.Equal("deleted", decoded.HmiWriteOutcome!.Cleanup);
        Assert.Equal(["Name", "Connection"], decoded.HmiWriteOutcome.AppliedProperties);
        var result = TiaMcpServer.Worker.WorkerCallResult.Fail(failure.FailureCategory, failure.Message)
            with { HmiWriteOutcome = decoded.HmiWriteOutcome };
        Assert.Same(decoded.HmiWriteOutcome, (result with { Error = "identity changed" }).HmiWriteOutcome);
        Assert.Null(result.HmiWriteOutcome.CleanupMessage);
    }    [Theory]
    [InlineData(TiaMcpServer.Contracts.Safety.McpAccessMode.ReadOnly, 12)]
    [InlineData(TiaMcpServer.Contracts.Safety.McpAccessMode.ReadWrite, 0)]
    [InlineData(TiaMcpServer.Contracts.Safety.McpAccessMode.Full, 0)]
    public void AccessMode_UsesSharedPolicy(TiaMcpServer.Contracts.Safety.McpAccessMode mode, int denied)
    {
        var operations = HmiWriteCatalog.OperationNames.Select((name, i) =>
            new HmiWriteOperationRequest { Operation = name, OperationId = i.ToString() }).ToArray();
        Assert.Equal(denied, HmiWriteCatalog.ValidateAccessMode(operations, mode).Count);
    }}
