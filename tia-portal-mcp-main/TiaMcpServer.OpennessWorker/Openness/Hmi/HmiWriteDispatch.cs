using Siemens.Engineering;
using TiaMcpServer.Contracts.Hmi;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.OpennessWorker.Worker;
namespace TiaMcpServer.OpennessWorker.Openness.Hmi;
public static class HmiWriteDispatch
{
    public static HmiWriteOutcomeInfo Write(ProjectBase project, string method, HmiWriteRequestInfo write)
    {
        var owner = HmiSoftwareLocator.FindUnique(project, write.HmiName, describeClassicDefault: false);
        HmiWriteExecutionScope.RecordOwner(owner);
        var software = owner.Software;
        try
        {
            var outcome = method switch
            {
                "hmi_create_tag_table" => HmiTagTableWriter.Create(software, write),
                "hmi_update_tag_table" => HmiTagTableWriter.Update(software, write),
                "hmi_delete_tag_table" => HmiTagTableWriter.Delete(software, write),
                "hmi_create_tag" => HmiTagWriter.Create(software, write),
                "hmi_update_tag" => HmiTagWriter.Update(software, write),
                "hmi_delete_tag" => HmiTagWriter.Delete(software, write),
                "hmi_create_alarm" => HmiAlarmWriter.Create(software, write),
                "hmi_update_alarm" => HmiAlarmWriter.Update(software, write),
                "hmi_delete_alarm" => HmiAlarmWriter.Delete(software, write),
                "hmi_create_screen" => HmiScreenWriter.CreateScreen(software, write),
                "hmi_create_screen_item" => HmiScreenWriter.CreateItem(project, software, write),
                "hmi_update_screen_item" => HmiScreenWriter.UpdateItem(project, software, write),
                "hmi_update_button_singlebit_colors" => HmiScreenWriter.UpdateButtonSingleBitColors(software, write),
                _ => throw new WorkerOperationException(WorkerFailureCategories.ValidationError, $"Unsupported HMI worker method '{method}'."),
            };

            // Persist screen-item engineering changes immediately. This uses the open
            // Project/LocalSession Save() API and never closes or reopens the user's project.
            if (method is "hmi_create_screen_item" or "hmi_update_screen_item")
                SaveEngineeringProject(project);

            return outcome;
        }
        finally { HmiSnapshotStore.Shared.DropFor(project, software); }
    }
    
    private static void SaveEngineeringProject(ProjectBase project)
    {
        var save = project.GetType().GetMethod("Save",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public,
            binder: null, types: Type.EmptyTypes, modifiers: null);
        if (save is null)
            throw new WorkerOperationException(WorkerFailureCategories.TargetKindUnsupported,
                $"The active engineering root '{project.GetType().FullName}' does not expose the TIA Portal Openness Save() method. " +
                "The screen-item change may already be applied in memory but was not saved to disk.");

        try
        {
            save.Invoke(project, null);
        }
        catch (System.Reflection.TargetInvocationException exception) when (exception.InnerException is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(exception.InnerException).Throw();
            throw;
        }
    }
}
