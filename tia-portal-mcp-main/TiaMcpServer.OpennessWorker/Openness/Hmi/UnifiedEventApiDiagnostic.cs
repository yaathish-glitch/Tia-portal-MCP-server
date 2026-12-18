using System.Reflection;
using Siemens.Engineering;
using TiaMcpServer.Contracts.Hmi;

namespace TiaMcpServer.OpennessWorker.Openness.Hmi;

/// <summary>
/// Read-only reflection inventory of Unified HMI event and system-function APIs.
/// It loads Siemens PublicAPI assemblies for metadata inspection only; it never invokes
/// engineering methods, setters, event creation, composition mutation, or Project.Save().
/// </summary>
internal static class UnifiedEventApiDiagnostic
{
    private static readonly string[] NameTerms =
    {
        "event", "handler", "function", "composition", "systemfunction", "unified"
    };

    public static UnifiedEventApiDiagnosticInfo Inspect(ProjectBase project)
    {
        var publicApiDirectory = Path.GetDirectoryName(typeof(TiaPortal).Assembly.Location)
            ?? throw new InvalidOperationException("Could not resolve the TIA Portal PublicAPI directory.");
        var result = new UnifiedEventApiDiagnosticInfo
        {
            TiaVersion = typeof(TiaPortal).Assembly.GetName().Version?.ToString() ?? "Unknown",
            PublicApiDirectory = publicApiDirectory,
            ProjectWasModified = false
        };

        var files = Directory.EnumerateFiles(publicApiDirectory, "Siemens.Engineering*.dll", SearchOption.TopDirectoryOnly)
            .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var loaded = new Dictionary<string, Assembly>(StringComparer.OrdinalIgnoreCase);
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies()
                     .Where(a => a.GetName().Name?.StartsWith("Siemens.Engineering", StringComparison.OrdinalIgnoreCase) == true))
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(assembly.Location))
                    loaded[assembly.Location] = assembly;
            }
            catch { /* Dynamic or locationless assembly. */ }
        }

        foreach (var file in files)
        {
            try
            {
                var assembly = loaded.TryGetValue(file, out var alreadyLoaded)
                    ? alreadyLoaded
                    : Assembly.LoadFrom(file);
                loaded[file] = assembly;
                result.AssembliesScanned.Add(Path.GetFileName(file) + " | " + (assembly.GetName().Version?.ToString() ?? "version unknown"));
            }
            catch (Exception ex) when (ex is FileLoadException or FileNotFoundException
                                       or BadImageFormatException or ReflectionTypeLoadException
                                       or IOException or UnauthorizedAccessException)
            {
                result.AssemblyLoadErrors.Add(Path.GetFileName(file) + ": " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var assembly in loaded.Values.OrderBy(a => a.GetName().Name, StringComparer.Ordinal))
        {
            foreach (var type in GetLoadableTypes(assembly, result))
            {
                if (!(type.IsPublic || type.IsNestedPublic)) continue;
                var enumNames = type.IsEnum ? Enum.GetNames(type) : Array.Empty<string>();
                var nameMatches = NameTerms.Any(term => type.Name.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0);
                var enumValueMatches = enumNames.Any(value =>
                    value.IndexOf("Press", StringComparison.OrdinalIgnoreCase) >= 0
                    || value.IndexOf("SetTagValue", StringComparison.OrdinalIgnoreCase) >= 0);
                var memberMatches = type.GetMembers(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
                    .Any(member => NameTerms.Any(term => member.Name.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0));

                if (!nameMatches && !enumValueMatches && !memberMatches) continue;
                var key = type.AssemblyQualifiedName ?? type.FullName ?? type.Name;
                if (!seen.Add(key)) continue;
                result.RelevantTypes.Add(Describe(type));
            }
        }

        result.RelevantTypes = result.RelevantTypes
            .OrderBy(type => type.AssemblyName, StringComparer.Ordinal)
            .ThenBy(type => type.TypeName, StringComparer.Ordinal)
            .Take(300)
            .ToList();

        result.Diagnostics.Add("Inspected public Siemens.Engineering*.dll assemblies in the active TIA Portal PublicAPI directory and already-loaded Siemens.Engineering assemblies.");
        result.Diagnostics.Add("Only public type metadata was reflected: constructors, interfaces, methods, properties and enum values. No method was invoked.");
        result.Diagnostics.Add("ProjectWasModified is false; no project object was written and Project.Save() was not called.");
        if (result.RelevantTypes.Count == 0)
            result.Diagnostics.Add("No public types matching event, handler, function, composition, or relevant enum-value patterns were found. This is an inventory result, not proof that no private or undocumented API exists.");
        return result;
    }

    private static IEnumerable<Type> GetLoadableTypes(Assembly assembly, UnifiedEventApiDiagnosticInfo result)
    {
        try { return assembly.GetTypes(); }
        catch (ReflectionTypeLoadException ex)
        {
            foreach (var loaderError in ex.LoaderExceptions.Where(e => e is not null).Take(20))
                result.AssemblyLoadErrors.Add(assembly.GetName().Name + " type-load: " + loaderError!.GetType().Name + ": " + loaderError.Message);
            return ex.Types.Where(type => type is not null).Cast<Type>();
        }
        catch (NotSupportedException)
        {
            return Array.Empty<Type>();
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
        if (type.IsEnum) info.EnumValues.AddRange(Enum.GetNames(type));
        return info;
    }
}