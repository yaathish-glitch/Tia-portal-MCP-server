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
            var getService = project.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .FirstOrDefault(m => m.Name == "GetService" && m.IsGenericMethodDefinition &&
                    m.GetGenericArguments().Length == 1 && m.GetParameters().Length == 0);
            if (getService == null) throw new MissingMethodException(project.GetType().FullName, "GetService<T>()");
            var service = getService.MakeGenericMethod(sivarcType).Invoke(project, null);
            if (service == null) throw new InvalidOperationException("Project.GetService<Sivarc>() returned null.");
            result["SivarcServiceAvailable"] = true;
            var rules = Read(service, "ScreenRules") as IEnumerable;
            if (rules == null) throw new InvalidOperationException("SiVArc ScreenRules collection is unavailable.");
            var summaries = (List<object>)result["ScreenRules"];
            foreach (var rule in rules)
            {
                summaries.Add(new {
                    RuleType = rule.GetType().FullName,
                    Name = SafeRead(rule, "Name"),
                    Enabled = SafeRead(rule, "Enabled"),
                    Condition = SafeRead(rule, "Condition"),
                    LayoutField = SafeRead(rule, "LayoutField"),
                    LoopCount = SafeRead(rule, "LoopCount"),
                    LibraryScreen = Summarize(SafeRead(rule, "LibraryScreen")),
                    ProgramBlock = Summarize(SafeRead(rule, "ProgramBlock"))
                });
            }
        }
        catch (Exception ex)
        {
            result["SivarcServiceError"] = Unwrap(ex).ToString();
        }
        return result;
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
