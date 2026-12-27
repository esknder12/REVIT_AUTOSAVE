using System.IO;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using SafeSave.Engine;
using SafeSave.UI;
using SafeSave.UI.Views;

namespace SafeSave.Commands
{
    /// <summary>Ribbon "Clean backups": preview-then-Recycle-Bin cleanup window.</summary>
    [Transaction(TransactionMode.ReadOnly)]
    [Regeneration(RegenerationOption.Manual)]
    public class CleanBackupsCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            try
            {
                UIApplication uiApp = commandData.Application;
                App.Context.UiApp = uiApp;
                string initialFolder = null;
                DocumentState state = App.Context.GetActiveState();
                if (state != null && !string.IsNullOrWhiteSpace(state.PathName))
                {
                    initialFolder = Path.GetDirectoryName(state.PathName);
                }
                if (string.IsNullOrWhiteSpace(initialFolder))
                {
                    initialFolder = App.Context.GetSettingsForActiveOrGlobal().ResolvedSnapshotFolder;
                }
                App.Context.Logger.Info("CleanBackupsCommand",
                    "Clean backups clicked; opening cleanup window.");
                RevitWindowHelper.ShowModeless(
                    new CleanupWindow(App.Context, initialFolder), commandData.Application);
                App.Context.Logger.Info("CleanBackupsCommand", "Cleanup window opened (non-modal).");
                return Result.Succeeded;
            }
            catch (System.Exception ex)
            {
                message = ex.Message;
                try { App.Context.Logger.Error("CleanBackupsCommand", "Cleanup window failed.", ex); }
                catch { }
                return Result.Failed;
            }
        }
    }
}
