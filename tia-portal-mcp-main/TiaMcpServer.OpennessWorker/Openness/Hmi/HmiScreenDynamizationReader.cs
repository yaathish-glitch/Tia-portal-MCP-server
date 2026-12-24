using System.Collections;
using System.Drawing;
using System.Reflection;
using Siemens.Engineering.HmiUnified;
using TiaMcpServer.Contracts.Hmi;
using TiaMcpServer.OpennessWorker.Worker;

namespace TiaMcpServer.OpennessWorker.Openness.Hmi;

/// <summary>
/// Read-only reflection adapter for the Unified screen-item dynamization object graph.
/// Reflection is intentional: Siemens exposes version-specific composition types.
/// Missing or unreadable members are reported rather than interpreted as empty values.
/// </summary>
internal static class HmiScreenDynamizationReader
{
    public static HmiScreenItemDynamizationListInfo Read(
        HmiSoftware software, string screenName, string itemName)
    {
        var (resolvedScreen, item) = HmiScreenReader.FindScreenItem(software, screenName, itemName);
        var result = new HmiScreenItemDynamizationListInfo
        {
            Screen = resolvedScreen,
            Item = ReadString(item, "Name") ?? itemName,
            ItemType = item.GetType().Name,
            ProjectWasModified = false
        };

        var dynamizations = ReadMember(item, "Dynamizations", result.Messages);
        if (dynamizations is null)
        {
            result.Messages.Add("Dynamizations collection is not exposed or could not be read on this screen-item type.");
            result.IsComplete = false;
            return result;
        }

        if (dynamizations is not IEnumerable sequence)
        {
            result.Messages.Add("Dynamizations was readable but did not return an enumerable collection.");
            result.IsComplete = false;
            return result;
        }

        foreach (var dynamization in sequence)
        {
            if (dynamization is null)
            {
                result.Messages.Add("The Dynamizations collection contained a null entry.");
                result.IsComplete = false;
                continue;
            }

            var info = new HmiScreenItemDynamizationInfo
            {
                DynamizationType = dynamization.GetType().FullName,
                PropertyName = ReadString(dynamization, "PropertyName", result.Messages),
                Tag = ReadString(dynamization, "Tag", result.Messages)
            };

            var converter = ReadMember(dynamization, "ValueConverter", result.Messages);
            if (converter is not null)
            {
                info.ValueConverterType = converter.GetType().FullName;
                var mapping = ReadMember(converter, "MappingTable", result.Messages);
                if (mapping is not null)
                {
                    info.MappingTableType = mapping.GetType().FullName;
                    info.ConditionType = ReadString(mapping, "ConditionType", result.Messages);
                    var entries = ReadMember(mapping, "Entries", result.Messages);
                    if (entries is IEnumerable rows)
                    {
                        foreach (var row in rows)
                        {
                            if (row is null)
                            {
                                result.Messages.Add($"Mapping table for '{info.PropertyName ?? "unknown property"}' contained a null row.");
                                result.IsComplete = false;
                                continue;
                            }

                            info.Entries.Add(new HmiDynamizationMappingEntryInfo
                            {
                                EntryType = row.GetType().FullName,
                                Condition = ReadValue(row, "Condition", result.Messages),
                                Relevant = ReadValue(row, "Relevant", result.Messages),
                                Value = ReadValue(row, "Value", result.Messages)
                            });
                        }
                    }
                    else
                    {
                        result.Messages.Add($"MappingTable.Entries for '{info.PropertyName ?? "unknown property"}' is unavailable or not enumerable.");
                        result.IsComplete = false;
                    }
                }
            }

            result.Dynamizations.Add(info);
        }

        result.IsComplete = result.IsComplete && result.Messages.Count == 0;
        return result;
    }

    private static object? ReadMember(object target, string name, List<string> messages)
    {
        try
        {
            var property = target.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public);
            if (property?.CanRead != true)
            {
                messages.Add($"'{target.GetType().Name}.{name}' has no public getter in the loaded Openness API.");
                return null;
            }
            return property.GetValue(target);
        }
        catch (Exception ex)
        {
            messages.Add($"Could not read '{target.GetType().Name}.{name}': {ex.GetBaseException().Message}");
            return null;
        }
    }

    private static string? ReadString(object target, string name, List<string>? messages = null)
    {
        var value = messages is null ? SafeGet(target, name) : ReadMember(target, name, messages);
        return Format(value);
    }

    private static string? ReadValue(object target, string name, List<string> messages)
        => Format(ReadMember(target, name, messages));

    private static object? SafeGet(object target, string name)
    {
        try
        {
            var property = target.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public);
            return property?.CanRead == true ? property.GetValue(target) : null;
        }
        catch { return null; }
    }

    private static string? Format(object? value)
    {
        if (value is null) return null;
        if (value is Color color)
            return $"#{color.A:X2}{color.R:X2}{color.G:X2}{color.B:X2}";
        if (value is IFormattable formattable)
            return formattable.ToString(null, System.Globalization.CultureInfo.InvariantCulture);
        return value.ToString();
    }
}
