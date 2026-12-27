using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using SafeSave.Engine;
using SafeSave.Resources;

namespace SafeSave.Commands
{
    /// <summary>Ribbon "Save now": manual save; also resets the auto-save timer.</summary>
    [Transaction(TransactionMode.ReadOnly)]
    [Regeneration(RegenerationOption.Manual)]
    public class SaveNowCommand : IExternalCommand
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

                App.Context.RegisterDocument(uiDoc.Document);
                DocumentState state = App.Context.GetActiveState();
                if (state != null)
                {
                    App.Context.Logger.Info("SaveNowCommand",
                        "Save now clicked for " + ServiceContext.DisplayTitle(state) + ".");
                    App.Context.RequestSave(state.Key, SaveRequestKind.ManualSave, true);
                }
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
