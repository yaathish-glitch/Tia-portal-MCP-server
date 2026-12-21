using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;

internal static class Program
{
    private static readonly string PortalRoot = @"C:\Program Files\Siemens\Automation\Portal V21";
    private static readonly string PublicApi = Path.Combine(PortalRoot, @"PublicAPI\V21\net48");
    private static readonly string OutputPath = Path.Combine(
        Environment.GetEnvironmentVariable("TEMP") ?? Path.GetTempPath(),
        "TiaPortalMcpDiagnostics", "live-sivarc-screen-rules.json");

    private static readonly Dictionary<string, Assembly> Loaded = new Dictionary<string, Assembly>(StringComparer.OrdinalIgnoreCase);

    private static int Main(string[] args)
    {
        AppDomain.CurrentDomain.AssemblyResolve += ResolveSiemensAssembly;
        try
        {
            var basePath = Path.Combine(PublicApi, "Siemens.Engineering.Base.dll");
            var sivarcPath = Path.Combine(PublicApi, "Siemens.Engineering.Sivarc.dll");
            if (!File.Exists(basePath)) throw new FileNotFoundException("Missing Openness base assembly.", basePath);
            if (!File.Exists(sivarcPath)) throw new FileNotFoundException("Missing SiVArc assembly.", sivarcPath);

            LoadKnown(basePath);
            LoadKnown(sivarcPath);

            var portalType = Type.GetType("Siemens.Engineering.TiaPortal, Siemens.Engineering.Base", true);
            var getProcesses = portalType.GetMethod("GetProcesses", BindingFlags.Public | BindingFlags.Static,
                null, Type.EmptyTypes, null);
            if (getProcesses == null) throw new MissingMethodException(portalType.FullName, "GetProcesses");

            var processes = ((IEnumerable)getProcesses.Invoke(null, null)).Cast<object>().ToList();
            int? requestedPid = ParsePid(args);
            if (requestedPid.HasValue)
                processes = processes.Where(p => Convert.ToInt32(Read(p, "Id")) == requestedPid.Value).ToList();

            if (processes.Count == 0) throw new InvalidOperationException("No matching running TIA Portal process found. Open TIA Portal and the target project first.");
            if (processes.Count > 1)
                throw new InvalidOperationException("Multiple TIA Portal instances found. Pass the exact PID as the first argument. PIDs: " +
                    String.Join(", ", processes.Select(p => Convert.ToString(Read(p, "Id")))));

            object process = processes[0];
            int pid = Convert.ToInt32(Read(process, "Id"));
            object portal = null;
            try
            {
                portal = process.GetType().GetMethod("Attach", Type.EmptyTypes).Invoke(process, null);
                var projects = ((IEnumerable)Read(portal, "Projects")).Cast<object>().ToList();
                var reportProjects = new List<object>();
                foreach (var project in projects)
                    reportProjects.Add(InspectProject(project));

                Directory.CreateDirectory(Path.GetDirectoryName(OutputPath));
                File.WriteAllText(OutputPath, ToJson(new {
                    Scope = "Read-only inspection of SiVArc ScreenRules in already-open TIA Portal projects",
                    ReadOnly = true,
                    TiaPortalProcessId = pid,
                    ProjectCount = projects.Count,
                    Projects = reportProjects,
                    Safety = new[] {
                        "No rule creation, update, deletion, or setter calls",
                        "No Sivarc.Generate() call",
                        "No project save, compile, or download",
                        "Attached to existing TIA Portal process only"
                    }
                }), new UTF8Encoding(false));

                Console.WriteLine("Read-only SiVArc screen-rule inspection completed.");
                Console.WriteLine("TIA Portal PID: " + pid);
                Console.WriteLine("Open projects: " + projects.Count);
                Console.WriteLine("Report: " + OutputPath);
                return 0;
            }
            finally
            {
                // Dispose only the attached Openness client handle. Never call portal.Dispose()
                // here: the probe deliberately leaves attachment lifetime to process exit.
                portal = null;
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.ToString());
            return 1;
        }
        finally
        {
            AppDomain.CurrentDomain.AssemblyResolve -= ResolveSiemensAssembly;
        }
    }

    private static object InspectProject(object project)
    {
        var result = new Dictionary<string, object>();
        result["ProjectName"] = SafeRead(project, "Name");
        result["ProjectType"] = project.GetType().FullName;
        result["SivarcServiceAvailable"] = false;
        result["SivarcServiceError"] = null;
        result["ScreenRules"] = new List<object>();

        try
        {
            var sivarcType = AppDomain.CurrentDomain.GetAssemblies()
                .SelectMany(SafeTypes)
                .FirstOrDefault(t => t.Name == "Sivarc" && t.Namespace == "Siemens.Engineering.SiVArc");
            if (sivarcType == null) throw new TypeLoadException("Siemens.Engineering.SiVArc.Sivarc type not found.");

            result["SivarcApiType"] = DescribeType(sivarcType);

            var getService = project.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .FirstOrDefault(m => m.Name == "GetService" && m.IsGenericMethodDefinition &&
                    m.GetGenericArguments().Length == 1 && m.GetParameters().Length == 0);
            if (getService == null) throw new MissingMethodException(project.GetType().FullName, "GetService<T>()");

            var service = getService.MakeGenericMethod(sivarcType).Invoke(project, null);
            if (service == null) throw new InvalidOperationException("Project.GetService<Sivarc>() returned null.");

            result["SivarcServiceAvailable"] = true;
            result["SivarcRuntimeType"] = DescribeType(service.GetType());

            var collectionNames = new[] { "ScreenRules", "TagRules", "AlarmRules", "CopyRules", "TextlistRules" };
            var collections = new Dictionary<string, object>();
            foreach (var collectionName in collectionNames)
                collections[collectionName] = InspectCollectionProperty(service, sivarcType, collectionName);
            result["RuleCollections"] = collections;

            var screenRulesResult = collections["ScreenRules"] as Dictionary<string, object>;
            if (screenRulesResult != null && screenRulesResult.ContainsKey("Items"))
                result["ScreenRules"] = screenRulesResult["Items"];
        }
        catch (Exception ex)
        {
            result["SivarcServiceError"] = Unwrap(ex).ToString();
        }
        return result;
    }

    private static object InspectCollectionProperty(object service, Type apiType, string propertyName)
    {
        var report = new Dictionary<string, object>();
        report["PropertyName"] = propertyName;
        var properties = FindProperties(apiType, propertyName)
            .Concat(FindProperties(service.GetType(), propertyName))
            .GroupBy(p => p.DeclaringType.FullName + "|" + p.Name)
            .Select(g => g.First()).ToList();

        report["PropertyFound"] = properties.Count > 0;
        report["Declarations"] = properties.Select(DescribeProperty).ToArray();
        if (properties.Count == 0)
        {
            report["GetterStatus"] = "PropertyNotFoundOnApiOrRuntimeType";
            report["Value"] = null;
            report["Items"] = new List<object>();
            return report;
        }

        object value = null;
        Exception lastError = null;
        PropertyInfo selected = properties.FirstOrDefault(p => p.DeclaringType == service.GetType()) ?? properties[0];
        try
        {
            var getter = selected.GetGetMethod(false);
            if (getter == null)
            {
                report["GetterStatus"] = "NoPublicGetter";
                report["Value"] = null;
                report["Items"] = new List<object>();
                return report;
            }

            value = selected.GetValue(service, null);
            report["GetterStatus"] = value == null ? "ReturnedNull" : "ReturnedValue";
            report["ValueRuntimeType"] = value == null ? null : value.GetType().FullName;
            report["ValueAssembly"] = value == null ? null : value.GetType().Assembly.GetName().Name;
            if (value != null)
            {
                report["CollectionTypeDetails"] = DescribeType(value.GetType());
                report["EngineeringCompositionInfos"] = ReadEngineeringCompositionInfos(value);
            }

            var items = new List<object>();
            var enumerable = value as IEnumerable;
            if (enumerable != null && !(value is string))
            {
                try
                {
                    foreach (var item in enumerable)
                    {
                        if (items.Count >= 500)
                        {
                            items.Add(new { Truncated = true, Reason = "Safety limit of 500 items reached." });
                            break;
                        }
                        items.Add(Summarize(item));
                    }
                    report["EnumerationStatus"] = "Succeeded";
                }
                catch (Exception enumerationError)
                {
                    report["EnumerationStatus"] = "Failed";
                    report["EnumerationError"] = Unwrap(enumerationError).ToString();
                }
            }
            else
            {
                report["EnumerationStatus"] = value == null ? "NotAttemptedNullValue" : "NotEnumerable";
            }
            report["Items"] = items;
            report["ItemCount"] = items.Count;
        }
        catch (Exception ex)
        {
            lastError = Unwrap(ex);
            report["GetterStatus"] = "ThrewException";
            report["GetterError"] = lastError.ToString();
            report["Value"] = null;
            report["Items"] = new List<object>();
        }
        return report;
    }

    private static object ReadEngineeringCompositionInfos(object target)
    {
        var result = new Dictionary<string, object>();
        try
        {
            var engineeringObject = target.GetType().GetInterfaces()
                .FirstOrDefault(i => i.FullName == "Siemens.Engineering.IEngineeringObject");
            if (engineeringObject == null)
            {
                result["Status"] = "IEngineeringObjectNotImplemented";
                return result;
            }

            var method = engineeringObject.GetMethod("GetCompositionInfos", Type.EmptyTypes);
            if (method == null)
            {
                result["Status"] = "GetCompositionInfosNotFound";
                return result;
            }

            var raw = method.Invoke(target, null);
            result["Status"] = raw == null ? "ReturnedNull" : "ReturnedValue";
            result["ReturnType"] = raw == null ? null : raw.GetType().FullName;
            var entries = new List<object>();
            var enumerable = raw as IEnumerable;
            if (enumerable != null)
            {
                foreach (var entry in enumerable)
                {
                    if (entries.Count >= 200)
                    {
                        entries.Add(new { Truncated = true, Reason = "Safety limit of 200 composition descriptors reached." });
                        break;
                    }
                    entries.Add(DescribeType(entry.GetType()));
                }
            }
            result["Entries"] = entries;
            result["Count"] = entries.Count;
        }
        catch (Exception ex)
        {
            result["Status"] = "ThrewException";
            result["Error"] = Unwrap(ex).ToString();
        }
        return result;
    }

    private static IEnumerable<PropertyInfo> FindProperties(Type type, string name)
    {
        var flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance |
                    BindingFlags.Static | BindingFlags.DeclaredOnly;
        var current = type;
        while (current != null)
        {
            foreach (var property in current.GetProperties(flags).Where(p => p.Name == name))
                yield return property;
            current = current.BaseType;
        }
        foreach (var iface in type.GetInterfaces())
            foreach (var property in iface.GetProperties(BindingFlags.Public | BindingFlags.NonPublic |
                                                          BindingFlags.Instance | BindingFlags.Static))
                if (property.Name == name) yield return property;
    }

    private static object DescribeType(Type type)
    {
        return new {
            FullName = type.FullName,
            Assembly = type.Assembly.GetName().Name,
            IsPublic = type.IsPublic,
            BaseType = type.BaseType == null ? null : type.BaseType.FullName,
            Interfaces = type.GetInterfaces().Select(i => i.FullName).ToArray(),
            Properties = type.GetProperties(BindingFlags.Public | BindingFlags.NonPublic |
                BindingFlags.Instance | BindingFlags.Static)
                .Where(p => p.GetIndexParameters().Length == 0)
                .Select(DescribeProperty).ToArray(),
            Methods = type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
                .Where(m => !m.IsSpecialName)
                .Select(m => new {
                    Name = m.Name,
                    IsPublic = m.IsPublic,
                    ReturnType = m.ReturnType.FullName,
                    Parameters = m.GetParameters().Select(p => p.ParameterType.FullName + " " + p.Name).ToArray()
                }).ToArray()
        };
    }

    private static object DescribeProperty(PropertyInfo property)
    {
        var getter = property.GetGetMethod(true);
        var setter = property.GetSetMethod(true);
        return new {
            Name = property.Name,
            DeclaringType = property.DeclaringType == null ? null : property.DeclaringType.FullName,
            PropertyType = property.PropertyType.FullName,
            CanRead = property.CanRead,
            CanWrite = property.CanWrite,
            GetterIsPublic = getter != null && getter.IsPublic,
            GetterIsStatic = getter != null && getter.IsStatic,
            GetterIsAbstract = getter != null && getter.IsAbstract,
            SetterIsPublic = setter != null && setter.IsPublic
        };
    }

    private static object Summarize(object value)
    {
        if (value == null) return null;
        return new {
            TypeName = value.GetType().FullName,
            Assembly = value.GetType().Assembly.GetName().Name,
            Name = SafeRead(value, "Name"),
            Properties = value.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(p => p.CanRead && p.GetIndexParameters().Length == 0)
                .Select(p => new { Name = p.Name, PropertyType = p.PropertyType.FullName })
                .ToArray()
        };
    }

    private static object SafeRead(object target, string name)
    {
        try { return Read(target, name); }
        catch (Exception ex) { return "<READ ERROR: " + Unwrap(ex).Message + ">"; }
    }

    private static object Read(object target, string name)
    {
        if (target == null) return null;
        var property = target.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
        if (property == null || !property.CanRead) return null;
        return property.GetValue(target, null);
    }

    private static IEnumerable<Type> SafeTypes(Assembly assembly)
    {
        try { return assembly.GetTypes(); }
        catch (ReflectionTypeLoadException ex) { return ex.Types.Where(t => t != null); }
    }

    private static Assembly ResolveSiemensAssembly(object sender, ResolveEventArgs args)
    {
        var name = new AssemblyName(args.Name).Name;
        if (String.IsNullOrEmpty(name) || !name.StartsWith("Siemens.", StringComparison.OrdinalIgnoreCase)) return null;
        if (Loaded.TryGetValue(name, out var existing)) return existing;
        var candidates = new[] {
            Path.Combine(PublicApi, name + ".dll"),
            Path.Combine(PortalRoot, "Bin", name + ".dll"),
            Path.Combine(PortalRoot, @"Bin\PublicAPI", name + ".dll")
        };
        var path = candidates.FirstOrDefault(File.Exists);
        if (path == null) return null;
        return LoadKnown(path);
    }

    private static Assembly LoadKnown(string path)
    {
        var assembly = Assembly.LoadFrom(path);
        Loaded[assembly.GetName().Name] = assembly;
        return assembly;
    }

    private static int? ParsePid(string[] args)
    {
        int value;
        return args.Length > 0 && Int32.TryParse(args[0], out value) && value > 0 ? (int?)value : null;
    }

    private static Exception Unwrap(Exception ex)
    {
        while (ex is TargetInvocationException && ex.InnerException != null) ex = ex.InnerException;
        return ex;
    }

    private static string ToJson(object value)
    {
        // Keep the probe dependency-free and compatible with .NET Framework 4.8.
        return JsonWriter.Serialize(value);
    }

    private static class JsonWriter
    {
        public static string Serialize(object value)
        {
            if (value == null) return "null";
            if (value is string) return Quote((string)value);
            if (value is bool) return (bool)value ? "true" : "false";
            if (value is IDictionary<string, object> dictionary)
                return "{" + String.Join(",", dictionary.Select(p => Quote(p.Key) + ":" + Serialize(p.Value))) + "}";
            if (value is IEnumerable enumerable)
                return "[" + String.Join(",", enumerable.Cast<object>().Select(Serialize)) + "]";
            var type = value.GetType();
            if (type.IsPrimitive || value is decimal) return Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture);
            var properties = type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(p => p.CanRead && p.GetIndexParameters().Length == 0);
            return "{" + String.Join(",", properties.Select(p => {
                object item;
                try { item = p.GetValue(value, null); } catch { item = null; }
                return Quote(p.Name) + ":" + Serialize(item);
            })) + "}";
        }
        private static string Quote(string value)
        {
            var b = new StringBuilder("\"");
            foreach (char c in value)
            {
                switch (c) {
                    case '\\': b.Append("\\\\"); break;
                    case '"': b.Append("\\\""); break;
                    case '\n': b.Append("\\n"); break;
                    case '\r': b.Append("\\r"); break;
                    case '\t': b.Append("\\t"); break;
                    default: if (c < 32) b.Append("\\u" + ((int)c).ToString("x4")); else b.Append(c); break;
                }
            }
            return b.Append('"').ToString();
        }
    }
}
