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
                RevitWindowHelper.ShowDialog(new RestoreWindow(App.Context, initialProject));
                return Result.Succeeded;
            }
            catch (System.Exception ex)
            {
                message = ex.Message;
                return Result.Failed;
            }
        }
    }
}
