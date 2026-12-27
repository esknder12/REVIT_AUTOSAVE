using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using SafeSave.UI;
using SafeSave.UI.Views;

namespace SafeSave.Commands
{
    /// <summary>Ribbon "Settings": the SafeSave Settings dialog.</summary>
    [Transaction(TransactionMode.ReadOnly)]
    [Regeneration(RegenerationOption.Manual)]
    public class SettingsCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            try
            {
                App.Context.UiApp = commandData.Application;
                RevitWindowHelper.ShowDialog(new SettingsWindow(App.Context));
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
