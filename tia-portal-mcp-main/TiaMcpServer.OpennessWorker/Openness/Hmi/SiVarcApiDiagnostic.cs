using System.Reflection;
using Siemens.Engineering;
using Siemens.Engineering.HmiUnified;
using TiaMcpServer.Contracts.Hmi;

namespace TiaMcpServer.OpennessWorker.Openness.Hmi;

/// <summary>Read-only SiVArc API and live engineering-composition inspection. No create, setter, generate, or save methods are invoked.</summary>
internal static class SiVarcApiDiagnostic
{
    private const string AssemblyFileName = "Siemens.Engineering.Sivarc.dll";

    public static SiVarcDiagnosticInfo Inspect(ProjectBase project, HmiSoftware software,
        string? screenName, string? screenItemName, string? screenItemType)
    {
        var result = new SiVarcDiagnosticInfo
        {
            TiaVersion = typeof(TiaPortal).Assembly.GetName().Version?.ToString() ?? "Unknown",
            ProjectName = Safe(() => project.Name),
            HmiName = Safe(() => software.Name),
            ScreenName = screenName,
            ScreenItemName = screenItemName,
            ScreenItemType = screenItemType,
            ProjectWasModified = false
        };

        var directories = new[]
        {
            Path.GetDirectoryName(typeof(TiaPortal).Assembly.Location),
            Path.GetDirectoryName(typeof(HmiSoftware).Assembly.Location),
            Environment.GetEnvironmentVariable("TIA_PORTAL_PUBLICAPI_DIR"),
            Environment.GetEnvironmentVariable("TIA_PORTAL_PUBLICAPI_DIR"),
            AppDomain.CurrentDomain.BaseDirectory
        }
        .Where(path => !string.IsNullOrWhiteSpace(path) && Directory.Exists(path))
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .Cast<string>()
        .ToArray();
        result.SearchDirectories.AddRange(directories);

        var knownSiemensDirectories = AppDomain.CurrentDomain.GetAssemblies()
            .Where(assembly => assembly.GetName().Name?.StartsWith("Siemens.Engineering", StringComparison.OrdinalIgnoreCase) == true)
            .Select(assembly => Path.GetDirectoryName(assembly.Location))
            .Where(directory => !string.IsNullOrWhiteSpace(directory) && Directory.Exists(directory))
            .Cast<string>();
        var assemblyDirectories = directories.Concat(knownSiemensDirectories)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        result.SearchDirectories.Clear();
        result.SearchDirectories.AddRange(assemblyDirectories);

        Assembly? sivarc = AppDomain.CurrentDomain.GetAssemblies()
            .FirstOrDefault(a => string.Equals(a.GetName().Name, "Siemens.Engineering.Sivarc", StringComparison.OrdinalIgnoreCase));
        if (sivarc is null)
        {
            foreach (var directory in assemblyDirectories)
            {
                var candidate = Path.Combine(directory, AssemblyFileName);
                if (!File.Exists(candidate)) continue;
                try
                {
                    sivarc = Assembly.LoadFrom(candidate);
                    break;
                }
                catch (Exception ex) when (ex is FileLoadException or FileNotFoundException or BadImageFormatException)
                {
                    result.Assembly.LoadError = ex.GetType().Name + ": " + ex.Message;
                }
            }
        }

        if (sivarc is null)
        {
            result.Assembly.Found = false;
            result.Diagnostics.Add("Siemens.Engineering.Sivarc.dll was not found in loaded assemblies or the inspected directories. Verify the SiVArc installation and PublicAPI folder.");
            return result;
        }

        result.Assembly.Found = true;
        result.Assembly.FullName = sivarc.FullName;
        result.Assembly.Location = Safe(() => sivarc.Location);

        var types = GetLoadableTypes(sivarc).ToList();
        var relevantTypes = types.Where(type =>
                type.Name.Contains("PluginProvider", StringComparison.OrdinalIgnoreCase)
                || type.Name.Contains("EventHandlerComposition", StringComparison.OrdinalIgnoreCase)
                || type.Name.Contains("EventComposition", StringComparison.OrdinalIgnoreCase)
                || type.Name.Contains("SivarFunctionComposition", StringComparison.OrdinalIgnoreCase)
                || type.Name.Contains("SystemFunctionName", StringComparison.OrdinalIgnoreCase)
                || type.Name.Contains("FunctionParameter", StringComparison.OrdinalIgnoreCase)
                || type.Name.Contains("HmiScreenEventType", StringComparison.OrdinalIgnoreCase)
                || type.Name.Contains("SivarFunction", StringComparison.OrdinalIgnoreCase)
                || type.Name.Equals("Sivarc", StringComparison.OrdinalIgnoreCase)
                || type.Name.Equals("ScreenRules", StringComparison.OrdinalIgnoreCase)
                || type.Name.Equals("TagRules", StringComparison.OrdinalIgnoreCase)
                || type.Name.Equals("AdvancedTagRules", StringComparison.OrdinalIgnoreCase)
                || type.Name.Equals("AlarmRules", StringComparison.OrdinalIgnoreCase)
                || type.Name.Equals("TextlistRules", StringComparison.OrdinalIgnoreCase)
                || type.Name.Equals("CopyRules", StringComparison.OrdinalIgnoreCase)
                || type.Name.Contains("ScreenRuleFolder", StringComparison.OrdinalIgnoreCase)
                || type.Name.Contains("ScreenRuleTable", StringComparison.OrdinalIgnoreCase)
                || type.Name.Contains("TagRuleFolder", StringComparison.OrdinalIgnoreCase)
                || type.Name.Contains("TagRuleTable", StringComparison.OrdinalIgnoreCase))
            .OrderBy(type => type.FullName, StringComparer.Ordinal);

        foreach (var type in relevantTypes)
            result.Types.Add(Describe(type));

        if (!types.Any(type => type.Name == "PluginProvider"))
            result.Diagnostics.Add("PluginProvider was not found in the SiVArc assembly. The API may expose it from another Siemens assembly or namespace.");

        var eventEnum = types.FirstOrDefault(type => type.IsEnum
            && type.Name.Contains("HmiScreenEventType", StringComparison.OrdinalIgnoreCase));
        if (eventEnum is null)
            result.Diagnostics.Add("No HMI screen event enum matching HmiScreenEventType was found in SiVArc.");
        else
            result.Diagnostics.Add("HMI event enum values: " + string.Join(", ", Enum.GetNames(eventEnum)));

        var functionEnum = types.FirstOrDefault(type => type.IsEnum && type.Name == "SystemFunctionName");
        if (functionEnum is null)
            result.Diagnostics.Add("SystemFunctionName enum was not found in SiVArc.");
        else
        {
            var names = Enum.GetNames(functionEnum);
            result.Diagnostics.Add("SystemFunctionName contains SetTagValue: "
                + names.Any(name => string.Equals(name, "SetTagValue", StringComparison.OrdinalIgnoreCase)));
            result.Diagnostics.Add("System function names: " + string.Join(", ", names));
        }

        InspectLiveSiVarcProject(project, sivarc, result);
        result.Diagnostics.Add("Inspection is read-only: no event lookup, function creation, property setter, composition mutation, generation, or project Save() was invoked.");
        return result;
    }

    
    // SiVArc's rule collections implement Siemens engineering compositions, not IEnumerable.
    // Inspect them through the public engineering metadata contract and never call Create/Set/Generate.
    private static void InspectLiveSiVarcProject(ProjectBase project, Assembly sivarcAssembly, SiVarcDiagnosticInfo result)
    {
        try
        {
            var serviceType = GetLoadableTypes(sivarcAssembly).FirstOrDefault(type =>
                string.Equals(type.FullName, "Siemens.Engineering.SiVArc.Sivarc", StringComparison.Ordinal));
            if (serviceType is null)
            {
                result.Diagnostics.Add("SiVArc service type was not found in the loaded assembly.");
                return;
            }

            var service = TryGetService(project, serviceType, result.ServiceLookupDiagnostics);
            if (service is null)
            {
                result.Diagnostics.Add("SiVArc assembly is loaded, but the live project service could not be resolved. See ServiceLookupDiagnostics for inspected GetService methods and invocation errors.");
                return;
            }

            result.LiveServiceAvailable = true;
            result.LiveServiceType = service.GetType().FullName;
            InspectEngineeringCompositions(service, "SiVArc", result, 0);
        }
        catch (Exception exception)
        {
            result.Diagnostics.Add("Live SiVArc composition inspection failed: " + exception.GetType().Name + ": " + exception.Message);
        }
    }

    private static object? TryGetService(ProjectBase project, Type serviceType, List<string> diagnostics)
    {
        const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance;
        var instanceMethod = project.GetType().GetMethods(flags)
            .FirstOrDefault(method => method.Name == "GetService" && method.IsGenericMethodDefinition
                && method.GetGenericArguments().Length == 1 && method.GetParameters().Length == 0);
        if (instanceMethod is not null)
        {
            diagnostics.Add("Found instance method: " + instanceMethod);
            try { return instanceMethod.MakeGenericMethod(serviceType).Invoke(project, null); }
            catch (Exception exception) { diagnostics.Add("Instance GetService invocation failed: " + exception.GetType().Name + ": " + exception.Message); }
        }
        else diagnostics.Add("No public instance GetService<T>() method was found on " + project.GetType().FullName + ".");

        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            Type[] types;
            try { types = assembly.GetTypes(); }
            catch (ReflectionTypeLoadException exception) { types = exception.Types.Where(type => type is not null).Cast<Type>().ToArray(); }
            catch { continue; }

            foreach (var type in types.Where(type => type.IsAbstract && type.IsSealed))
            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Static))
            {
                if (method.Name != "GetService" || !method.IsGenericMethodDefinition
                    || method.GetGenericArguments().Length != 1) continue;
                var parameters = method.GetParameters();
                if (parameters.Length != 1 || !parameters[0].ParameterType.IsAssignableFrom(project.GetType())) continue;
                diagnostics.Add("Found extension candidate: " + method);
                try { return method.MakeGenericMethod(serviceType).Invoke(null, new object[] { project }); }
                catch (Exception exception) { diagnostics.Add("Extension GetService invocation failed: " + exception.GetType().Name + ": " + exception.Message); }
            }
        }
        if (diagnostics.Count == 0) diagnostics.Add("No public generic GetService<T>(project) extension candidate was found in loaded assemblies.");
        return null;
    }

    private static void InspectEngineeringCompositions(object target, string path, SiVarcDiagnosticInfo result, int depth)
    {
        if (depth > 2) return;
        var engineeringObject = target.GetType().GetInterfaces()
            .FirstOrDefault(type => type.FullName == "Siemens.Engineering.IEngineeringObject");
        if (engineeringObject is null) return;

        var getInfos = engineeringObject.GetMethod("GetCompositionInfos");
        var getComposition = engineeringObject.GetMethod("GetComposition");
        if (getInfos is null || getComposition is null) return;

        if (getInfos.Invoke(target, null) is not System.Collections.IEnumerable infos) return;
        foreach (var info in infos)
        {
            if (result.Compositions.Count >= 200) break;
            if (info is null) continue;
            var infoType = info.GetType();
            var name = infoType.GetProperty("Name")?.GetValue(info) as string;
            var childType = infoType.GetProperty("Type")?.GetValue(info) as Type;
            if (string.IsNullOrWhiteSpace(name)) continue;

            var entry = new SiVarcCompositionInfo
            {
                Path = path + "/" + name,
                Name = name,
                DeclaredType = childType?.FullName
            };
            result.Compositions.Add(entry);

            if (depth >= 2) continue;
            try
            {
                var child = getComposition.Invoke(target, new object[] { name });
                if (child is null) continue;
                entry.RuntimeType = child.GetType().FullName;
                InspectEngineeringCompositions(child, entry.Path, result, depth + 1);
            }
            catch (Exception exception)
            {
                entry.ReadError = exception.GetType().Name + ": " + exception.Message;
            }
        }
    }

    private static SiVarcTypeInfo Describe(Type type)
    {
        var info = new SiVarcTypeInfo
        {
            TypeName = type.FullName ?? type.Name,
            AssemblyName = type.Assembly.GetName().Name
        };
        info.Interfaces.AddRange(type.GetInterfaces().Select(value => value.FullName ?? value.Name));
        info.Constructors.AddRange(type.GetConstructors(BindingFlags.Public | BindingFlags.Instance)
            .Select(value => value.ToString() ?? value.Name));
        info.Methods.AddRange(type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .OrderBy(value => value.Name, StringComparer.Ordinal)
            .Select(value => value.ToString() ?? value.Name));
        info.Properties.AddRange(type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .OrderBy(value => value.Name, StringComparer.Ordinal)
            .Select(value => value.ToString() ?? value.Name));
        if (type.IsEnum)
            info.EnumValues.AddRange(Enum.GetNames(type));
        return info;
    }

    private static IEnumerable<Type> GetLoadableTypes(Assembly assembly)
    {
        try { return assembly.GetTypes(); }
        catch (ReflectionTypeLoadException exception)
        {
            return exception.Types.Where(type => type is not null).Cast<Type>();
        }
        catch (NotSupportedException)
        {
            return Array.Empty<Type>();
        }
    }

    private static string? Safe(Func<string?> read)
    {
        try { return read(); }
        catch { return null; }
    }
}