using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Runtime;
using Autodesk.Windows;

[assembly: ExtensionApplication(typeof(AutoCADCleanerPlugin.HcExtension))]

namespace AutoCADCleanerPlugin
{
    public class HcExtension : IExtensionApplication
    {
        private static readonly Dictionary<string, string> ButtonCommands = new(StringComparer.OrdinalIgnoreCase);
        private static readonly ICommand RibbonCommandHandler = new SendCommandHandler();
        private static bool _ribbonBuilt;
        private static bool _ribbonIdleSubscribed;
        private static bool _startupPromptSubscribed;
        private static bool _sessionDecisionTaken;
        private static bool _sessionEnabled = true;

        public void Initialize()
        {
            try
            {
                EnsureSessionPromptOnStartup();
            }
            catch
            {
                // Ribbon is optional UX; command availability should not depend on it.
            }
        }

        public void Terminate()
        {
            if (_ribbonIdleSubscribed)
            {
                Application.Idle -= OnRibbonIdle;
                _ribbonIdleSubscribed = false;
            }

            if (_startupPromptSubscribed)
            {
                Application.Idle -= OnStartupPromptIdle;
                _startupPromptSubscribed = false;
            }
        }

        [CommandMethod("HC_RIBBON_REFRESH")]
        public void RefreshRibbon()
        {
            Document? doc = Application.DocumentManager.MdiActiveDocument;
            Editor? ed = doc?.Editor;
            if (!EnsurePluginEnabled(ed))
            {
                ed?.WriteMessage("\n[HC] Modul wylaczony dla tej sesji.");
                return;
            }

            EnsureRibbon(force: true);
            ed?.WriteMessage("\n[HC] Ribbon refresh requested.");
        }

        public static bool EnsurePluginEnabled(Editor? ed)
        {
            if (_sessionDecisionTaken)
            {
                if (!_sessionEnabled)
                {
                    ed?.WriteMessage("\n[HC] Modul AutoCAD Cleaner jest wylaczony dla tej sesji.");
                }
                return _sessionEnabled;
            }

            if (ed == null)
            {
                Document? doc = Application.DocumentManager.MdiActiveDocument;
                ed = doc?.Editor;
                if (ed == null)
                {
                    return false;
                }
            }

            PromptKeywordOptions pko = new PromptKeywordOptions(
                "\n[HC] Wczytac AutoCAD Cleaner dla tej sesji? [Tak/Nie] <Tak>:",
                "Tak Nie")
            {
                AllowNone = true
            };

            PromptResult pr = ed.GetKeywords(pko);
            bool enabled = pr.Status != Autodesk.AutoCAD.EditorInput.PromptStatus.OK ||
                           string.Equals(pr.StringResult, "Tak", StringComparison.OrdinalIgnoreCase);

            _sessionDecisionTaken = true;
            _sessionEnabled = enabled;

            if (_startupPromptSubscribed)
            {
                Application.Idle -= OnStartupPromptIdle;
                _startupPromptSubscribed = false;
            }

            if (!_sessionEnabled)
            {
                RemoveRibbonTab();
                _ribbonBuilt = false;
                ed.WriteMessage("\n[HC] Modul AutoCAD Cleaner: WYLACZONY dla tej sesji.");
                return false;
            }

            ed.WriteMessage("\n[HC] Modul AutoCAD Cleaner: WLACZONY.");
            return true;
        }

        private static void EnsureSessionPromptOnStartup()
        {
            if (_sessionDecisionTaken || _startupPromptSubscribed)
            {
                return;
            }

            Application.Idle += OnStartupPromptIdle;
            _startupPromptSubscribed = true;
        }

        private static void OnStartupPromptIdle(object? sender, EventArgs e)
        {
            Document? doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null)
            {
                return;
            }

            if (!EnsurePluginEnabled(doc.Editor))
            {
                return;
            }

            EnsureRibbon(force: false);
        }

        private static void EnsureRibbon(bool force)
        {
            if (!_sessionDecisionTaken || !_sessionEnabled)
            {
                return;
            }

            if (!force && _ribbonBuilt)
            {
                return;
            }

            if (BuildRibbon())
            {
                _ribbonBuilt = true;
                if (_ribbonIdleSubscribed)
                {
                    Application.Idle -= OnRibbonIdle;
                    _ribbonIdleSubscribed = false;
                }

                return;
            }

            if (!_ribbonIdleSubscribed)
            {
                Application.Idle += OnRibbonIdle;
                _ribbonIdleSubscribed = true;
            }
        }

        private static void OnRibbonIdle(object? sender, EventArgs e)
        {
            EnsureRibbon(force: false);
        }

        private static void RemoveRibbonTab()
        {
            RibbonControl? ribbon = ComponentManager.Ribbon;
            if (ribbon == null)
            {
                return;
            }

            const string tabId = "HC_TOOLS_TAB";
            RibbonTab? existing = ribbon.Tabs.FirstOrDefault(t => string.Equals(t.Id, tabId, StringComparison.OrdinalIgnoreCase));
            if (existing != null)
            {
                ribbon.Tabs.Remove(existing);
            }
        }

        private static bool BuildRibbon()
        {
            RibbonControl? ribbon = ComponentManager.Ribbon;
            if (ribbon == null)
            {
                return false;
            }

            const string tabId = "HC_TOOLS_TAB";
            RibbonTab? existing = ribbon.Tabs.FirstOrDefault(t => string.Equals(t.Id, tabId, StringComparison.OrdinalIgnoreCase));
            if (existing != null)
            {
                ribbon.Tabs.Remove(existing);
            }

            ButtonCommands.Clear();

            var tab = new RibbonTab
            {
                Title = "HellCold Tools",
                Id = tabId
            };

            RibbonPanelSource auditFlowPanelSource = new RibbonPanelSource { Title = "Sciezka Audytu" };
            var auditRow1 = new RibbonRowPanel();
            auditRow1.Items.Add(CreateButton("hc_btn_audit", "1 Audit", "AUDIT_ACAD_REPORT", "audit.png",
                "Etap 1/4. Analiza stanu rysunku. Tworzy raport TXT (warstwy, obiekty, problemy, kandydaci do czyszczenia) w folderze FromPluginAutoCad. Nie modyfikuje DWG."));
            auditRow1.Items.Add(CreateButton("hc_btn_plan", "2 Plan", "HC_CLEAN_PLAN", "plan.png",
                "Etap 2/4. Buduje plan czyszczenia w pliku JSON: liczba obiektow do ByLayer i lista pustych warstw do usuniecia. Nie modyfikuje DWG."));

            var auditRow2 = new RibbonRowPanel();
            auditRow2.Items.Add(CreateButton("hc_btn_apply", "3 Apply", "HC_CLEAN_APPLY", "apply.png",
                "Etap 3/4. Wykonuje pelne czyszczenie rysunku: normalizacja ByLayer + usuwanie pustych warstw. Przed operacja tworzony jest backup DWG."));
            auditRow2.Items.Add(CreateButton("hc_btn_verify", "4 Verify", "HC_CLEAN_VERIFY", "verify.png",
                "Etap 4/4. Raport kontrolny po czyszczeniu (TXT): podsumowanie liczby obiektow, nie-ByLayer i pustych warstw. Nie modyfikuje DWG."));

            auditFlowPanelSource.Items.Add(auditRow1);
            auditFlowPanelSource.Items.Add(auditRow2);

            RibbonPanelSource singleActionsPanelSource = new RibbonPanelSource { Title = "Akcje Pojedyncze" };
            var singleRow1 = new RibbonRowPanel();
            singleRow1.Items.Add(CreateButton("hc_btn_bylayer", "ByLayer", "HC_CLEAN_APPLY_BYLAYER", "bylayer.png",
                "Modyfikuje DWG. Ustawia Color/Linetype/Lineweight obiektow na ByLayer. Nie usuwa warstw. Przed operacja tworzony jest backup DWG."));
            singleRow1.Items.Add(CreateButton("hc_btn_purge", "Purge", "HC_CLEAN_APPLY_PURGEEMPTY", "purge.png",
                "Modyfikuje DWG. Usuwa tylko puste warstwy mozliwe do usuniecia (z ochrona warstw systemowych i zaleznych). Przed operacja tworzony jest backup DWG."));
            singleRow1.Items.Add(CreateButton("hc_btn_move", "Move", "HC_ZMIENWARSTWE", "move-layer.png",
                "Modyfikuje DWG. Przenosi zaznaczone obiekty na nowe warstwy z prefiksem podanym przez uzytkownika."));

            var singleRow2 = new RibbonRowPanel();
            singleRow2.Items.Add(CreateButton("hc_btn_sumlen", "Sum Length", "HC_SUMADLUGOSCI", "sum-length.png",
                "Liczy sume dlugosci zaznaczonych linii/polilinii i wypisuje wynik od razu w konsoli. Nie tworzy CSV i nie modyfikuje DWG."));
            singleRow2.Items.Add(CreateButton("hc_btn_keep", "Keep", "HC_KEEPSELECTEDLAYERS", "keep-layers.png",
                "Zmienia widocznosc warstw. Pozostawia aktywne warstwy zaznaczonych obiektow oraz warstwy 0 i Defpoints, pozostale wylacza."));
            singleRow2.Items.Add(CreateButton("hc_btn_csv", "CSV", "HC_EXPORTDLUGOSCICSV", "export-csv.png",
                "Eksportuje zestawienie dlugosci zaznaczonych elementow do pliku CSV w folderze FromPluginAutoCad. Nie modyfikuje DWG."));

            var singleRow3 = new RibbonRowPanel();
            singleRow3.Items.Add(CreateButton("hc_btn_sumbylayer", "Sum ByLayer", "HC_SUMUJBYWARSTWA", "sum-length.png",
                "Liczy sume dlugosci w podziale na warstwy dla zaznaczonych linii/polilinii i wypisuje wynik w konsoli. Nie tworzy pliku i nie modyfikuje DWG."));
            singleRow3.Items.Add(CreateButton("hc_btn_rmphrase", "Usun Fraze", "HC_USUNFRAZEZWARSTW", "remove-phrase.png",
                "Modyfikuje DWG. Usuwa wskazana fraze z nazw warstw. Gdy zaznaczysz obiekty: zmienia tylko ich warstwy. Gdy nacisniesz Enter bez zaznaczenia: przetwarza wszystkie warstwy. W konsoli pokazuje pelne podsumowanie zmian i pominiec."));

            singleActionsPanelSource.Items.Add(singleRow1);
            singleActionsPanelSource.Items.Add(singleRow2);
            singleActionsPanelSource.Items.Add(singleRow3);

            tab.Panels.Add(new RibbonPanel { Source = auditFlowPanelSource });
            tab.Panels.Add(new RibbonPanel { Source = singleActionsPanelSource });
            ribbon.Tabs.Add(tab);
            return true;
        }

        private static RibbonButton CreateButton(string id, string text, string command, string iconFile, string tooltip)
        {
            ImageSource? smallIcon = LoadIcon(iconFile, 16);
            ImageSource? largeIcon = LoadIcon(iconFile, 32);
            ButtonCommands[id] = command;

            var button = new RibbonButton
            {
                Id = id,
                Text = text,
                ShowText = true,
                ShowImage = true,
                Orientation = Orientation.Horizontal,
                CommandHandler = RibbonCommandHandler,
                Size = RibbonItemSize.Standard,
                LargeImage = largeIcon,
                Image = smallIcon,
                ToolTip = tooltip
            };

            button.CommandParameter = command;
            return button;
        }

        private static string ResolveCommand(object? parameter)
        {
            if (parameter is string cmd)
            {
                return cmd.Trim();
            }

            if (parameter is RibbonCommandItem cmdItem)
            {
                if (cmdItem.CommandParameter is string cmdFromItem)
                {
                    return cmdFromItem.Trim();
                }

                string id = cmdItem.Id ?? string.Empty;
                if (!string.IsNullOrWhiteSpace(id) && ButtonCommands.TryGetValue(id, out string? command))
                {
                    return command;
                }
            }

            if (parameter is RibbonItem item)
            {
                string id = item.Id ?? string.Empty;
                if (!string.IsNullOrWhiteSpace(id) && ButtonCommands.TryGetValue(id, out string? command))
                {
                    return command;
                }
            }

            return string.Empty;
        }

        private static void ExecuteCommand(string command)
        {
            if (string.IsNullOrWhiteSpace(command))
            {
                return;
            }

            string macro = "\u001B\u001B" + command.Trim() + " ";

            try
            {
                Document? doc = Application.DocumentManager.MdiActiveDocument;
                if (doc != null)
                {
                    doc.Editor.WriteMessage($"\n[HC] Ribbon -> {command}");
                    doc.SendStringToExecute(macro, activate: true, wrapUpInactiveDoc: false, echoCommand: true);
                    return;
                }
            }
            catch
            {
            }

            try
            {
                dynamic acad = Application.AcadApplication;
                acad.ActiveDocument.SendCommand(macro);
            }
            catch
            {
            }
        }

        private static ImageSource? LoadIcon(string fileName, int decodeSize)
        {
            try
            {
                string? assemblyDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
                if (string.IsNullOrWhiteSpace(assemblyDir))
                {
                    return null;
                }

                string path = Path.Combine(assemblyDir, "Icons", fileName);
                if (!File.Exists(path))
                {
                    return null;
                }

                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.UriSource = new Uri(path, UriKind.Absolute);
                if (decodeSize > 0)
                {
                    bmp.DecodePixelWidth = decodeSize;
                    bmp.DecodePixelHeight = decodeSize;
                }
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.EndInit();
                bmp.Freeze();
                return bmp;
            }
            catch
            {
                return null;
            }
        }

        private sealed class SendCommandHandler : ICommand
        {
            public bool CanExecute(object? parameter) => true;
            public event EventHandler? CanExecuteChanged;

            public void Execute(object? parameter)
            {
                string command = ResolveCommand(parameter);
                ExecuteCommand(command);
            }
        }
    }
}
