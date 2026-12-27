using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using SafeSave.Core.Models;
using SafeSave.Engine;
using SafeSave.Resources;

namespace SafeSave.Commands
{
    /// <summary>Ribbon On/Off: turns auto-save on or off for the active project only.</summary>
    [Transaction(TransactionMode.ReadOnly)]
    [Regeneration(RegenerationOption.Manual)]
    public class ToggleAutoSaveCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            try
            {
                UIApplication uiApp = commandData.Application;
                App.Context.UiApp = uiApp;
                UIDocument uiDoc = uiApp.ActiveUIDocument;
                if (uiDoc == null)
                {
                    TaskDialog.Show(Strings.Prompt_WarningTitle, Strings.App_NoActiveDocument);
                    return Result.Succeeded;
                }

                Document doc = uiDoc.Document;
                App.Context.RegisterDocument(doc);
                DocumentState state = App.Context.GetActiveState();
                bool currentlyEnabled = state != null && state.Settings != null && state.Settings.AutoSaveEnabled;
                bool nowEnabled = !currentlyEnabled;
                App.Context.SetProjectEnabled(doc, nowEnabled);
                string title = ServiceContext.DisplayTitle(state);
                App.Context.AddActivity(ActivityKind.Info,
                    string.Format(nowEnabled ? Strings.Activity_ToggledOn : Strings.Activity_ToggledOff, title));
                App.Context.Logger.Info("ToggleAutoSaveCommand", title + " auto-save -> " + nowEnabled);
                App.ShowOrTogglePane(uiApp);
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
