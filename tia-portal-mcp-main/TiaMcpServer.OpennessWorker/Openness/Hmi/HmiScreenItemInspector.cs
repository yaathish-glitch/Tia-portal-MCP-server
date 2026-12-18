using Siemens.Engineering;
using Siemens.Engineering.HmiUnified;
using TiaMcpServer.Contracts.Hmi;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.OpennessWorker.Worker;

namespace TiaMcpServer.OpennessWorker.Openness.Hmi;

/// <summary>Read-only inspection using the same supported screen-item properties as hmi_read.</summary>
internal static class HmiScreenItemInspector
{
    public static HmiScreenItemInspectionInfo Inspect(
        HmiSoftware software, string screenName, string itemName, object project)
    {
        var listed = HmiScreenReader.ListScreenItems(
            software, screenName, new HmiPaging(0, 2000, "hmi_inspect_screen_item", null), project);

        var matches = listed.Items.Where(item =>
            string.Equals(item.Name, itemName, StringComparison.OrdinalIgnoreCase)).ToList();

        if (matches.Count == 0)
            throw new WorkerOperationException(WorkerFailureCategories.TargetNotFound,
                $"Screen item '{itemName}' was not found on screen '{listed.Screen}'. Use list_screen_items to verify its exact name.");
        if (matches.Count > 1)
            throw new WorkerOperationException(WorkerFailureCategories.TargetAmbiguous,
                $"More than one screen item matched '{itemName}' on screen '{listed.Screen}'.");

        var item = matches[0];
        var result = new HmiScreenItemInspectionInfo
        {
            Screen = listed.Screen,
            Name = item.Name,
            ItemType = item.ItemType,
            Left = item.Left,
            Top = item.Top,
            Width = item.Width,
            Height = item.Height,
            Visible = item.Visible,
            Enabled = item.Enabled,
            ProjectWasModified = false
        };

        result.UnsupportedProperties.Add("Text: not exposed by the verified TIA Portal V21 reader API.");
        result.UnsupportedProperties.Add("BackgroundColor and BorderColor: not exposed by the verified TIA Portal V21 reader API.");
        result.UnsupportedProperties.Add("Native events and system functions: unavailable through the installed V21 API surface; SiVArc composition API was not found.");
        result.UnsupportedProperties.AddRange(listed.Messages);
        return result;
    }
}