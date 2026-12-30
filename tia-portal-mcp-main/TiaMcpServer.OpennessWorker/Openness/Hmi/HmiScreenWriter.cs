using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Drawing;
using Siemens.Engineering;
using Siemens.Engineering.HmiUnified;
using Siemens.Engineering.HmiUnified.UI.Base;
using Siemens.Engineering.HmiUnified.UI.Screens;
using TiaMcpServer.Contracts.Hmi;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.OpennessWorker.Worker;
using static TiaMcpServer.OpennessWorker.Openness.Hmi.HmiWriteRun;

namespace TiaMcpServer.OpennessWorker.Openness.Hmi;

/// <summary>Creates Unified screens and positioned screen items through the native Openness compositions.</summary>
public static class HmiScreenWriter
{
    private static readonly IReadOnlyDictionary<string, string> ItemTypes = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["button"] = "Siemens.Engineering.HmiUnified.ModernUI.Base.HmiButton",
        ["rectangle"] = "Siemens.Engineering.HmiUnified.UI.Shapes.HmiRectangle",
        ["ellipse"] = "Siemens.Engineering.HmiUnified.UI.Base.HmiEllipse",
        ["circle"] = "Siemens.Engineering.HmiUnified.UI.Shapes.HmiCircle",
        ["text"] = "Siemens.Engineering.HmiUnified.UI.Shapes.HmiText",
        ["ioField"] = "Siemens.Engineering.HmiUnified.ModernUI.Widgets.HmiIOField",
    };

    /// <summary>
    /// Resolves screen item types from the Openness assemblies. Element widgets such as HmiIOField
    /// can live in a separate Siemens assembly that is not loaded until first use, so searching
    /// only the current AppDomain assembly list can incorrectly report a supported item as absent.
    /// </summary>
    private static Type ResolveScreenItemType(string itemType, string fullName)
    {
        // Keep item-type resolution isolated by item kind. The documented V21 name for
        // HmiButton is ModernUI.Base, while some installed Unified Openness builds expose
        // the same screen-item class from UI.Widgets. Both are native Openness types.
        // Do not change the I/O-field resolution path when adding button compatibility.
        var candidateNames = itemType switch
        {
            "ioField" => new[] { fullName, "Siemens.Engineering.HmiUnified.UI.Widgets.HmiIOField" },
            "button" => new[] { fullName, "Siemens.Engineering.HmiUnified.UI.Widgets.HmiButton" },
            // Native static Text is HmiText in UI.Shapes. Never substitute HmiTextBox:
            // it is a different Unified widget with different behavior and properties.
            "text" => new[] { fullName },
            _ => new[] { fullName }
        };

        Type? FindLoadedType()
        {
            var assemblies = AppDomain.CurrentDomain.GetAssemblies();
            foreach (var candidate in candidateNames)
            {
                var found = assemblies.Select(assembly => assembly.GetType(candidate, false))
                    .FirstOrDefault(type => type is not null);
                if (found is not null
                    && (itemType != "text" || typeof(HmiScreenItemBase).IsAssignableFrom(found)))
                    return found;
            }

            // Some Siemens releases move Unified screen-item CLR types between namespaces.
            // Resolve the requested native item by its exact CLR class name, but only when
            // the discovered type is assignable to HmiScreenItemBase. In particular, this
            // searches for HmiText without substituting HmiTextBox (a different widget).
            var fallbackTypeName = itemType switch
            {
                "button" => "HmiButton",
                "text" => "HmiText",
                _ => null
            };
            if (fallbackTypeName is not null)
            {
                var fallbackType = assemblies
                    .Where(assembly => assembly.GetName().Name?.StartsWith(
                        "Siemens.Engineering", StringComparison.OrdinalIgnoreCase) == true)
                    .SelectMany(GetLoadableTypes)
                    .FirstOrDefault(type => string.Equals(type.Name, fallbackTypeName, StringComparison.Ordinal)
                        && typeof(HmiScreenItemBase).IsAssignableFrom(type));
                if (fallbackType is not null)
                    return fallbackType;
            }

            return null;
        }

        static IEnumerable<Type> GetLoadableTypes(Assembly assembly)
        {
            try
            {
                return assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException exception)
            {
                return exception.Types.Where(type => type is not null).Cast<Type>();
            }
            catch (NotSupportedException)
            {
                return Array.Empty<Type>();
            }
        }

        var resolved = FindLoadedType();
        if (resolved is not null)
            return resolved;

        var directories = new[]
            {
                Path.GetDirectoryName(typeof(HmiScreen).Assembly.Location),
                Path.GetDirectoryName(typeof(HmiSoftware).Assembly.Location),
                AppDomain.CurrentDomain.BaseDirectory
            }
            .Where(directory => !string.IsNullOrWhiteSpace(directory) && Directory.Exists(directory))
            .Distinct(StringComparer.OrdinalIgnoreCase);

        foreach (var directory in directories)
        {
            // Load the Unified Openness assemblies lazily. In particular, the widget assembly
            // may not be loaded merely because HmiScreen/HmiSoftware types have been used.
            IEnumerable<string> candidates;
            try
            {
                candidates = Directory.EnumerateFiles(directory!, "Siemens.Engineering*.dll")
                    .Where(file =>
                    {
                        var name = Path.GetFileName(file);
                        return name.IndexOf("Hmi", StringComparison.OrdinalIgnoreCase) >= 0
                            || name.IndexOf("Unified", StringComparison.OrdinalIgnoreCase) >= 0
                            || name.IndexOf("WinCC", StringComparison.OrdinalIgnoreCase) >= 0;
                    })
                    .ToArray();
            }
            catch (IOException)
            {
                continue;
            }
            catch (UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var assemblyPath in candidates)
            {
                try
                {
                    Assembly.LoadFrom(assemblyPath);
                }
                catch (Exception exception) when (exception is FileLoadException
                    or FileNotFoundException or BadImageFormatException)
                {
                    // A version-specific or native-adjacent Siemens assembly may not be loadable
                    // in this worker. Continue searching; the final diagnostic reports the miss.
                }

                resolved = FindLoadedType();
                if (resolved is not null)
                    return resolved;
            }
        }

        var searched = string.Join("; ", directories);
        var siemensAssemblies = AppDomain.CurrentDomain.GetAssemblies()
            .Where(assembly => assembly.GetName().Name?.StartsWith("Siemens.Engineering", StringComparison.OrdinalIgnoreCase) == true)
            .ToArray();
        var loaded = string.Join(", ", siemensAssemblies
            .Select(assembly => assembly.GetName().Name)
            .Distinct(StringComparer.OrdinalIgnoreCase));
        var relatedTypes = itemType == "text"
            ? string.Join(", ", siemensAssemblies
                .SelectMany(GetLoadableTypes)
                .Where(type => type.Name.IndexOf("HmiText", StringComparison.OrdinalIgnoreCase) >= 0)
                .Select(type => $"{type.FullName} (screen-item: {typeof(HmiScreenItemBase).IsAssignableFrom(type)})")
                .Distinct(StringComparer.Ordinal))
            : null;
        throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
            $"TIA Portal does not expose screen item type '{itemType}'. Tried: {string.Join(", ", candidateNames)}. " +
            $"Searched Openness assembly directories: {searched}. Loaded Siemens assemblies: {loaded}. " +
            (itemType == "text" ? $"Related HmiText CLR types: {(string.IsNullOrEmpty(relatedTypes) ? "<none found>" : relatedTypes)}." : string.Empty));
    }

    public static HmiWriteOutcomeInfo CreateScreen(HmiSoftware software, HmiWriteRequestInfo write)
    {
        var outcome = HmiWriteExecutionScope.StartOutcome(write.ScreenName!);
        try
        {
            HmiWriteExecutionScope.RecordTarget(HmiWriteExecutionTargetInfo.Screen, null, write.ScreenName);
            HmiScreen? screen = null;
            Set(outcome, "Create", () => screen = CreateScreenNative(software.Screens, write.ScreenName!));
            HmiWriteExecutionScope.ObserveResultingName(() => screen!.Name);
            return outcome;
        }
        catch (EngineeringException ex) { throw Failure(ex, outcome); }
    }

    public static HmiWriteOutcomeInfo CreateItem(ProjectBase project, HmiSoftware software, HmiWriteRequestInfo write)
    {
        var outcome = HmiWriteExecutionScope.StartOutcome(write.ItemName!);
        try
        {
            var matches = HmiScreenReader.NamedScreens(software)
                .Where(s => string.Equals(s.Name, write.ScreenName, StringComparison.OrdinalIgnoreCase))
                .Take(2).ToArray();
            if (matches.Length == 0)
                throw new WorkerOperationException(WorkerFailureCategories.TargetNotFound, $"Screen '{write.ScreenName}' was not found.");
            if (matches.Length > 1)
                throw new WorkerOperationException(WorkerFailureCategories.TargetAmbiguous, $"Several screens are named '{write.ScreenName}'.");

            var screen = (HmiScreen)matches[0].Item;
            HmiWriteExecutionScope.RecordTarget(HmiWriteExecutionTargetInfo.ScreenItem, null, write.ItemName, containerName: write.ScreenName);
            var fullName = ItemTypes[write.ItemType!];
            var type = ResolveScreenItemType(write.ItemType!, fullName);
            HmiScreenItemBase? item = null;
            Set(outcome, "Create", () => item = CreateItemNative(screen.ScreenItems, type, write.ItemName!));
            if (write.ItemType == "circle")
            {
                if (write.Width != write.Height)
                    throw new WorkerOperationException(WorkerFailureCategories.ValidationError,
                        "A circle requires equal width and height. Use itemType 'ellipse' for a non-square shape.");

                var radius = checked((uint)(write.Width!.Value / 2));
                var centerX = checked(write.Left!.Value + (int)radius);
                var centerY = checked(write.Top!.Value + (int)radius);
                Set(outcome, "CenterX", () => ((IEngineeringObject)item!).SetAttribute("CenterX", centerX));
                Set(outcome, "CenterY", () => ((IEngineeringObject)item!).SetAttribute("CenterY", centerY));
                Set(outcome, "Radius", () => ((IEngineeringObject)item!).SetAttribute("Radius", radius));
            }
            else if (write.ItemType == "ellipse")
            {
                var radiusX = checked((uint)(write.Width!.Value / 2));
                var radiusY = checked((uint)(write.Height!.Value / 2));
                var centerX = checked(write.Left!.Value + (int)radiusX);
                var centerY = checked(write.Top!.Value + (int)radiusY);
                Set(outcome, "CenterX", () => ((IEngineeringObject)item!).SetAttribute("CenterX", centerX));
                Set(outcome, "CenterY", () => ((IEngineeringObject)item!).SetAttribute("CenterY", centerY));
                Set(outcome, "RadiusX", () => ((IEngineeringObject)item!).SetAttribute("RadiusX", radiusX));
                Set(outcome, "RadiusY", () => ((IEngineeringObject)item!).SetAttribute("RadiusY", radiusY));
            }
            else
            {
                Set(outcome, "Left", () => ((IEngineeringObject)item!).SetAttribute("Left", write.Left!.Value));
                Set(outcome, "Top", () => ((IEngineeringObject)item!).SetAttribute("Top", write.Top!.Value));
                Set(outcome, "Width", () => ((IEngineeringObject)item!).SetAttribute("Width", checked((uint)write.Width!.Value)));
                Set(outcome, "Height", () => ((IEngineeringObject)item!).SetAttribute("Height", checked((uint)write.Height!.Value)));
            }

            if (write.BackgroundColor is not null)
            {
                if (write.ItemType is not ("button" or "rectangle" or "ellipse" or "circle" or "text"))
                    throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                        "'backgroundColor' is supported for buttons, rectangles, ellipses/circles, and text boxes.");
                var backgroundColor = ColorTranslator.FromHtml(write.BackgroundColor);
                Set(outcome, "Background - color", () => SetScreenItemColor(item!, "BackColor", backgroundColor));
            }

            if (write.BorderColor is not null)
            {
                if (write.ItemType is not ("rectangle" or "ellipse" or "circle" or "text"))
                    throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                        "'borderColor' is supported for rectangles, ellipses/circles, and text boxes.");
                var borderColor = ColorTranslator.FromHtml(write.BorderColor);
                Set(outcome, "Border - color", () => SetScreenItemColor(item!, "BorderColor", borderColor));
            }

            if (write.TagName is not null)
                ApplyTag(outcome, software, item!, write);
            if (write.ButtonBackgroundDynamization is not null)
            {
                if (!IsItem(item!, "HmiButton"))
                    throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                        "'buttonBackgroundDynamization' is supported only for HMI buttons.");
                Set(outcome, "Button background-color single-bit tag dynamization",
                    () => BindButtonBackgroundDynamization(software, item!, write.ButtonBackgroundDynamization, write.InitializeButtonSingleBitMapping));
            }
            if (write.IoFieldProperties is not null)
                ApplyIoFieldProperties(outcome, software, item!, write.IoFieldProperties);

            if (write.ButtonEvents is not null)
            {
                if (!IsItem(item!, "HmiButton"))
                    throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                        "'buttonEvents' is supported only for HMI buttons.");
                Set(outcome, "Button events", () => BindButtonEvents(software, item!, write.ButtonEvents!));
            }

            if (write.Text is not null)
            {
                var textProperty = item!.GetType().GetProperty("Text", BindingFlags.Instance | BindingFlags.Public);
                if (textProperty?.GetValue(item) is not MultilingualText text)
                    throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                        $"Screen item type '{write.ItemType}' does not expose editable text through Openness.");
                var languages = HmiTextMapper.ProjectCultures(project);
                if (languages.Count == 0)
                    throw new WorkerOperationException(WorkerFailureCategories.TargetNotFound,
                        "The project has no active HMI text languages.");

                // A native HmiText stores its displayed caption as multilingual text.
                // Writing only the first project language can leave the currently displayed
                // language at the default value ("Text"). Apply the requested caption to
                // every active project language so the object visibly shows the supplied text.
                foreach (var language in languages)
                    HmiTextMapper.RequireProjectLanguage(project, language);
                // Native HmiText.Text must receive the caller's plain string.
                // Do not wrap this value in rich-text XML markup.
                Set(outcome, "Text", () =>
                {
                    foreach (var language in languages)
                    {
                        var textItem = text.Items.FirstOrDefault(i =>
                            string.Equals(i.Language.Culture.Name, language, StringComparison.OrdinalIgnoreCase))
                            ?? throw new WorkerOperationException(WorkerFailureCategories.TargetNotFound,
                                $"Text culture '{language}' was not found.");
                        HmiWriteExecutionScope.MarkPossible();
                        textItem.Text = write.Text!;
                    }
                });
            }

            if (write.ItemType == "text" &&
                (write.FontName is not null || write.FontSize is not null || write.Italic is not null ||
                 write.Strikethrough is not null || write.Underline is not null || write.FontWeight is not null ||
                 write.ForegroundColor is not null))
            {
                Set(outcome, "Font / Appearance", () => ApplyNativeTextAppearance(item!, write));
            }

            HmiWriteExecutionScope.ObserveResultingName(() => item!.Name);
            return outcome;
        }
        catch (Exception ex) when (ex is EngineeringException or WorkerOperationException)
        {
            throw Failure(ex, outcome);
        }
    }

    public static HmiWriteOutcomeInfo UpdateItem(ProjectBase project, HmiSoftware software, HmiWriteRequestInfo write)
    {
        var outcome = HmiWriteExecutionScope.StartOutcome(write.ItemName!);
        // NamedScreenItems uses the validation-qualified key "Screen/Item".
        // The write API receives the unqualified item name, so compare the actual item.Name
        // rather than the qualified validation key (which caused existing items to appear missing).
        var match = HmiScreenReader.NamedScreenItems(software, write.ScreenName!)
            .Where(x => string.Equals(
                HmiReadLog.Guard(() => ((HmiScreenItemBase)x.Item).Name, "A screen item name"),
                write.ItemName,
                StringComparison.OrdinalIgnoreCase))
            .Take(2).ToArray();
        if (match.Length == 0) throw new WorkerOperationException(WorkerFailureCategories.TargetNotFound, $"Screen item '{write.ItemName}' was not found on screen '{write.ScreenName}'.");
        if (match.Length > 1) throw new WorkerOperationException(WorkerFailureCategories.TargetAmbiguous, $"Several screen items are named '{write.ItemName}' on screen '{write.ScreenName}'.");
        var item = (HmiScreenItemBase)match[0].Item;
        // Update operations report the existing name as OriginalName so the host-side
        // execution contract can verify the exact screen item targeted by the mutation.
        HmiWriteExecutionScope.RecordTarget(HmiWriteExecutionTargetInfo.ScreenItem,
            () => item.Name, write.ItemName, containerName: write.ScreenName);
        if (IsItem(item, "HmiText") &&
            (write.FontName is not null || write.FontSize is not null || write.ForegroundColor is not null))
        {
            Set(outcome, "Font / Appearance", () => ApplyNativeTextAppearance(item, write));
        }

        // Shape color writes are separate from the I/O-field property pipeline.
        if (write.BackgroundColor is not null)
        {
            if (!IsItem(item, "HmiButton") && !IsItem(item, "HmiRectangle") && !IsItem(item, "HmiEllipse") && !IsItem(item, "HmiCircle") && !IsItem(item, "HmiTextBox"))
                throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                    "'backgroundColor' updates are supported for buttons, basic shapes, and text boxes.");
            var backgroundColor = ColorTranslator.FromHtml(write.BackgroundColor);
            Set(outcome, "Background - color", () => SetScreenItemColor(item, "BackColor", backgroundColor));
        }
        if (write.BorderColor is not null)
        {
            if (!IsItem(item, "HmiRectangle") && !IsItem(item, "HmiEllipse") && !IsItem(item, "HmiCircle") && !IsItem(item, "HmiTextBox"))
                throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                    "'borderColor' updates are supported for basic shapes and text boxes.");
            var borderColor = ColorTranslator.FromHtml(write.BorderColor);
            Set(outcome, "Border - color", () => SetScreenItemColor(item, "BorderColor", borderColor));
        }
        if (write.TagName is not null)
            ApplyTag(outcome, software, item, write);
        if (write.ButtonBackgroundDynamization is not null)
        {
            if (!IsItem(item, "HmiButton"))
                throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                    "'buttonBackgroundDynamization' is supported only for HMI buttons.");
            Set(outcome, "Button background-color single-bit tag dynamization",
                () => BindButtonBackgroundDynamization(software, item, write.ButtonBackgroundDynamization, write.InitializeButtonSingleBitMapping));
        }
        if (write.IoFieldProperties is not null)
            ApplyIoFieldProperties(outcome, software, item, write.IoFieldProperties);
        if (write.ButtonEvents is not null)
        {
            if (!IsItem(item, "HmiButton"))
                throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                    "'buttonEvents' is supported only for HMI buttons.");
            Set(outcome, "Button events", () => BindButtonEvents(software, item, write.ButtonEvents!));
        }
        // Button label updates are deliberately button-only. This does not use or alter
        // the I/O-field property mapping path.
        if (write.Text is not null)
        {
            if (!IsItem(item, "HmiButton"))
                throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                    "'text' updates are currently supported only for HMI buttons.");
            var textProperty = item.GetType().GetProperty("Text", BindingFlags.Instance | BindingFlags.Public);
            if (textProperty?.GetValue(item) is not MultilingualText text)
                throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                    "The loaded TIA Portal Openness API does not expose editable button text.");
            var language = HmiTextMapper.ProjectCultures(project).FirstOrDefault()
                ?? throw new WorkerOperationException(WorkerFailureCategories.TargetNotFound,
                    "The project has no active HMI text language.");
            HmiTextMapper.RequireProjectLanguage(project, language);
            Set(outcome, "Button text", () => HmiTextMapper.Write(text, new[] { new HmiText(language, write.Text) }));
        }
        HmiWriteExecutionScope.ObserveResultingName(() => item.Name);
        return outcome;
    }

    // Aliases map the visible Unified property labels to the exact engineering attribute names.
    // Actual support is still decided at runtime from GetAttributeInfos(), never from this alias list.
    private static readonly IReadOnlyDictionary<string, string> IoFieldPropertyAliases =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Position.Left"] = "Left", ["Position.Top"] = "Top",
            ["Size.Width"] = "Width", ["Size.Height"] = "Height",
            ["Rotation.Angle"] = "RotationAngle",
            ["Rotation.Pivot.X"] = "RotationCenterX", ["Rotation.Pivot.Y"] = "RotationCenterY",
            ["Rotation.Pivot.Mode"] = "RotationCenterPlacement",
            ["Tooltip"] = "ToolTipText", ["Visibility"] = "Visible",
            // Exact labels shown in WinCC Unified Properties are accepted as request aliases.
            ["Background - color"] = "BackColor", ["Background.Color"] = "BackColor", ["BackColor"] = "BackColor",
            ["Foreground - color"] = "ForegroundColor", ["Foreground.Color"] = "ForegroundColor",
            ["ForeColor"] = "ForegroundColor", ["ForegroundColor"] = "ForegroundColor",
            ["Border.Color"] = "BorderColor", ["Border.Width"] = "BorderWidth",
            ["Mode"] = "IOFieldType", ["Font.Name"] = "Font.Name", ["Font.Size"] = "Font.Size",
            ["Font.Weight"] = "Font.Weight", ["Font.Italic"] = "Font.Italic",
            ["Font.Strikethrough"] = "Font.StrikeOut", ["Font.StrikeOut"] = "Font.StrikeOut",
            ["Font.Underline"] = "Font.Underline",
            ["Focus.ShowVisibility"] = "ShowFocusVisual",
            ["Alignment.Horizontal"] = "HorizontalTextAlignment",
            ["Alignment.Vertical"] = "VerticalTextAlignment",
            ["ProcessValue"] = "ProcessValue", ["OutputFormat"] = "OutputFormat",
            ["ShiftDecimalPlaces"] = "ShiftDecimalPlaces", ["Opacity"] = "Opacity",
            ["TabIndex"] = "TabIndex", ["Authorization"] = "Authorization",
            ["ExplicitUnlock"] = "RequireExplicitUnlock", ["OperatorControl"] = "Enabled",
            ["ConnectionQuality"] = "CurrentQuality", ["ConnectionStatus"] = "CurrentQuality"
        };

    private static void ApplyIoFieldProperties(HmiWriteOutcomeInfo outcome, HmiSoftware software,
        HmiScreenItemBase item, IEnumerable<HmiIoFieldPropertyChangeInfo> changes)
    {
        if (!IsItem(item, "HmiIOField") && !IsItem(item, "HmiSymbolicIOField"))
            throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                $"ioFieldProperties requires an I/O field; received '{item.GetType().Name}'.");

        var engineering = (IEngineeringObject)item;
        // The checked-in reference stubs intentionally expose only a subset of Siemens APIs.
        // Resolve self-description metadata reflectively so this source compiles against both
        // the stubs and the real V21 Openness assemblies. At runtime, the native API remains authoritative.
        var getInfos = engineering.GetType().GetMethod("GetAttributeInfos", BindingFlags.Instance | BindingFlags.Public)
            ?? typeof(IEngineeringObject).GetMethod("GetAttributeInfos", BindingFlags.Instance | BindingFlags.Public);
        if (getInfos is null)
            throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                "The installed TIA Portal Openness API does not expose IEngineeringObject.GetAttributeInfos().");
        var rawInfos = getInfos.Invoke(engineering, null) as System.Collections.IEnumerable
            ?? throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                "TIA Portal returned no attribute metadata for this I/O field.");

        var attributes = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        foreach (var rawInfo in rawInfos)
        {
            if (rawInfo is null) continue;
            var name = rawInfo.GetType().GetProperty("Name")?.GetValue(rawInfo)?.ToString();
            if (!string.IsNullOrWhiteSpace(name))
                attributes[name] = rawInfo;
        }

        foreach (var change in changes)
        {
            var requested = change.Property;
            var attribute = IoFieldPropertyAliases.TryGetValue(requested, out var mapped) ? mapped : requested;
            // Font is a nested HmiFontPart, not a scalar IEngineeringObject attribute.
            if (attribute.StartsWith("Font.", StringComparison.OrdinalIgnoreCase))
            {
                if (change.Mode != "static")
                    throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                        $"Font subproperty '{requested}' does not support this tag-dynamization path.");
                Set(outcome, requested, () => SetFontPart(item, attribute.Substring("Font.".Length), change.Value));
                continue;
            }

            // Try native typed properties before consulting GetAttributeInfos().
            // Siemens exposes BackColor, ForegroundColor and IOFieldType as CLR
            // properties; metadata may omit them or mark the engineering attribute
            // read-only even though the typed API supports setting it.
            if (change.Mode == "static")
            {
                // Authorization is documented as read-only for the standard HmiIOField.
                // It is writable for HmiSymbolicIOField only; do not attempt reflection or
                // generic SetAttribute on a standard field because that would misrepresent
                // an unsupported engineering operation as a writable feature.
                if (attribute.Equals("Authorization", StringComparison.OrdinalIgnoreCase)
                    && !IsItem(item, "HmiSymbolicIOField"))
                    throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                        "Authorization is read-only for the standard WinCC Unified HmiIOField in TIA Portal Openness. Set it manually in Properties > Security, or use a Symbolic I/O Field if that object type is appropriate.");

                // The Openness API uses ForegroundColor on documented HmiIOField versions;
                // some loaded Unified wrappers expose the equivalent CLR property as
                // ForeColor. Resolve both names against the actual runtime type.
                var directPropertyNames = attribute.Equals("BackColor", StringComparison.OrdinalIgnoreCase)
                    ? new[] { "BackColor" }
                    : attribute.Equals("ForegroundColor", StringComparison.OrdinalIgnoreCase)
                        ? new[] { "ForegroundColor", "ForeColor" }
                        : attribute.Equals("IOFieldType", StringComparison.OrdinalIgnoreCase)
                            ? new[] { "IOFieldType" }
                            : attribute.Equals("Authorization", StringComparison.OrdinalIgnoreCase)
                                ? new[] { "Authorization" }
                                : Array.Empty<string>();
                var directProperty = directPropertyNames
                    .Select(name => item.GetType().GetProperty(name,
                        BindingFlags.Instance | BindingFlags.Public | BindingFlags.IgnoreCase))
                    .FirstOrDefault(property => property?.CanWrite == true);
                if (directProperty is not null)
                {
                    if (change.Value is null)
                        throw new WorkerOperationException(WorkerFailureCategories.ValidationError,
                            $"Static property '{requested}' requires a value.");
                    Set(outcome, requested, () =>
                    {
                        var directValue = ConvertIoFieldValue(change.Value.Value, directProperty.PropertyType);
                        if (directValue is null && directProperty.PropertyType.IsValueType)
                            throw new WorkerOperationException(WorkerFailureCategories.ValidationError,
                                $"'{requested}' cannot be null.");
                        directProperty.SetValue(item, directValue);
                        var readBack = directProperty.GetValue(item);
                        if (!Equals(readBack, directValue))
                            throw new WorkerOperationException(WorkerFailureCategories.EngineeringRejected,
                                $"TIA Portal did not retain '{requested}' through native property '{directProperty.Name}'. Requested '{directValue}', read back '{readBack}'.");
                    });
                    continue;
                }
            }

            if (!attributes.TryGetValue(attribute, out var info))
                throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                    $"I/O-field property '{requested}' is not exposed by the installed TIA Portal Openness type '{item.GetType().FullName}'.");

            if (change.Mode == "dynamization")
            {
                if (change.DynamizationType != "tag")
                    throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                        $"Dynamization type '{change.DynamizationType}' is not implemented by the verified Openness path for '{requested}'.");
                if (requested.Equals("ConnectionQuality", StringComparison.OrdinalIgnoreCase)
                    || requested.Equals("ConnectionStatus", StringComparison.OrdinalIgnoreCase))
                    throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                        $"'{requested}' is a read-only quality/status value and cannot be tag-dynamized.");
                var hasSingleBitSettings = change.BitNumber is not null || change.ValueWhenBitOff is not null || change.ValueWhenBitOn is not null;
                if (!hasSingleBitSettings)
                {
                    Set(outcome, $"{requested} tag dynamization", () => BindTag(software, item, change.TagName!, attribute));
                    continue;
                }
                if (change.BitNumber is null || change.ValueWhenBitOff is null || change.ValueWhenBitOn is null)
                    throw new WorkerOperationException(WorkerFailureCategories.ValidationError,
                        $"Single-bit dynamization for '{requested}' requires bitNumber, valueWhenBitOff, and valueWhenBitOn.");
                if (change.BitNumber < 0 || change.BitNumber > 63)
                    throw new WorkerOperationException(WorkerFailureCategories.ValidationError,
                        $"Single-bit dynamization bitNumber for '{requested}' must be between 0 and 63.");
                if (supportedBooleanProperty(attribute, info) != true)
                    throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                        $"Single-bit mapping for '{requested}' requires a Boolean engineering property.");
                Set(outcome, $"{requested} single-bit tag dynamization", () =>
                {
                    BindTag(software, item, change.TagName!, attribute);
                    ConfigureSingleBitMapping(item, attribute, change.BitNumber.Value,
                        change.ValueWhenBitOff.Value, change.ValueWhenBitOn.Value);
                });
                continue;
            }

            var accessMode = info.GetType().GetProperty("AccessMode")?.GetValue(info)?.ToString() ?? "Unknown";
            if (accessMode.IndexOf("Write", StringComparison.OrdinalIgnoreCase) < 0)
                throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                    $"I/O-field property '{requested}' exists but is not writable through Openness (AccessMode={accessMode}).");

            if (change.Value is null)
                throw new WorkerOperationException(WorkerFailureCategories.ValidationError,
                    $"Static property '{requested}' requires a value.");

            var supportedTypes = info.GetType().GetProperty("SupportedTypes")?.GetValue(info) as System.Collections.IEnumerable;
            var supportedType = supportedTypes?.Cast<object>()
                .Select(candidate => candidate as Type)
                .FirstOrDefault(candidate => candidate is not null);
            if (supportedType is null)
                throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                    $"Openness did not declare a supported value type for '{attribute}'.");

            object? value;
            try
            {
                value = ConvertIoFieldValue(change.Value.Value, supportedType);
                if (value is null && supportedType.IsValueType)
                    throw new InvalidOperationException($"Null is not valid for {supportedType.Name}.");
            }
            catch (Exception exception)
            {
                throw new WorkerOperationException(WorkerFailureCategories.ValidationError,
                    $"Value for '{requested}' cannot be converted to Openness type '{supportedType.Name}': {exception.Message}");
            }

            Set(outcome, requested, () => engineering.SetAttribute(attribute, value!));
            var actual = engineering.GetAttribute(attribute);
            if (!Equals(actual, value))
                throw new WorkerOperationException(WorkerFailureCategories.EngineeringRejected,
                    $"TIA Portal did not retain '{requested}'. Requested '{value}', read back '{actual}'.");
        }
    }

    private static object? ConvertIoFieldValue(System.Text.Json.JsonElement json, Type targetType)
    {
        var actualType = Nullable.GetUnderlyingType(targetType) ?? targetType;
        if (actualType == typeof(Color))
        {
            if (json.ValueKind != System.Text.Json.JsonValueKind.String)
                throw new InvalidOperationException("Color values must be strings such as '#RRGGBB' or '#AARRGGBB'.");
            var text = json.GetString()!;
            if (text.StartsWith("#", StringComparison.Ordinal))
            {
                if (text.Length == 7) return ColorTranslator.FromHtml(text);
                if (text.Length == 9)
                {
                    var argb = uint.Parse(text.Substring(1), System.Globalization.NumberStyles.HexNumber,
                        System.Globalization.CultureInfo.InvariantCulture);
                    return Color.FromArgb((int)argb);
                }
            }
            return Color.FromName(text);
        }
        if (actualType.IsEnum)
        {
            if (json.ValueKind != System.Text.Json.JsonValueKind.String)
                throw new InvalidOperationException($"Enum {actualType.Name} must be supplied by its named value.");
            var enumName = json.GetString()!;
            // The Unified properties grid labels this option "Input/Output"; the
            // Openness enum identifier is InputOutput (without the slash).
            if (string.Equals(enumName, "Input/Output", StringComparison.OrdinalIgnoreCase))
                enumName = "InputOutput";
            return Enum.Parse(actualType, enumName, true);
        }
        return System.Text.Json.JsonSerializer.Deserialize(json.GetRawText(), actualType);
    }

    private static void SetFontPart(HmiScreenItemBase item, string memberName, System.Text.Json.JsonElement? json)
    {
        if (json is null || json.Value.ValueKind == System.Text.Json.JsonValueKind.Undefined)
            throw new WorkerOperationException(WorkerFailureCategories.ValidationError, "A font subproperty requires a value.");
        var font = item.GetType().GetProperty("Font", BindingFlags.Instance | BindingFlags.Public)?.GetValue(item)
            ?? throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                "The screen item does not expose the HmiFontPart Font property.");
        var property = font.GetType().GetProperty(memberName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.IgnoreCase);
        if (property?.CanWrite != true)
            throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                $"The installed Openness API does not expose writable Font.{memberName}.");
        var targetType = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
        object? value;
        if (targetType.IsEnum)
        {
            if (json.Value.ValueKind != System.Text.Json.JsonValueKind.String)
                throw new WorkerOperationException(WorkerFailureCategories.ValidationError,
                    $"Font.{memberName} must be a named enum value.");
            value = Enum.Parse(targetType, json.Value.GetString()!, true);
        }
        else
            value = System.Text.Json.JsonSerializer.Deserialize(json.Value.GetRawText(), targetType);
        if (value is null && targetType.IsValueType)
            throw new WorkerOperationException(WorkerFailureCategories.ValidationError, $"Font.{memberName} cannot be null.");
        property.SetValue(font, value);
        var actual = property.GetValue(font);
        if (!Equals(actual, value))
            throw new WorkerOperationException(WorkerFailureCategories.EngineeringRejected,
                $"TIA Portal did not retain Font.{memberName}; read back '{actual}'.");
    }

    private static bool? supportedBooleanProperty(string attribute, object info)
    {
        var supportedTypes = info.GetType().GetProperty("SupportedTypes")?.GetValue(info) as System.Collections.IEnumerable;
        var types = supportedTypes?.Cast<object>().OfType<Type>().ToArray();
        if (types is null || types.Length == 0) return null;
        return types.Any(type => type == typeof(bool));
    }

    /// <summary>Configures the Siemens TagDynamization value converter with the documented Singlebit mapping table.</summary>
    private static void ConfigureSingleBitMapping(HmiScreenItemBase item, string propertyName, int bitNumber,
        bool valueWhenOff, bool valueWhenOn)
    {
        var dynamizations = item.GetType().GetProperty("Dynamizations", BindingFlags.Instance | BindingFlags.Public)?.GetValue(item)
            ?? throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                "The screen item does not expose Unified dynamizations.");
        var tagDynamization = ((System.Collections.IEnumerable)dynamizations).Cast<object>().FirstOrDefault(candidate =>
            string.Equals(candidate.GetType().GetProperty("PropertyName", BindingFlags.Instance | BindingFlags.Public)?.GetValue(candidate)?.ToString(),
                propertyName, StringComparison.OrdinalIgnoreCase));
        if (tagDynamization is null)
            throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                $"TIA Portal did not create a tag dynamization for '{propertyName}'.");

        var converter = tagDynamization.GetType().GetProperty("ValueConverter", BindingFlags.Instance | BindingFlags.Public)?.GetValue(tagDynamization)
            ?? throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                $"Tag dynamization for '{propertyName}' does not expose ValueConverter.");
        var mappingTable = converter.GetType().GetProperty("MappingTable", BindingFlags.Instance | BindingFlags.Public)?.GetValue(converter)
            ?? throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                $"Tag dynamization for '{propertyName}' does not expose MappingTable.");

        var conditionProperty = mappingTable.GetType().GetProperty("ConditionType", BindingFlags.Instance | BindingFlags.Public);
        if (conditionProperty?.CanWrite != true || !conditionProperty.PropertyType.IsEnum)
            throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                "The installed Openness API does not expose a writable MappingTable.ConditionType enum.");
        var singleBitCondition = Enum.GetNames(conditionProperty.PropertyType)
            .FirstOrDefault(name => string.Equals(name, "Singlebit", StringComparison.OrdinalIgnoreCase))
            ?? throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                "The installed Openness API does not expose ConditionType.Singlebit.");
        conditionProperty.SetValue(mappingTable, Enum.Parse(conditionProperty.PropertyType, singleBitCondition));

        var entries = mappingTable.GetType().GetProperty("Entries", BindingFlags.Instance | BindingFlags.Public)?.GetValue(mappingTable)
            ?? throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                "The installed Openness API does not expose MappingTable.Entries.");
        if (((System.Collections.IEnumerable)entries).Cast<object>().Any())
            throw new WorkerOperationException(WorkerFailureCategories.EngineeringRejected,
                $"The existing '{propertyName}' mapping table is not empty. Refusing to append duplicate Singlebit entries.");

        var create = entries.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public).FirstOrDefault(method =>
        {
            if (method.Name != "Create" || method.GetParameters().Length != 1) return false;
            var parameterType = method.GetParameters()[0].ParameterType;
            return parameterType.IsEnum && parameterType.Name == "BitDynamizationType";
        }) ?? throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
            "The installed Openness API does not expose MappingTable.Entries.Create(BitDynamizationType).");
        var bitType = create.GetParameters()[0].ParameterType;
        var singleBitName = Enum.GetNames(bitType).FirstOrDefault(name => string.Equals(name, "SingleBit", StringComparison.OrdinalIgnoreCase))
            ?? throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                "The installed Openness API does not expose BitDynamizationType.SingleBit.");
        var created = create.Invoke(entries, new[] { Enum.Parse(bitType, singleBitName) })
            ?? throw new WorkerOperationException(WorkerFailureCategories.WorkerOperationFailed,
                "TIA Portal returned no SingleBit mapping entries.");

        var bitMask = 1UL << bitNumber;
        var offEntry = GetIndexedEntry(created, 0);
        var onEntry = GetIndexedEntry(created, 1);
        SetMappingEntryValue(offEntry, "Condition", 0UL);
        SetMappingEntryValue(offEntry, "Relevant", bitMask);
        SetMappingEntryValue(offEntry, "Value", valueWhenOff);
        SetMappingEntryValue(onEntry, "Condition", bitMask);
        SetMappingEntryValue(onEntry, "Relevant", bitMask);
        SetMappingEntryValue(onEntry, "Value", valueWhenOn);
    }

    private static object GetIndexedEntry(object collection, int index)
    {
        if (collection is System.Collections.IList list && list.Count > index) return list[index]!;
        var item = collection.GetType().GetProperty("Item", BindingFlags.Instance | BindingFlags.Public);
        if (item?.GetValue(collection, new object[] { index }) is { } value) return value;
        throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
            $"TIA Portal did not return SingleBit mapping entry {index}.");
    }

    private static void SetMappingEntryValue(object entry, string propertyName, object value)
    {
        var property = entry.GetType().GetProperty(propertyName, BindingFlags.Instance | BindingFlags.Public);
        if (property?.CanWrite != true)
            throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                $"The installed Openness API does not expose a writable mapping-entry '{propertyName}' property.");
        var targetType = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
        var converted = Convert.ChangeType(value, targetType, System.Globalization.CultureInfo.InvariantCulture);
        property.SetValue(entry, converted);
    }

    /// <summary>Writes a native Unified basic-shape color property and verifies the stored value.</summary>
    /// <summary>
    /// Applies only explicitly requested properties from the native HmiText property grid.
    /// Font sub-properties are accessed through the native Font object; no TextBox fallback
    /// or changes to other screen-item types are made.
    /// </summary>
    private static void ApplyNativeTextAppearance(HmiScreenItemBase item, HmiWriteRequestInfo write)
    {
        if (!IsItem(item, "HmiText"))
            throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                "Font and foreground styling are supported only for native HmiText objects.");

        // Reuse the same HmiFontPart property writer already used by ioFieldProperties.
        // This keeps the I/O-field pipeline untouched while applying identical typed
        // property conversion and read-back validation to native Text objects.
        if (write.FontName is not null)
        {
            // HmiFontPart exposes the font-family selector as FontName (HmiFontName enum).
            // SetFontPart resolves the enum using the loaded V21 API type.
            SetFontPart(item, "Name", System.Text.Json.JsonSerializer.SerializeToElement(write.FontName));
        }
        if (write.FontSize is not null)
        {
            if (write.FontSize <= 0)
                throw new WorkerOperationException(WorkerFailureCategories.ValidationError,
                    "fontSize must be greater than zero.");
            SetFontPart(item, "Size", System.Text.Json.JsonSerializer.SerializeToElement(write.FontSize.Value));
        }
        if (write.ForegroundColor is not null)
        {
            var color = ColorTranslator.FromHtml(write.ForegroundColor);

            // Native Unified Text uses ForeColor (the property-grid caption is
            // "Foreground - color"). Do not use the I/O-field ForegroundColor alias.
            var property = item.GetType().GetProperty("ForeColor",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.IgnoreCase);
            if (property?.PropertyType != typeof(Color))
                throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                    "Native HmiText does not expose the documented ForeColor property.");

            if (property.CanWrite)
                property.SetValue(item, color);
            else
                ((IEngineeringObject)item).SetAttribute("ForeColor", color);

            var actual = property.GetValue(item) as Color?;
            if (actual is null || actual.Value.ToArgb() != color.ToArgb())
            {
                var engineeringValue = ((IEngineeringObject)item).GetAttribute("ForeColor");
                if (engineeringValue is not Color stored || stored.ToArgb() != color.ToArgb())
                    throw new WorkerOperationException(WorkerFailureCategories.EngineeringRejected,
                        $"TIA Portal did not retain HmiText.ForeColor = {ColorTranslator.ToHtml(color)}.");
            }
        }
    }

    private static void SetScreenItemColor(HmiScreenItemBase item, string propertyName, Color color)
    {
        var property = item.GetType().GetProperty(propertyName, BindingFlags.Instance | BindingFlags.Public);
        if (property?.CanWrite == true && property.PropertyType == typeof(Color))
        {
            property.SetValue(item, color);
            var actual = property.GetValue(item);
            if (actual is Color actualColor && actualColor.ToArgb() == color.ToArgb())
                return;
        }

        // Some Unified Openness versions expose shape colors through the engineering
        // attribute interface even when the CLR property setter is not public.
        ((IEngineeringObject)item).SetAttribute(propertyName, color);
        var readBack = ((IEngineeringObject)item).GetAttribute(propertyName);
        if (readBack is not Color stored || stored.ToArgb() != color.ToArgb())
            throw new WorkerOperationException(WorkerFailureCategories.EngineeringRejected,
                $"TIA Portal did not retain {item.GetType().Name}.{propertyName} = {ColorTranslator.ToHtml(color)}.");
    }

    private static bool IsItem(object item, string typeName)
    {
        for (var type = item.GetType(); type is not null; type = type.BaseType)
            if (type.Name == typeName) return true;
        return false;
    }

    /// <summary>Assigns the request's tag to an IO field or button: a property binding, or a button press action.</summary>
    private static void ApplyTag(HmiWriteOutcomeInfo outcome, HmiSoftware software, HmiScreenItemBase item, HmiWriteRequestInfo write)
    {
        var isIoField = IsItem(item, "HmiIOField");
        var isButton = IsItem(item, "HmiButton");
        if (!isIoField && !isButton)
            throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                $"Tag assignment supports only buttons and IO fields, not '{item.GetType().Name}'.");
        if (write.ButtonAction is not null)
        {
            if (!isButton)
                throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                    "'buttonAction' is supported only for HMI buttons.");
            Set(outcome, $"Press action: {write.ButtonAction}", () => BindButtonAction(software, item, write.TagName!, write.ButtonAction!));
            return;
        }
        var propertyName = write.TagProperty ?? (isIoField ? "ProcessValue" : "Visible");
        if (isButton && propertyName == "ProcessValue")
            throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                "Buttons support tagProperty Visible or Enabled; use buttonAction to drive a tag from a press.");
        if (isIoField && propertyName is not ("ProcessValue" or "Visible" or "Enabled"))
            throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                "IO field tag dynamization currently supports 'ProcessValue', 'Visible', or 'Enabled'.");
        // In WinCC Unified, General > Process value is selected in the Dynamization column.
        // It is a TagDynamization, not a direct string-valued ProcessValue assignment.
        Set(outcome, isIoField && propertyName == "ProcessValue" ? "Process value dynamization" : $"Tag dynamization: {propertyName}",
            () => BindTag(software, item, write.TagName!, propertyName));
    }

    /// <summary>Creates or replaces the requested Unified HMI event handlers and their JavaScript bodies.</summary>
    private static void BindButtonEvents<TEvent>(HmiSoftware software, HmiScreenItemBase item, IEnumerable<TEvent> requested)
    {
        var handlers = item.GetType().GetProperty("EventHandlers", BindingFlags.Instance | BindingFlags.Public)?.GetValue(item)
            ?? throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                "The loaded TIA Portal Openness API does not expose EventHandlers on HmiButton.");
        var create = handlers.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public)
            .FirstOrDefault(method => method.Name == "Create" && !method.IsGenericMethodDefinition
                && method.GetParameters().Length == 1 && method.GetParameters()[0].ParameterType.IsEnum)
            ?? throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                "The loaded TIA Portal Openness API does not expose EventHandlers.Create(<event type>).");
        var eventType = create.GetParameters()[0].ParameterType;
        var available = Enum.GetNames(eventType);
        foreach (var entry in requested)
        {
            if (entry is null)
                throw new WorkerOperationException(WorkerFailureCategories.ValidationError, "Button event entries cannot be null.");
            var entryType = entry.GetType();
            var eventNameValue = entryType.GetProperty("Event", BindingFlags.Instance | BindingFlags.Public)?.GetValue(entry)?.ToString();
            var scriptValue = entryType.GetProperty("Script", BindingFlags.Instance | BindingFlags.Public)?.GetValue(entry)?.ToString();
            var functionValue = entryType.GetProperty("Function", BindingFlags.Instance | BindingFlags.Public)?.GetValue(entry)?.ToString();
            var tagNameValue = entryType.GetProperty("TagName", BindingFlags.Instance | BindingFlags.Public)?.GetValue(entry)?.ToString();
            var bitNumberValue = entryType.GetProperty("BitNumber", BindingFlags.Instance | BindingFlags.Public)?.GetValue(entry);
            var overwriteExistingScript = entryType.GetProperty("OverwriteExistingScript", BindingFlags.Instance | BindingFlags.Public)?.GetValue(entry) is true;
            if (string.IsNullOrWhiteSpace(eventNameValue))
                throw new WorkerOperationException(WorkerFailureCategories.ValidationError,
                    "Each button event entry must expose a nonblank Event value.");

            string? scriptBody = scriptValue;
            string eventLookup = eventNameValue;
            // In the V21 Openness event enum, Down is the physical button-press edge
            // shown as "Press" in the Unified editor. Tapped is the completed
            // left-mouse click and must never be used as a fallback for Press.
            if (functionValue is null && string.Equals(eventLookup, "Press", StringComparison.OrdinalIgnoreCase))
            {
                eventLookup = available.FirstOrDefault(name => string.Equals(name, "Down", StringComparison.OrdinalIgnoreCase))
                    ?? throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                        $"The requested Press event cannot be mapped safely. Available event types: {string.Join(", ", available)}. No event was created.");
            }
            if (functionValue is not null)
            {
                if (eventNameValue is not ("Press" or "Down"))
                    throw new WorkerOperationException(WorkerFailureCategories.ValidationError,
                        $"'{functionValue}' is supported only for the button Press/Down event.");

                if (functionValue == "InvertBitInTag")
                {
                    if (string.IsNullOrWhiteSpace(tagNameValue) || bitNumberValue is null)
                        throw new WorkerOperationException(WorkerFailureCategories.ValidationError,
                            "'InvertBitInTag' requires tagName and bitNumber.");
                    var bitNumber = Convert.ToInt32(bitNumberValue, System.Globalization.CultureInfo.InvariantCulture);
                    if (bitNumber < 0 || bitNumber > 63)
                        throw new WorkerOperationException(WorkerFailureCategories.ValidationError,
                            "'InvertBitInTag' bitNumber must be between 0 and 63.");
                    var tag = HmiTagLookup.FindUnique(software, tagNameValue, describe: true);
                    BindNativeInvertBitFunction(item, tag.Name, bitNumber, eventNameValue);
                    continue;
                }

                throw new WorkerOperationException(WorkerFailureCategories.ValidationError,
                    $"'buttonEvents.function' does not support '{functionValue}'. For JavaScript, omit Function and supply the complete code in Script. The only supported native function is InvertBitInTag.");
            }
            // The event handler wrapper is generated by TIA Portal. The Script
            // field contains only the caller-generated JavaScript body; preserve it
            // exactly instead of parsing or rewriting JavaScript in the MCP worker.
            if (string.IsNullOrWhiteSpace(scriptBody))
                throw new WorkerOperationException(WorkerFailureCategories.ValidationError,
                    "The button event Script field is missing or empty. Claude must send the complete JavaScript in buttonEvents[].script; the MCP server will not generate a replacement.");
            var eventName = available.FirstOrDefault(name => string.Equals(name, eventLookup, StringComparison.OrdinalIgnoreCase))
                ?? throw new WorkerOperationException(WorkerFailureCategories.ValidationError,
                    $"Unknown button event '{eventNameValue}'. Available events: {string.Join(", ", available)}.");
            var existing = ((System.Collections.IEnumerable)handlers).Cast<object>().FirstOrDefault(handler =>
                string.Equals(handler.GetType().GetProperty("EventType", BindingFlags.Instance | BindingFlags.Public)?.GetValue(handler)?.ToString(),
                    eventName, StringComparison.OrdinalIgnoreCase));
            var handler = existing ?? Invoke(create, handlers, new[] { Enum.Parse(eventType, eventName, true) });
            // TIA Portal creates and owns the export-function wrapper when the event
            // handler is created. ScriptCode must contain only the handler body;
            // writing another export function here nests a duplicate wrapper.
            SetButtonEventScript(handler, scriptBody, overwriteExistingScript);
        }
    }

    private static string JavaScriptIdentifier(string value)
    {
        var chars = value.Select((c, i) => (c, i))
            .Select(x => (char.IsLetterOrDigit(x.c) || x.c is '_' or '$') && (x.i != 0 || !char.IsDigit(x.c)) ? x.c : '_')
            .ToArray();
        return chars.Length == 0 ? "_" : new string(chars);
    }
    private static readonly string[] PressEventNames = { "Tapped", "Press", "Pressed", "Down", "Activated", "Click" };

    /// <summary>
    /// Writes a press event handler script (set, reset or invert a Bool tag) through reflection, because the
    /// event handler API differs between Openness versions. Reuses an existing handler for the same event.
    /// </summary>
    private static void BindButtonAction(HmiSoftware software, HmiScreenItemBase item, string tagName, string action)
    {
        if (action == "invertBit")
        {
            var tag = HmiTagLookup.FindUnique(software, tagName, describe: true);
            BindNativeInvertBitFunction(item, tag.Name, 0, "Press");
            return;
        }

        throw new WorkerOperationException(WorkerFailureCategories.ValidationError,
            "'buttonAction' no longer generates JavaScript inside the MCP server. Have Claude generate the required JavaScript and supply it through buttonEvents[].script.");
    }

    // In Unified Openness, EventHandler.Script is an IHmiScript object, not a string.
    // Use the published IHmiScript interface for COM-backed objects, then reacquire
    // the Script object from the handler to verify that TIA Portal retained the write.
    private static void SetButtonEventScript(object handler, string scriptCode, bool overwriteExistingScript = true)
    {
        if (string.IsNullOrWhiteSpace(scriptCode))
            throw new WorkerOperationException(WorkerFailureCategories.ValidationError,
                "Refusing to write an empty button event script. Supply JavaScript in the Script field.");

        var scriptProperty = handler.GetType().GetProperty("Script", BindingFlags.Instance | BindingFlags.Public)
            ?? throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                "The button event handler does not expose its IHmiScript Script object.");
        var scriptContainer = scriptProperty.GetValue(handler)
            ?? throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                "TIA Portal returned no IHmiScript object for the button event handler.");

        var scriptCodeProperty = ResolveHmiScriptCodeProperty(scriptContainer.GetType());
        if (scriptCodeProperty.CanRead != true || scriptCodeProperty.CanWrite != true ||
            scriptCodeProperty.PropertyType != typeof(string))
            throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                $"The button event IHmiScript object '{scriptContainer.GetType().FullName}' does not expose readable/writable string ScriptCode.");

        var currentScript = scriptCodeProperty.GetValue(scriptContainer) as string ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(currentScript) &&
            !string.Equals(NormalizeScriptLineEndings(currentScript), NormalizeScriptLineEndings(scriptCode), StringComparison.Ordinal) &&
            !overwriteExistingScript)
            throw new WorkerOperationException(WorkerFailureCategories.ValidationError,
                "This button event already contains a JavaScript handler. Set overwriteExistingScript=true only if you intend to replace it.");

        if (string.Equals(NormalizeScriptLineEndings(currentScript),
            NormalizeScriptLineEndings(scriptCode), StringComparison.Ordinal))
            return;

        // Invoke the documented IHmiScript interface setter rather than a concrete
        // COM proxy property accessor, which may only update a transient wrapper.
        scriptCodeProperty.SetValue(scriptContainer, scriptCode);

        // Reacquire the Script object: reading the original proxy can return a stale
        // value even when the Openness setter has completed.
        var refreshedScript = scriptProperty.GetValue(handler)
            ?? throw new WorkerOperationException(WorkerFailureCategories.EngineeringRejected,
                "TIA Portal returned no IHmiScript object after assigning the button event ScriptCode.");
        var refreshedProperty = ResolveHmiScriptCodeProperty(refreshedScript.GetType());
        var actual = refreshedProperty.GetValue(refreshedScript) as string ?? string.Empty;
        if (!string.Equals(NormalizeScriptLineEndings(actual),
            NormalizeScriptLineEndings(scriptCode), StringComparison.Ordinal))
            throw new WorkerOperationException(WorkerFailureCategories.EngineeringRejected,
                $"TIA Portal did not retain the requested button event ScriptCode (requested {scriptCode.Length} characters; read back {actual.Length}).");
    }

    private static PropertyInfo ResolveHmiScriptCodeProperty(Type runtimeType)
    {
        var interfaceProperty = runtimeType.GetInterfaces()
            .Where(type => string.Equals(type.Name, "IHmiScript", StringComparison.Ordinal))
            .Select(type => type.GetProperty("ScriptCode", BindingFlags.Instance | BindingFlags.Public))
            .FirstOrDefault(property => property is not null);
        return interfaceProperty
            ?? runtimeType.GetProperty("ScriptCode", BindingFlags.Instance | BindingFlags.Public)
            ?? throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                $"The button event IHmiScript object '{runtimeType.FullName}' does not expose ScriptCode.");
    }

    private static string NormalizeScriptLineEndings(string value) =>
        value.Replace("\r\n", "\n").Replace('\r', '\n');

    private static void BindNativeInvertBitFunction(HmiScreenItemBase item, string tagName, int bitNumber, string requestedEvent)
    {
        BindNativeButtonSystemFunction(item, "InvertBitInTag", requestedEvent, new Dictionary<string, string>
        {
            ["Tag"] = QuoteFunctionString(tagName),
            ["Bit number"] = bitNumber.ToString(System.Globalization.CultureInfo.InvariantCulture)
        });
    }

    /// <summary>
    /// Creates a native WinCC Unified system function on the requested button event.
    /// Shared by native function handlers to keep existing InvertBitInTag behavior intact.
    /// </summary>
    private static void BindNativeButtonSystemFunction(HmiScreenItemBase item, string requestedFunction,
        string requestedEvent, IReadOnlyDictionary<string, string> parameterExpressions)
    {
        // PluginProvider and the function-composition types live in the separate
        // Siemens.Engineering.Sivarc assembly. TIA Portal does not necessarily load that
        // assembly when a Unified screen is opened, so searching only the current AppDomain
        // falsely reports that native function-list configuration is unavailable.
        var sivarcAssembly = EnsureSiVarcAssemblyLoaded();
        var assemblies = AppDomain.CurrentDomain.GetAssemblies();
        var pluginProviderType = GetLoadableTypes(sivarcAssembly!)
            .FirstOrDefault(type => type.Name == "PluginProvider");
        if (pluginProviderType is null)
            throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                $"SiVArc assembly '{sivarcAssembly?.FullName ?? "not loaded"}' was found, but it does not expose PluginProvider. " +
                "Native button function-list configuration requires a TIA Portal release whose installed SiVArc Openness API supports Unified HMI plug-in events (V21.1 or later).");

        var getService = item.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public)
            .FirstOrDefault(method => method.Name == "GetService" && method.IsGenericMethodDefinition
                && method.GetParameters().Length == 0);
        if (getService is null)
            throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                "The loaded HMI screen item does not expose GetService<T>() for native function-list access.");

        var provider = getService.MakeGenericMethod(pluginProviderType).Invoke(item, null)
            ?? throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                "TIA Portal did not return the native PluginProvider service for this button.");
        var events = pluginProviderType.GetProperty("Events", BindingFlags.Instance | BindingFlags.Public)?.GetValue(provider)
            ?? throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                "The native PluginProvider does not expose Events.");

        var find = events.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public)
            .FirstOrDefault(method => method.Name == "Find" && method.GetParameters().Length == 1);
        if (find is null)
            throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                "The native event composition does not expose Find(eventType).");

        var eventParameterType = find.GetParameters()[0].ParameterType;
        object eventKey;
        if (eventParameterType.IsEnum)
        {
            // A requested Press must never silently fall back to Down (or any mouse-click event).
            // Pressed is retained only as an API spelling alias for the same press action.
            var eventAliases = requestedEvent.Equals("Down", StringComparison.OrdinalIgnoreCase)
                ? new[] { "Down" }
                : new[] { "Press", "Pressed" };
            var eventName = eventAliases.Select(alias => Enum.GetNames(eventParameterType).FirstOrDefault(name =>
                string.Equals(name, alias, StringComparison.OrdinalIgnoreCase))).FirstOrDefault(name => name is not null);
            if (eventName is null)
                throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                    "The native event API does not expose a Press event.");
            eventKey = Enum.Parse(eventParameterType, eventName);
        }
        else if (eventParameterType == typeof(string))
            eventKey = requestedEvent.Equals("Down", StringComparison.OrdinalIgnoreCase) ? "Down" : "Press";
        else
            throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                $"Unsupported native event key type '{eventParameterType.FullName}'.");

        var pressEvent = find.Invoke(events, new[] { eventKey })
            ?? throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                "The native event composition did not return the button Press event.");
        var functions = pressEvent.GetType().GetProperty("Functions", BindingFlags.Instance | BindingFlags.Public)?.GetValue(pressEvent)
            ?? throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                "The native Press event does not expose a Functions composition.");

        var createFunction = functions.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public)
            .FirstOrDefault(method => method.Name == "CreateSystemFunction" && method.GetParameters().Length == 1
                && method.GetParameters()[0].ParameterType.IsEnum)
            ?? throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                "The native function composition does not expose CreateSystemFunction(SystemFunctionName).");

        var functionEnum = createFunction.GetParameters()[0].ParameterType;
        var functionName = Enum.GetNames(functionEnum).FirstOrDefault(name =>
            string.Equals(name, requestedFunction, StringComparison.OrdinalIgnoreCase));
        if (functionName is null)
            throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                $"The native system-function catalog does not expose {requestedFunction}.");

        var function = createFunction.Invoke(functions, new[] { Enum.Parse(functionEnum, functionName) })
            ?? throw new WorkerOperationException(WorkerFailureCategories.WorkerOperationFailed,
                $"TIA Portal did not create the native {requestedFunction} function.");
        var parameters = function.GetType().GetProperty("Parameters", BindingFlags.Instance | BindingFlags.Public)?.GetValue(function)
            ?? throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                $"The native {requestedFunction} function does not expose Parameters.");

        foreach (var parameter in parameterExpressions)
            SetNativeFunctionParameter(parameters, parameter.Key, parameter.Value);
    }

    /// <summary>
    /// Loads the optional SiVArc Openness assembly from the same PublicAPI directory as
    /// Siemens.Engineering.Base. It is intentionally loaded at runtime so the worker can
    /// still build against the reference stubs and run on installations without SiVArc.
    /// </summary>
    private static Assembly? EnsureSiVarcAssemblyLoaded()
    {
        var loaded = AppDomain.CurrentDomain.GetAssemblies()
            .FirstOrDefault(assembly => string.Equals(
                assembly.GetName().Name, "Siemens.Engineering.Sivarc", StringComparison.OrdinalIgnoreCase));
        if (loaded is not null)
            return loaded;

        var directories = new[]
        {
            Path.GetDirectoryName(typeof(TiaPortal).Assembly.Location),
            Path.GetDirectoryName(typeof(HmiSoftware).Assembly.Location),
            AppDomain.CurrentDomain.BaseDirectory
        }
        .Where(directory => !string.IsNullOrWhiteSpace(directory) && Directory.Exists(directory))
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToArray();

        foreach (var directory in directories)
        {
            var candidate = Path.Combine(directory!, "Siemens.Engineering.Sivarc.dll");
            if (!File.Exists(candidate))
                continue;

            try
            {
                return Assembly.LoadFrom(candidate);
            }
            catch (Exception exception) when (exception is FileLoadException
                or FileNotFoundException or BadImageFormatException)
            {
                throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                    $"Found SiVArc Openness assembly at '{candidate}', but could not load it: {exception.Message}");
            }
        }

        throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
            "The Siemens.Engineering.Sivarc.dll assembly was not found beside the loaded TIA Portal Openness assemblies. " +
            $"Searched: {string.Join("; ", directories)}. Install/enable the SiVArc Openness component for a supported TIA Portal release (Unified HMI plug-in event APIs require V21.1 or later).");
    }

    private static string QuoteFunctionString(string value)
    {
        var escaped = value.Replace("\\", "\\\\").Replace("\"", "\\\"");
        return $"\"{escaped}\"";
    }

    private static string NativeFunctionValueExpression(System.Text.Json.JsonElement value)
    {
        return value.ValueKind switch
        {
            System.Text.Json.JsonValueKind.True => "true",
            System.Text.Json.JsonValueKind.False => "false",
            System.Text.Json.JsonValueKind.Number => value.GetRawText(),
            System.Text.Json.JsonValueKind.String => QuoteFunctionString(value.GetString() ?? string.Empty),
            _ => throw new WorkerOperationException(WorkerFailureCategories.ValidationError,
                "'SetTagValue' value must be a string, number, or boolean JSON value.")
        };
    }

    private static void SetNativeFunctionParameter(object parameters, string parameterName, string expression)
    {
        var find = parameters.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public)
            .FirstOrDefault(method => method.Name == "Find" && method.GetParameters().Length == 1
                && method.GetParameters()[0].ParameterType == typeof(string));
        var parameter = find?.Invoke(parameters, new object[] { parameterName })
            ?? throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                $"The native function parameter '{parameterName}' was not found.");
        var valueExpression = parameter.GetType().GetProperty("ValueExpression", BindingFlags.Instance | BindingFlags.Public);
        if (valueExpression?.CanWrite != true || valueExpression.PropertyType != typeof(string))
            throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                $"The native function parameter '{parameterName}' does not expose writable ValueExpression.");
        valueExpression.SetValue(parameter, expression);
    }


    private static HmiScreen CreateScreenNative(HmiScreenComposition screens, string name)
    {
        var create = typeof(HmiScreenComposition).GetMethod("Create", new[] { typeof(string) })
            ?? throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                "The loaded TIA Portal Openness API does not expose HmiScreenComposition.Create(string).");
        return (HmiScreen)Invoke(create, screens, new object[] { name });
    }

    private static HmiScreenItemBase CreateItemNative(HmiScreenItemBaseComposition items, Type itemType, string name)
    {
        var create = typeof(HmiScreenItemBaseComposition).GetMethods(BindingFlags.Instance | BindingFlags.Public)
            .FirstOrDefault(method => method.Name == "Create" && method.IsGenericMethodDefinition
                && method.GetParameters().Length == 1 && method.GetParameters()[0].ParameterType == typeof(string))
            ?? throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                "The loaded TIA Portal Openness API does not expose HmiScreenItemBaseComposition.Create<T>(string).");
        return (HmiScreenItemBase)Invoke(create.MakeGenericMethod(itemType), items, new object[] { name });
    }

    /// <summary>
    /// Configures the native Unified button alternate-background-color tag animation.
    /// This button-only path intentionally does not call or modify the I/O-field property writer.
    /// </summary>
    private static void BindButtonBackgroundDynamization(HmiSoftware software, HmiScreenItemBase item,
        HmiButtonBackgroundDynamizationInfo request, bool initializeSingleBitMapping)
    {
        if (!IsItem(item, "HmiButton"))
            throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                "Button background dynamization requires an HmiButton.");

        var tag = HmiTagLookup.FindUnique(software, request.TagName, describe: true);
        var dataType = tag.GetType().GetProperty("DataType", BindingFlags.Instance | BindingFlags.Public)?.GetValue(tag)?.ToString();
        if (!string.Equals(dataType, "Bool", StringComparison.OrdinalIgnoreCase))
            throw new WorkerOperationException(WorkerFailureCategories.ValidationError,
                $"Button background single-bit dynamization requires a Bool HMI tag; '{request.TagName}' reports data type '{dataType ?? "unknown"}'.");

        // The requested target is the primary Unified BackColor property.
        // Do not substitute AlternateBackColor or AlternateBackgroundColor.
        const string propertyName = "BackColor";
        var colorOff = ColorTranslator.FromHtml(request.ColorWhenBitOff);
        var colorOn = ColorTranslator.FromHtml(request.ColorWhenBitOn);

        if (initializeSingleBitMapping)
        {
            var dynamizations = item.GetType()
                .GetProperty("Dynamizations", BindingFlags.Instance | BindingFlags.Public)?.GetValue(item)
                as System.Collections.IEnumerable
                ?? throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                    "HmiButton does not expose Unified dynamizations.");

            var matching = dynamizations.Cast<object>().Where(candidate =>
                string.Equals(
                    candidate.GetType().GetProperty("PropertyName", BindingFlags.Instance | BindingFlags.Public)?.GetValue(candidate)?.ToString(),
                    propertyName, StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();

            if (matching.Length > 1)
                throw new WorkerOperationException(WorkerFailureCategories.TargetAmbiguous,
                    "Several BackColor dynamizations were found on this button; no mapping was changed.");

            if (matching.Length == 0)
            {
                // First-time creation: create the TagDynamization and assign the HMI tag.
                BindTag(software, item, tag.Name, propertyName);
            }
            else
            {
                // Recover only the exact incomplete state left by an interrupted first-time
                // initialization: matching TagDynamization, ConditionType=None, zero rows.
                // Never replace a configured mapping or a dynamization bound to another tag.
                var existing = matching[0];
                if (!string.Equals(existing.GetType().Name, "TagDynamization", StringComparison.Ordinal))
                    throw new WorkerOperationException(WorkerFailureCategories.EngineeringRejected,
                        "A non-tag BackColor dynamization already exists. It was left unchanged.");

                var tagValue = existing.GetType().GetProperty("Tag", BindingFlags.Instance | BindingFlags.Public)?.GetValue(existing)?.ToString();
                if (!string.Equals(tagValue, tag.Name, StringComparison.OrdinalIgnoreCase))
                    throw new WorkerOperationException(WorkerFailureCategories.EngineeringRejected,
                        $"An incomplete BackColor dynamization is bound to '{tagValue ?? "<unknown>"}', not '{tag.Name}'. It was left unchanged.");

                var converter = existing.GetType().GetProperty("ValueConverter", BindingFlags.Instance | BindingFlags.Public)?.GetValue(existing)
                    ?? throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                        "The existing BackColor tag dynamization does not expose ValueConverter.");
                var table = converter.GetType().GetProperty("MappingTable", BindingFlags.Instance | BindingFlags.Public)?.GetValue(converter)
                    ?? throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                        "The existing BackColor tag dynamization does not expose MappingTable.");
                var conditionType = table.GetType().GetProperty("ConditionType", BindingFlags.Instance | BindingFlags.Public)?.GetValue(table)?.ToString();
                var rows = table.GetType().GetProperty("Entries", BindingFlags.Instance | BindingFlags.Public)?.GetValue(table)
                    as System.Collections.IEnumerable
                    ?? throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                        "The existing BackColor mapping does not expose its entries.");
                if (!string.Equals(conditionType, "None", StringComparison.OrdinalIgnoreCase)
                    || rows.Cast<object>().Any())
                    throw new WorkerOperationException(WorkerFailureCategories.EngineeringRejected,
                        $"A BackColor dynamization already exists (ConditionType='{conditionType ?? "unknown"}'). Only an empty, incomplete None mapping can be resumed; configured mappings are never overwritten.");
            }

            CreateButtonColorSingleBitMapping(item, propertyName, request.BitNumber, colorOff, colorOn);
            return;
        }

        // The dedicated setter must not rebind the tag or modify mapping metadata.
        // Verify the existing binding, then update only the two mapping Value colors.
        if (request.ValueOnly)
        {
            ConfigureButtonColorSingleBitMappingValuesOnly(
                item, propertyName, tag.Name, request.BitNumber, colorOff, colorOn);
            return;
        }

        // Preserve the established hmi_write behavior for existing callers.
        BindTag(software, item, tag.Name, propertyName);
        ConfigureButtonColorSingleBitMapping(item, propertyName, request.BitNumber, colorOff, colorOn);
    }

    /// <summary>
    /// Dedicated value-only path: verify the existing tag binding and Singlebit rows,
    /// read Condition/Relevant to identify OFF/ON, and write only mapping-entry Value.
    /// </summary>
    private static void ConfigureButtonColorSingleBitMappingValuesOnly(
        HmiScreenItemBase item, string propertyName, string expectedTagName, int bitNumber,
        Color colorWhenOff, Color colorWhenOn)
    {
        var dynamizations = item.GetType()
            .GetProperty("Dynamizations", BindingFlags.Instance | BindingFlags.Public)?.GetValue(item)
            as System.Collections.IEnumerable
            ?? throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                "HmiButton does not expose Unified dynamizations.");

        var tagDynamization = dynamizations.Cast<object>().SingleOrDefault(candidate =>
            string.Equals(
                candidate.GetType().GetProperty("PropertyName", BindingFlags.Instance | BindingFlags.Public)?.GetValue(candidate)?.ToString(),
                propertyName, StringComparison.OrdinalIgnoreCase));
        if (tagDynamization is null)
            throw new WorkerOperationException(WorkerFailureCategories.TargetNotFound,
                $"The existing button has no '{propertyName}' tag dynamization.");

        if (!string.Equals(tagDynamization.GetType().Name, "TagDynamization", StringComparison.Ordinal))
            throw new WorkerOperationException(WorkerFailureCategories.EngineeringRejected,
                $"The existing '{propertyName}' dynamization is not a TagDynamization. No mapping values were changed.");

        var boundTagName = tagDynamization.GetType()
            .GetProperty("Tag", BindingFlags.Instance | BindingFlags.Public)?.GetValue(tagDynamization)?.ToString();
        if (!string.Equals(boundTagName, expectedTagName, StringComparison.OrdinalIgnoreCase))
            throw new WorkerOperationException(WorkerFailureCategories.EngineeringRejected,
                $"The existing '{propertyName}' dynamization is bound to '{boundTagName ?? "<unknown>"}', not '{expectedTagName}'. No mapping values were changed.");

        var converter = tagDynamization.GetType()
            .GetProperty("ValueConverter", BindingFlags.Instance | BindingFlags.Public)?.GetValue(tagDynamization)
            ?? throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                "The existing button BackColor tag dynamization does not expose ValueConverter.");
        var mappingTable = converter.GetType()
            .GetProperty("MappingTable", BindingFlags.Instance | BindingFlags.Public)?.GetValue(converter)
            ?? throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                "The existing button BackColor tag dynamization does not expose MappingTable.");

        var conditionType = mappingTable.GetType()
            .GetProperty("ConditionType", BindingFlags.Instance | BindingFlags.Public)?.GetValue(mappingTable)?.ToString();
        if (!string.Equals(conditionType, "Singlebit", StringComparison.OrdinalIgnoreCase))
            throw new WorkerOperationException(WorkerFailureCategories.EngineeringRejected,
                $"The existing BackColor mapping is not Singlebit (ConditionType='{conditionType ?? "unavailable"}'). No mapping metadata was changed.");

        var entries = mappingTable.GetType()
            .GetProperty("Entries", BindingFlags.Instance | BindingFlags.Public)?.GetValue(mappingTable)
            as System.Collections.IEnumerable
            ?? throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                "The installed Openness API does not expose MappingTable.Entries.");
        var rows = entries.Cast<object>().ToArray();
        if (rows.Length != 2)
            throw new WorkerOperationException(WorkerFailureCategories.EngineeringRejected,
                $"The existing Singlebit mapping has {rows.Length} rows; exactly two are required. No mapping metadata was changed.");

        object? Read(object row, string name) =>
            row.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public)?.GetValue(row);
        static ulong AsUInt64(object? value, string name)
        {
            if (value is null)
                throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                    $"The existing Singlebit row does not expose readable {name} metadata.");
            try
            {
                return Convert.ToUInt64(value, System.Globalization.CultureInfo.InvariantCulture);
            }
            catch (Exception exception)
            {
                throw new WorkerOperationException(WorkerFailureCategories.EngineeringRejected,
                    $"Could not interpret existing mapping {name}: {exception.Message}");
            }
        }

        var mask = 1UL << bitNumber;
        var offRows = rows.Where(row => AsUInt64(Read(row, "Condition"), "Condition") == 0UL
            && AsUInt64(Read(row, "Relevant"), "Relevant") == mask).ToArray();
        var onRows = rows.Where(row => AsUInt64(Read(row, "Condition"), "Condition") == mask
            && AsUInt64(Read(row, "Relevant"), "Relevant") == mask).ToArray();
        if (offRows.Length != 1 || onRows.Length != 1 || ReferenceEquals(offRows[0], onRows[0]))
            throw new WorkerOperationException(WorkerFailureCategories.EngineeringRejected,
                $"Could not uniquely identify OFF/ON rows for bit {bitNumber} from the existing Condition/Relevant values. No mapping metadata was changed.");

        SetButtonColorMappingValue(offRows[0], colorWhenOff);
        SetButtonColorMappingValue(onRows[0], colorWhenOn);
    }

    private static void CreateButtonColorSingleBitMapping(HmiScreenItemBase item, string propertyName,
        int bitNumber, Color colorWhenOff, Color colorWhenOn)
    {
        var dynamizations = item.GetType().GetProperty("Dynamizations", BindingFlags.Instance | BindingFlags.Public)?.GetValue(item)
            ?? throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                "HmiButton does not expose Unified dynamizations.");
        var tagDynamization = ((System.Collections.IEnumerable)dynamizations).Cast<object>().FirstOrDefault(candidate =>
            string.Equals(candidate.GetType().GetProperty("PropertyName", BindingFlags.Instance | BindingFlags.Public)?.GetValue(candidate)?.ToString(),
                propertyName, StringComparison.OrdinalIgnoreCase));
        if (tagDynamization is null || !string.Equals(tagDynamization.GetType().Name, "TagDynamization", StringComparison.Ordinal))
            throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                $"TIA Portal did not create a TagDynamization for '{propertyName}'.");

        var converter = tagDynamization.GetType().GetProperty("ValueConverter", BindingFlags.Instance | BindingFlags.Public)?.GetValue(tagDynamization)
            ?? throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                "Button BackColor tag dynamization does not expose ValueConverter.");
        var mappingTable = converter.GetType().GetProperty("MappingTable", BindingFlags.Instance | BindingFlags.Public)?.GetValue(converter)
            ?? throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                "Button BackColor tag dynamization does not expose MappingTable.");

        var conditionProperty = mappingTable.GetType().GetProperty("ConditionType", BindingFlags.Instance | BindingFlags.Public);
        if (conditionProperty?.CanWrite != true || !conditionProperty.PropertyType.IsEnum)
            throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                "The installed Openness API does not expose a writable MappingTable.ConditionType enum.");
        var conditionName = Enum.GetNames(conditionProperty.PropertyType)
            .FirstOrDefault(name => string.Equals(name, "Singlebit", StringComparison.OrdinalIgnoreCase))
            ?? throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                "The installed Openness API does not expose ConditionType.Singlebit.");
        var singleBitConditionType = Enum.Parse(conditionProperty.PropertyType, conditionName);
        conditionProperty.SetValue(mappingTable, singleBitConditionType);
        var conditionTypeReadBack = conditionProperty.GetValue(mappingTable);
        if (!Equals(conditionTypeReadBack, singleBitConditionType))
            throw new WorkerOperationException(WorkerFailureCategories.EngineeringRejected,
                $"TIA Portal did not retain MappingTable.ConditionType=Singlebit (read-back: '{conditionTypeReadBack ?? "null"}').");

        var entries = mappingTable.GetType().GetProperty("Entries", BindingFlags.Instance | BindingFlags.Public)?.GetValue(mappingTable)
            ?? throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                "The installed Openness API does not expose MappingTable.Entries.");
        if (((System.Collections.IEnumerable)entries).Cast<object>().Any())
            throw new WorkerOperationException(WorkerFailureCategories.EngineeringRejected,
                "The BackColor mapping table is not empty. Refusing to overwrite existing mapping rows.");

        var create = entries.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public).FirstOrDefault(method =>
            method.Name == "Create" && method.GetParameters().Length == 1
            && method.GetParameters()[0].ParameterType.IsEnum
            && method.GetParameters()[0].ParameterType.Name == "BitDynamizationType")
            ?? throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                "The installed Openness API does not expose MappingTable.Entries.Create(BitDynamizationType).");
        var bitType = create.GetParameters()[0].ParameterType;
        var singleBitName = Enum.GetNames(bitType).FirstOrDefault(name =>
            string.Equals(name, "SingleBit", StringComparison.OrdinalIgnoreCase))
            ?? throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                "The installed Openness API does not expose BitDynamizationType.SingleBit.");

        // Siemens V21 returns the two newly created rows from Create(BitDynamizationType).
        // Use that returned composition directly; do not assume the parent collection has
        // refreshed its enumeration after the engineering operation.
        var createdRows = Invoke(create, entries, new[] { Enum.Parse(bitType, singleBitName) });
        if (createdRows is not System.Collections.IEnumerable createdEnumerable)
            throw new WorkerOperationException(WorkerFailureCategories.EngineeringRejected,
                "TIA Portal did not return the created SingleBit mapping-entry collection.");
        var entryList = createdEnumerable.Cast<object>().ToList();
        if (entryList.Count != 2)
            throw new WorkerOperationException(WorkerFailureCategories.EngineeringRejected,
                $"TIA Portal returned {entryList.Count} SingleBit mapping entries; exactly two are required.");

        // Creating native mapping rows can cause some TIA Portal V21 builds to
        // reinitialize the mapping table's condition selector. Re-apply Singlebit
        // after the rows exist, then verify it again after configuring both rows.
        conditionProperty.SetValue(mappingTable, singleBitConditionType);
        if (!Equals(conditionProperty.GetValue(mappingTable), singleBitConditionType))
            throw new WorkerOperationException(WorkerFailureCategories.EngineeringRejected,
                "TIA Portal did not retain MappingTable.ConditionType=Singlebit after creating the mapping rows.");

        var mask = 1UL << bitNumber;
        ConfigureNewSingleBitColorEntry(entryList[0], 0UL, mask, colorWhenOff, "OFF");
        ConfigureNewSingleBitColorEntry(entryList[1], mask, mask, colorWhenOn, "ON");

        // Final read-back is important: a successful entry write alone does not prove
        // that Unified retained the selected Singlebit mapping mode for BackColor.
        var finalConditionType = conditionProperty.GetValue(mappingTable)?.ToString();
        if (!string.Equals(finalConditionType, conditionName, StringComparison.OrdinalIgnoreCase))
            throw new WorkerOperationException(WorkerFailureCategories.EngineeringRejected,
                $"TIA Portal changed MappingTable.ConditionType after configuring the rows (read-back: '{finalConditionType ?? "null"}').");
    }

    private static void ConfigureNewSingleBitColorEntry(object entry, ulong condition, ulong expectedRelevant,
        Color color, string stateName)
    {
        SetMappingEntryValue(entry, "Condition", condition);
        SetMappingEntryRelevant(entry, expectedRelevant);

        var conditionReadBack = entry.GetType().GetProperty("Condition", BindingFlags.Instance | BindingFlags.Public)?.GetValue(entry);
        var relevantReadBack = ReadMappingEntryAttribute(entry, "Relevant");
        if (conditionReadBack is null || Convert.ToUInt64(conditionReadBack, System.Globalization.CultureInfo.InvariantCulture) != condition)
            throw new WorkerOperationException(WorkerFailureCategories.EngineeringRejected,
                $"TIA Portal did not retain the {stateName} SingleBit condition.");
        if (relevantReadBack is null || Convert.ToUInt64(relevantReadBack, System.Globalization.CultureInfo.InvariantCulture) != expectedRelevant)
            throw new WorkerOperationException(WorkerFailureCategories.EngineeringRejected,
                $"TIA Portal did not retain the {stateName} SingleBit Relevant mask. Expected {expectedRelevant}; read back {relevantReadBack ?? "null"}.");

        SetButtonColorMappingValue(entry, color);
    }

    private static void SetMappingEntryRelevant(object entry, ulong relevant)
    {
        var property = entry.GetType().GetProperty("Relevant", BindingFlags.Instance | BindingFlags.Public);
        if (property?.CanWrite == true)
        {
            var targetType = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
            property.SetValue(entry, Convert.ChangeType(relevant, targetType, System.Globalization.CultureInfo.InvariantCulture));
        }
        else if (entry is IEngineeringObject engineeringEntry)
        {
            // Some V21 builds expose Relevant through the engineering attribute contract
            // rather than a public CLR setter. Siemens' documented mapping API still
            // requires this mask to be explicitly assigned for each SingleBit row.
            engineeringEntry.SetAttribute("Relevant", relevant);
        }
        else
        {
            throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                "The installed Openness API exposes no writable Relevant property or IEngineeringObject attribute path.");
        }

        var actual = ReadMappingEntryAttribute(entry, "Relevant");
        if (actual is null || Convert.ToUInt64(actual, System.Globalization.CultureInfo.InvariantCulture) != relevant)
            throw new WorkerOperationException(WorkerFailureCategories.EngineeringRejected,
                $"TIA Portal did not retain mapping-entry Relevant={relevant}; read-back: '{actual ?? "null"}'.");
    }

    private static object? ReadMappingEntryAttribute(object entry, string propertyName)
    {
        var propertyValue = entry.GetType().GetProperty(propertyName, BindingFlags.Instance | BindingFlags.Public)?.GetValue(entry);
        if (propertyValue is not null)
            return propertyValue;
        return entry is IEngineeringObject engineeringEntry
            ? engineeringEntry.GetAttribute(propertyName)
            : null;
    }

    private static void ConfigureButtonColorSingleBitMapping(HmiScreenItemBase item, string propertyName,
        int bitNumber, Color colorWhenOff, Color colorWhenOn)
    {
        var dynamizations = item.GetType().GetProperty("Dynamizations", BindingFlags.Instance | BindingFlags.Public)?.GetValue(item)
            ?? throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                "HmiButton does not expose Unified dynamizations.");
        var tagDynamization = ((System.Collections.IEnumerable)dynamizations).Cast<object>().FirstOrDefault(candidate =>
            string.Equals(candidate.GetType().GetProperty("PropertyName", BindingFlags.Instance | BindingFlags.Public)?.GetValue(candidate)?.ToString(),
                propertyName, StringComparison.OrdinalIgnoreCase));
        if (tagDynamization is null)
            throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                $"TIA Portal did not create the button tag dynamization for '{propertyName}'.");

        var converter = tagDynamization.GetType().GetProperty("ValueConverter", BindingFlags.Instance | BindingFlags.Public)?.GetValue(tagDynamization)
            ?? throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                "Button alternate-background-color tag dynamization does not expose ValueConverter.");
        var mappingTable = converter.GetType().GetProperty("MappingTable", BindingFlags.Instance | BindingFlags.Public)?.GetValue(converter)
            ?? throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                "Button background-color tag dynamization does not expose MappingTable.");

        var conditionProperty = mappingTable.GetType().GetProperty("ConditionType", BindingFlags.Instance | BindingFlags.Public);
        if (conditionProperty?.CanWrite != true || !conditionProperty.PropertyType.IsEnum)
            throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                "The installed Openness API does not expose a writable MappingTable.ConditionType enum.");
        var conditionName = Enum.GetNames(conditionProperty.PropertyType)
            .FirstOrDefault(name => string.Equals(name, "Singlebit", StringComparison.OrdinalIgnoreCase))
            ?? throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                "The installed Openness API does not expose ConditionType.Singlebit.");
        conditionProperty.SetValue(mappingTable, Enum.Parse(conditionProperty.PropertyType, conditionName));

        var entries = mappingTable.GetType().GetProperty("Entries", BindingFlags.Instance | BindingFlags.Public)?.GetValue(mappingTable)
            ?? throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                "The installed Openness API does not expose MappingTable.Entries.");
        var entryList = ((System.Collections.IEnumerable)entries).Cast<object>().ToList();
        if (entryList.Count == 0)
        {
            var create = entries.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public).FirstOrDefault(method =>
                method.Name == "Create" && method.GetParameters().Length == 1
                && method.GetParameters()[0].ParameterType.IsEnum
                && method.GetParameters()[0].ParameterType.Name == "BitDynamizationType")
                ?? throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                    "The installed Openness API does not expose MappingTable.Entries.Create(BitDynamizationType).");
            var bitType = create.GetParameters()[0].ParameterType;
            var singleBitName = Enum.GetNames(bitType).FirstOrDefault(name =>
                string.Equals(name, "SingleBit", StringComparison.OrdinalIgnoreCase))
                ?? throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                    "The installed Openness API does not expose BitDynamizationType.SingleBit.");
            _ = create.Invoke(entries, new[] { Enum.Parse(bitType, singleBitName) });
            entryList = ((System.Collections.IEnumerable)entries).Cast<object>().ToList();
        }

        // TIA may create the two default SingleBit rows as soon as the dynamization
        // is added. Reuse those rows and overwrite their values; do not treat them as
        // duplicate user configuration or attempt to append a second pair.
        if (entryList.Count != 2)
            throw new WorkerOperationException(WorkerFailureCategories.EngineeringRejected,
                $"The button SingleBit mapping contains {entryList.Count} entries; exactly two are required. " +
                "The existing table was left unchanged.");

        var mask = 1UL << bitNumber;
        var offEntry = entryList[0];
        var onEntry = entryList[1];
        SetMappingEntryValue(offEntry, "Condition", 0UL);
        SetMappingEntryValue(offEntry, "Relevant", mask);
        SetButtonColorMappingValue(offEntry, colorWhenOff);
        SetMappingEntryValue(onEntry, "Condition", mask);
        SetMappingEntryValue(onEntry, "Relevant", mask);
        SetButtonColorMappingValue(onEntry, colorWhenOn);
    }

    private static void SetButtonColorMappingValue(object entry, Color color)
    {
        // Siemens V21 documents MappingTableEntrySingleBit.Value as a writable
        // System.Drawing.Color. Prefer the engineering attribute contract because
        // some Openness proxy/runtime types do not expose the setter as a public CLR
        // property even though the engineering attribute remains writable.
        Exception? engineeringFailure = null;
        if (entry is IEngineeringObject engineeringEntry)
        {
            try
            {
                engineeringEntry.SetAttribute("Value", color);
                var engineeringValue = engineeringEntry.GetAttribute("Value");
                if (engineeringValue is Color storedColor
                    && storedColor.ToArgb() == color.ToArgb())
                    return;

                engineeringFailure = new InvalidOperationException(
                    $"Engineering attribute read-back was '{engineeringValue ?? "null"}' " +
                    $"({engineeringValue?.GetType().FullName ?? "null"}), not the requested System.Drawing.Color.");
            }
            catch (Exception exception)
            {
                engineeringFailure = exception;
            }
        }

        // Fallback for API builds where the typed CLR property is writable but the
        // engineering attribute path is unavailable or does not retain the value.
        var property = entry.GetType().GetProperty("Value", BindingFlags.Instance | BindingFlags.Public);
        if (property?.CanWrite == true && property.PropertyType == typeof(Color))
        {
            try
            {
                property.SetValue(entry, color);
                var reflectedValue = property.GetValue(entry);
                if (reflectedValue is Color actual && actual.ToArgb() == color.ToArgb())
                    return;

                throw new WorkerOperationException(WorkerFailureCategories.EngineeringRejected,
                    $"TIA Portal did not retain the requested button background color in mapping Value. " +
                    $"Requested ARGB: {color.ToArgb()}; read-back: {reflectedValue ?? "null"}.");
            }
            catch (WorkerOperationException)
            {
                throw;
            }
            catch (Exception exception)
            {
                throw new WorkerOperationException(WorkerFailureCategories.EngineeringRejected,
                    $"Writing the mapping Value CLR property failed: {exception.Message}");
            }
        }

        var propertyType = property?.PropertyType.FullName ?? "not exposed";
        var engineeringDetail = engineeringFailure is null
            ? "The mapping entry does not implement IEngineeringObject."
            : $"Engineering attribute write/read-back failed: {engineeringFailure.Message}";
        throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
            $"The installed Openness mapping-entry runtime type '{entry.GetType().FullName}' does not expose a writable " +
            $"System.Drawing.Color CLR Value property (reported type: '{propertyType}'), and its engineering attribute " +
            $"path did not confirm the requested color. {engineeringDetail}");
    }

    private static void BindTag(HmiSoftware software, HmiScreenItemBase item, string tagName, string propertyName)
    {
        var tag = HmiTagLookup.FindUnique(software, tagName, describe: true);
        var dynamizations = item.GetType().GetProperty("Dynamizations", BindingFlags.Instance | BindingFlags.Public)?.GetValue(item)
            ?? throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                $"Screen item type '{item.GetType().Name}' does not expose tag dynamizations.");
        var create = dynamizations.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public)
            .FirstOrDefault(method => method.Name == "Create" && method.IsGenericMethodDefinition
                && method.GetParameters().Length == 1 && method.GetParameters()[0].ParameterType == typeof(string))
            ?? throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                "The loaded TIA Portal Openness API does not expose Dynamizations.Create<TagDynamization>(string).");
        var find = dynamizations.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public)
            .FirstOrDefault(method => method.Name == "Find" && method.GetParameters().Length == 1
                && method.GetParameters()[0].ParameterType == typeof(string));
        // Re-binding an existing property reuses its dynamization instead of failing on a duplicate Create.
        var dynamization = find?.Invoke(dynamizations, new object[] { propertyName });
        if (dynamization is null)
        {
            var tagDynamizationType = AppDomain.CurrentDomain.GetAssemblies()
                .SelectMany(GetLoadableTypes)
                .FirstOrDefault(type => type.Name == "TagDynamization"
                    && type.Namespace?.IndexOf("HmiUnified", StringComparison.OrdinalIgnoreCase) >= 0)
                ?? throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                    "The loaded TIA Portal Openness assemblies do not expose the TagDynamization type.");
            dynamization = Invoke(create.MakeGenericMethod(tagDynamizationType), dynamizations, new object[] { propertyName });
        }
        var tagProperty = dynamization.GetType().GetProperty("Tag", BindingFlags.Instance | BindingFlags.Public);
        if (tagProperty?.CanWrite != true || tagProperty.PropertyType != typeof(string))
            throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                "The loaded TIA Portal Openness API does not expose a writable string Tag property on TagDynamization.");
        // V21 Openness models TagDynamization.Tag as the HMI tag name (String), not an HmiTag object.
        tagProperty.SetValue(dynamization, tag.Name);
    }

    private static IEnumerable<Type> GetLoadableTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException exception)
        {
            return exception.Types.OfType<Type>();
        }
    }

    private static object Invoke(MethodInfo method, object target, object[] arguments)
    {
        try
        {
            return method.Invoke(target, arguments)
                ?? throw new WorkerOperationException(WorkerFailureCategories.WorkerOperationFailed,
                    $"TIA Portal returned no object from '{method.Name}'.");
        }
        catch (TargetInvocationException exception) when (exception.InnerException is not null)
        {
            ExceptionDispatchInfo.Capture(exception.InnerException).Throw();
            throw;
        }
    }
}
