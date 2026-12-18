using System.Reflection;
using Siemens.Engineering;
using Siemens.Engineering.HmiUnified;
using TiaMcpServer.Contracts.Hmi;

namespace TiaMcpServer.OpennessWorker.Openness.Hmi;

/// <summary>Reflection-only inventory of SiVArc API types. This class never invokes composition or setter methods.</summary>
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
                || type.Name.Contains("SivarFunction", StringComparison.OrdinalIgnoreCase))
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

        result.Diagnostics.Add("No event lookup, function creation, property setter, composition mutation, or project Save() was invoked.");
        return result;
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