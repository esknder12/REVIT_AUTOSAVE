using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using SafeSave.Core.Services;
using SafeSave.Engine;
using SafeSave.UI;
using SafeSave.UI.Views;

namespace SafeSave.Commands
{
    /// <summary>Ribbon "Restore": snapshot list for the active project (dropdown can switch).</summary>
    [Transaction(TransactionMode.ReadOnly)]
    [Regeneration(RegenerationOption.Manual)]
    public class RestoreCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            try
            {
                UIApplication uiApp = commandData.Application;
                App.Context.UiApp = uiApp;
                string initialProject = null;
                DocumentState state = App.Context.GetActiveState();
                if (state != null && !string.IsNullOrWhiteSpace(state.PathName))
                {
                    initialProject = SnapshotNaming.SanitizeProjectName(state.PathName);
                }
                App.Context.Logger.Info("RestoreCommand",
                    "Restore clicked; opening restore window.");
                RevitWindowHelper.ShowModeless(
                    new RestoreWindow(App.Context, initialProject), commandData.Application);
                App.Context.Logger.Info("RestoreCommand", "Restore window opened (non-modal).");
                return Result.Succeeded;
            }
            catch (System.Exception ex)
            {
                message = ex.Message;
                try { App.Context.Logger.Error("RestoreCommand", "Restore window failed.", ex); }
                catch { }
                return Result.Failed;
            }
        }
    }
}
