using System;
using System.IO;
using System.Reflection;
using System.Windows.Media.Imaging;
using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Events;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;
using SafeSave.Commands;
using SafeSave.Engine;
using SafeSave.Resources;
using SafeSave.UI.Views;

namespace SafeSave
{
    /// <summary>
    /// Add-in entry point (spec: App, IExternalApplication). Builds the SafeSave
    /// ribbon tab, registers the dockable status pane and subscribes to the
    /// controlled-application events that drive the DocumentTracker.
    ///
    /// Every handler catches all exceptions: a failure here must never take
    /// Revit down.
    /// </summary>
    public class App : IExternalApplication
    {
        /// <summary>Fixed pane identity (must never change between releases).</summary>
        public static readonly Guid StatusPaneGuid = new Guid("9F3C2A7E-4B1D-4E8A-9C2F-5A6B7C8D9E0F");

        public static DockablePaneId StatusPaneId
        {
            get { return new DockablePaneId(StatusPaneGuid); }
        }

        public static ServiceContext Context { get; private set; }

        private bool _paneShownAtStartup;
        private StatusPane _statusPane;
        private UIControlledApplication _controlledApplication;

        public Result OnStartup(UIControlledApplication application)
        {
            RegisterAssemblyResolveFirst();
            _controlledApplication = application;

            if (Context != null)
            {
                // Duplicate load (e.g. manifest found twice): keep the first instance.
                LogStartupError("OnStartup called again; ignoring duplicate load.", null);
                return Result.Succeeded;
            }

            // Each step is isolated: a failure in settings/pane/events must never
            // prevent the ribbon tab from appearing.
            try
            {
                Context = new ServiceContext();
                Context.Logger.Info("App", "SafeSave starting (licence gate: " +
                    SafeSave.Licensing.LicenseGate.IsLicensed() + ", edition " +
                    SafeSave.Licensing.LicenseGate.Edition + ").");
            }
            catch (Exception ex)
            {
                LogStartupError("ServiceContext creation failed.", ex);
            }

            try { SubscribeEvents(application); }
            catch (Exception ex) { LogStartupError("SubscribeEvents failed.", ex); }

            try { RegisterDockablePane(application); }
            catch (Exception ex) { LogStartupError("RegisterDockablePane failed.", ex); }

            bool ribbonOk = false;
            try
            {
                CreateRibbon(application);
                ribbonOk = true;
            }
            catch (Exception ex)
            {
                LogStartupError("CreateRibbon failed.", ex);
            }

            if (Context != null)
            {
                try { Context.Start(); }
                catch (Exception ex) { LogStartupError("Context.Start failed.", ex); }
            }

            return ribbonOk ? Result.Succeeded : Result.Failed;
        }

        private static void LogStartupError(string message, Exception ex)
        {
            try
            {
                if (Context != null)
                {
                    Context.Logger.Error("App", message, ex);
                    return;
                }
            }
            catch
            {
            }
            try
            {
                string dir = System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "SafeSave", "Logs");
                System.IO.Directory.CreateDirectory(dir);
                System.IO.File.AppendAllText(
                    System.IO.Path.Combine(dir, "startup-errors.txt"),
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + message +
                    (ex != null ? " " + ex : string.Empty) + Environment.NewLine);
            }
            catch
            {
            }
        }

        public Result OnShutdown(UIControlledApplication application)
        {
            try
            {
                UnsubscribeEvents(application);
                // v1.0.18: close our windows and release the panel view-model
                // OURSELVES, while the UI thread is still healthy, instead of
                // leaving Revit's teardown to destroy them abruptly.
                try { SafeSave.UI.RevitWindowHelper.CloseAllModeless(); }
                catch { }
                try
                {
                    if (_statusPane != null && _statusPane.ViewModel != null)
                    {
                        _statusPane.ViewModel.Dispose();
                    }
                }
                catch { }
                if (Context != null)
                {
                    Context.Shutdown();
                }
            }
            catch
            {
            }
            return Result.Succeeded;
        }

        // ------------------------------------------------------------------
        private void SubscribeEvents(UIControlledApplication application)
        {
            ControlledApplication controlled = application.ControlledApplication;
            controlled.DocumentOpened += OnDocumentOpened;
            controlled.DocumentCreated += OnDocumentCreated;
            controlled.DocumentClosing += OnDocumentClosing;
            controlled.DocumentChanged += OnDocumentChanged;
            controlled.DocumentSaved += OnDocumentSaved;
            controlled.DocumentSynchronizedWithCentral += OnDocumentSynchronized;
            controlled.DocumentPrinting += OnPrintingStarted;
            controlled.DocumentPrinted += OnPrintingCompleted;

            application.ViewActivated += OnViewActivated;
        }

        private void UnsubscribeEvents(UIControlledApplication application)
        {
            try
            {
                ControlledApplication controlled = application.ControlledApplication;
                controlled.DocumentOpened -= OnDocumentOpened;
                controlled.DocumentCreated -= OnDocumentCreated;
                controlled.DocumentClosing -= OnDocumentClosing;
                controlled.DocumentChanged -= OnDocumentChanged;
                controlled.DocumentSaved -= OnDocumentSaved;
                controlled.DocumentSynchronizedWithCentral -= OnDocumentSynchronized;
                controlled.DocumentPrinting -= OnPrintingStarted;
                controlled.DocumentPrinted -= OnPrintingCompleted;

                application.ViewActivated -= OnViewActivated;
            }
            catch
            {
            }
        }

        private void OnDocumentOpened(object sender, DocumentOpenedEventArgs e)
        {
            Safe(delegate
            {
                Document doc = e.Document;
                Context.RegisterDocument(doc);
                MaybeShowPaneAtStartup(sender as UIApplication);
            });
        }

        private void OnDocumentCreated(object sender, DocumentCreatedEventArgs e)
        {
            Safe(delegate
            {
                Document doc = e.Document;
                Context.RegisterDocument(doc);
            });
        }

        private void OnDocumentClosing(object sender, DocumentClosingEventArgs e)
        {
            Safe(delegate { Context.UnregisterDocument(e.Document); });
        }

        private void OnDocumentChanged(object sender, DocumentChangedEventArgs e)
        {
            Safe(delegate
            {
                if (e.GetAddedElementIds().Count == 0 &&
                    e.GetModifiedElementIds().Count == 0 &&
                    e.GetDeletedElementIds().Count == 0)
                {
                    return;
                }
                Document doc = null;
                UIApplication uiApp = sender as UIApplication;
                if (uiApp == null) uiApp = Context.UiApp;
                if (uiApp != null && uiApp.ActiveUIDocument != null)
                {
                    doc = uiApp.ActiveUIDocument.Document;
                }
                if (doc != null)
                {
                    Context.OnDocumentChanged(doc);
                }
            });
        }

        private void OnDocumentSaved(object sender, DocumentSavedEventArgs e)
        {
            Safe(delegate { Context.HandleDocumentSaved(e.Document); });
        }

        private void OnDocumentSynchronized(object sender, DocumentSynchronizedWithCentralEventArgs e)
        {
            Safe(delegate { Context.HandleDocumentSynchronized(e.Document); });
        }

        private void OnViewActivated(object sender, ViewActivatedEventArgs e)
        {
            Safe(delegate
            {
                UIApplication uiApp = sender as UIApplication;
                if (uiApp != null)
                {
                    Context.UiApp = uiApp;
                }
                if (e.Document != null)
                {
                    Context.SetActiveDocument(e.Document);
                }
                MaybeShowPaneAtStartup(uiApp);
            });
        }

        private void OnPrintingStarted(object sender, DocumentPrintingEventArgs e)
        {
            Safe(delegate { Context.Tracker.SetBusyOtherOperation(true); });
        }

        private void OnPrintingCompleted(object sender, DocumentPrintedEventArgs e)
        {
            Safe(delegate { Context.Tracker.SetBusyOtherOperation(false); });
        }

        // ------------------------------------------------------------------
        private void RegisterDockablePane(UIControlledApplication application)
        {
            if (DockablePane.PaneIsRegistered(StatusPaneId))
            {
                return;
            }
            StatusPane pane = new StatusPane(Context);
            _statusPane = pane;
            application.RegisterDockablePane(StatusPaneId, Strings.Ribbon_Tab, pane);
        }

        private void MaybeShowPaneAtStartup(UIApplication uiApp)
        {
            if (_paneShownAtStartup || uiApp == null) return;
            try
            {
                if (!Context.GetSettingsForActiveOrGlobal().ShowStatusPanelAtStartup)
                {
                    _paneShownAtStartup = true;
                    return;
                }
                DockablePane pane = uiApp.GetDockablePane(StatusPaneId);
                if (pane != null && !pane.IsShown())
                {
                    pane.Show();
                }
                _paneShownAtStartup = true;
            }
            catch (Exception ex)
            {
                Context.Logger.Warn("App", "Could not show status pane: " + ex.Message);
            }
        }

        public static void ShowOrTogglePane(UIApplication uiApp)
        {
            if (uiApp == null) return;
            try
            {
                DockablePane pane = uiApp.GetDockablePane(StatusPaneId);
                if (pane == null) return;
                if (pane.IsShown())
                {
                    pane.Hide();
                }
                else
                {
                    pane.Show();
                }
            }
            catch (Exception ex)
            {
                if (Context != null)
                {
                    Context.Logger.Warn("App", "Could not toggle status pane: " + ex.Message);
                }
            }
        }

        // ------------------------------------------------------------------
        private void CreateRibbon(UIControlledApplication application)
        {
            string tabName = Strings.Ribbon_Tab;
            try
            {
                application.CreateRibbonTab(tabName);
            }
            catch (ArgumentException)
            {
                // Tab already exists (e.g. partial reload); reuse it.
            }

            RibbonPanel panel = application.CreateRibbonPanel(tabName, Strings.Ribbon_Tab);
            string assemblyPath = Assembly.GetExecutingAssembly().Location;

            // Auto-save toggle (main button) with the status panel on its drop-down,
            // keeping the five-button tab from the specification.
            PushButtonData toggleData = new PushButtonData(
                "SafeSaveToggle", Strings.Ribbon_Toggle, assemblyPath,
                typeof(ToggleAutoSaveCommand).FullName);
            SetButtonImages(toggleData, "toggle");
            toggleData.ToolTip = Strings.Ribbon_ToggleTooltip;

            SplitButtonData splitData = new SplitButtonData(
                "SafeSaveToggleSplit", assemblyPath);
            SplitButton split = panel.AddItem(splitData) as SplitButton;
            if (split != null)
            {
                PushButtonData statusData = new PushButtonData(
                    "SafeSaveStatusPanel", Strings.Ribbon_StatusPanel, assemblyPath,
                    typeof(ShowStatusPanelCommand).FullName);
                SetButtonImages(statusData, "status");
                statusData.ToolTip = Strings.Ribbon_StatusPanelTooltip;
                split.AddPushButton(statusData);
            }

            AddButton(panel, "SafeSaveSaveNow", Strings.Ribbon_SaveNow, Strings.Ribbon_SaveNowTooltip,
                "save", typeof(SaveNowCommand).FullName, assemblyPath);
            AddButton(panel, "SafeSaveRestore", Strings.Ribbon_Restore, Strings.Ribbon_RestoreTooltip,
                "restore", typeof(RestoreCommand).FullName, assemblyPath);
            AddButton(panel, "SafeSaveCleanBackups", Strings.Ribbon_CleanBackups, Strings.Ribbon_CleanBackupsTooltip,
                "cleanup", typeof(CleanBackupsCommand).FullName, assemblyPath);
            AddButton(panel, "SafeSaveSettings", Strings.Ribbon_Settings, Strings.Ribbon_SettingsTooltip,
                "settings", typeof(SettingsCommand).FullName, assemblyPath);
        }

        private static void AddButton(RibbonPanel panel, string name, string text, string toolTip,
            string icon, string className, string assemblyPath)
        {
            PushButtonData data = new PushButtonData(name, text, assemblyPath, className);
            SetButtonImages(data, icon);
            data.ToolTip = toolTip;
            panel.AddItem(data);
        }

        private static void SetButtonImages(PushButtonData data, string iconName)
        {
            try
            {
                data.LargeImage = LoadIcon(iconName, 32);
                data.Image = LoadIcon(iconName, 16);
            }
            catch
            {
                // Text-only buttons are acceptable if an icon fails to load.
            }
        }

        private static BitmapImage LoadIcon(string iconName, int size)
        {
            Uri uri = new Uri(
                "pack://application:,,,/SafeSave;component/Resources/Icons/" + iconName + size + ".png",
                UriKind.Absolute);
            BitmapImage image = new BitmapImage(uri);
            image.Freeze();
            return image;
        }

        // ------------------------------------------------------------------
        /// <summary>
        /// SafeSave.Core.dll sits next to SafeSave.dll. Registering the resolver
        /// as the very first startup statement lets the add-in find it on every
        /// runtime (LoadFrom probing on .NET Framework, default context on .NET).
        /// </summary>
        private static void RegisterAssemblyResolveFirst()
        {
#if NETFRAMEWORK
            AppDomain.CurrentDomain.AssemblyResolve += OnAssemblyResolve;
#else
            System.Runtime.Loader.AssemblyLoadContext.Default.Resolving += OnAssemblyResolving;
#endif
        }

#if NETFRAMEWORK
        private static Assembly OnAssemblyResolve(object sender, ResolveEventArgs args)
        {
            return LoadSibling(args.Name);
        }
#else
        private static Assembly OnAssemblyResolving(
            System.Runtime.Loader.AssemblyLoadContext context, AssemblyName name)
        {
            return LoadSibling(name.FullName);
        }
#endif

        private static Assembly LoadSibling(string requestedName)
        {
            try
            {
                string shortName = new AssemblyName(requestedName).Name;
                if (!string.Equals(shortName, "SafeSave.Core", StringComparison.OrdinalIgnoreCase))
                {
                    return null;
                }
                string dir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
                string candidate = Path.Combine(dir, "SafeSave.Core.dll");
                if (File.Exists(candidate))
                {
                    return Assembly.LoadFrom(candidate);
                }
            }
            catch
            {
            }
            return null;
        }

        private void Safe(Action action)
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                try
                {
                    if (Context != null)
                    {
                        Context.Logger.Error("App", "Event handler failed.", ex);
                    }
                }
                catch
                {
                }
            }
        }
    }
}
