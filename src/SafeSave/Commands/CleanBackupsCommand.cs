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
                RevitWindowHelper.ShowDialog(new CleanupWindow(App.Context, initialFolder));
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
