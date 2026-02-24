using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Runtime;

namespace AutoCADCleanerPlugin
{
    public class UtilityCommands
    {
        private const string OutputFolderName = "FromPluginAutoCad";

        [CommandMethod("HC_SUMADLUGOSCI")]
        public void SumSelectedLengths()
        {
            Document? doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null)
            {
                return;
            }

            Editor ed = doc.Editor;
            Database db = doc.Database;
            if (!HcExtension.EnsurePluginEnabled(ed))
            {
                return;
            }

            var filter = new SelectionFilter(new[]
            {
                new TypedValue((int)DxfCode.Start, "LINE,LWPOLYLINE,POLYLINE,ARC")
            });

            PromptSelectionResult psr = ed.GetSelection(filter);
            if (psr.Status != PromptStatus.OK)
            {
                ed.WriteMessage("\nBrak zaznaczenia.");
                return;
            }

            double total = 0.0;

            using (doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                foreach (ObjectId id in psr.Value.GetObjectIds())
                {
                    Entity? ent = tr.GetObject(id, OpenMode.ForRead) as Entity;
                    if (ent == null)
                    {
                        continue;
                    }

                    if (TryGetLength(ent, out double len))
                    {
                        total += len;
                    }
                }

                tr.Commit();
            }

            ed.WriteMessage($"\nSUMA DLUGOSCI = {total.ToString("F3", CultureInfo.InvariantCulture)}");
            ed.WriteMessage($"\n[HC] Podsumowanie: zaznaczone={psr.Value.Count}, suma={total.ToString("F3", CultureInfo.InvariantCulture)}");
        }

        [CommandMethod("HC_SUMAPOWIERZCHNI")]
        public void SumSelectedAreas()
        {
            Document? doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null)
            {
                return;
            }

            Editor ed = doc.Editor;
            Database db = doc.Database;
            if (!HcExtension.EnsurePluginEnabled(ed))
            {
                return;
            }

            var filter = new SelectionFilter(new[]
            {
                new TypedValue((int)DxfCode.Start, "LWPOLYLINE,POLYLINE,HATCH")
            });

            PromptSelectionResult psr = ed.GetSelection(filter);
            if (psr.Status != PromptStatus.OK)
            {
                ed.WriteMessage("\nBrak zaznaczenia.");
                return;
            }

            double total = 0.0;

            using (doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                foreach (ObjectId id in psr.Value.GetObjectIds())
                {
                    Entity? ent = tr.GetObject(id, OpenMode.ForRead) as Entity;
                    if (ent == null)
                    {
                        continue;
                    }

                    if (TryGetArea(ent, out double area))
                    {
                        total += area;
                    }
                }

                tr.Commit();
            }

            ed.WriteMessage($"\nSUMA POWIERZCHNI = {total.ToString("F3", CultureInfo.InvariantCulture)}");
            ed.WriteMessage($"\n[HC] Podsumowanie: zaznaczone={psr.Value.Count}, suma={total.ToString("F3", CultureInfo.InvariantCulture)}");
        }

        [CommandMethod("HC_SUMUJBYWARSTWA")]
        public void SumSelectedLengthsByLayer()
        {
            Document? doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null)
            {
                return;
            }

            Editor ed = doc.Editor;
            Database db = doc.Database;
            if (!HcExtension.EnsurePluginEnabled(ed))
            {
                return;
            }

            var filter = new SelectionFilter(new[]
            {
                new TypedValue((int)DxfCode.Start, "LINE,LWPOLYLINE,POLYLINE,ARC")
            });

            PromptSelectionResult psr = ed.GetSelection(filter);
            if (psr.Status != PromptStatus.OK)
            {
                ed.WriteMessage("\nBrak zaznaczenia.");
                return;
            }

            var byLayer = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);

            using (doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                foreach (ObjectId id in psr.Value.GetObjectIds())
                {
                    Entity? ent = tr.GetObject(id, OpenMode.ForRead) as Entity;
                    if (ent == null || !TryGetLength(ent, out double len))
                    {
                        continue;
                    }

                    string layer = ent.Layer ?? "<NO_LAYER>";
                    if (byLayer.TryGetValue(layer, out double current))
                    {
                        byLayer[layer] = current + len;
                    }
                    else
                    {
                        byLayer[layer] = len;
                    }
                }

                tr.Commit();
            }

            ed.WriteMessage("\n--- SUMY DLUGOSCI WG WARSTW ---");
            foreach (var kv in byLayer.OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase))
            {
                ed.WriteMessage($"\n{kv.Key} | {kv.Value.ToString("F3", CultureInfo.InvariantCulture)}");
            }
            ed.WriteMessage($"\n[HC] Podsumowanie: warstwy={byLayer.Count}, obiekty zaznaczone={psr.Value.Count}");
        }

        [CommandMethod("HC_EXPORTDLUGOSCICSV")]
        public void ExportSelectedLengthsCsv()
        {
            Document? doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null)
            {
                return;
            }

            Editor ed = doc.Editor;
            Database db = doc.Database;
            if (!HcExtension.EnsurePluginEnabled(ed))
            {
                return;
            }

            var filter = new SelectionFilter(new[]
            {
                new TypedValue((int)DxfCode.Start, "LINE,LWPOLYLINE,POLYLINE,ARC")
            });

            PromptSelectionResult psr = ed.GetSelection(filter);
            if (psr.Status != PromptStatus.OK)
            {
                ed.WriteMessage("\nBrak zaznaczenia.");
                return;
            }

            string output = BuildDefaultCsvPath(db.Filename);
            int exported = 0;

            using (doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            using (var sw = new StreamWriter(output, false, new UTF8Encoding(false)))
            {
                sw.WriteLine("Layer;Part1;Part2;Part3;Length");

                foreach (ObjectId id in psr.Value.GetObjectIds())
                {
                    Entity? ent = tr.GetObject(id, OpenMode.ForRead) as Entity;
                    if (ent == null || !TryGetLength(ent, out double len))
                    {
                        continue;
                    }

                    string layer = ent.Layer ?? string.Empty;
                    string[] parts = layer.Split(new[] { '_' }, StringSplitOptions.None);
                    string p1 = parts.Length > 0 ? parts[0] : string.Empty;
                    string p2 = parts.Length > 1 ? parts[1] : string.Empty;
                    string p3 = parts.Length > 2 ? parts[2] : string.Empty;

                    sw.WriteLine(string.Join(";", EscapeCsv(layer), EscapeCsv(p1), EscapeCsv(p2), EscapeCsv(p3), len.ToString("F3", CultureInfo.InvariantCulture)));
                    exported++;
                }

                tr.Commit();
            }

            ed.WriteMessage($"\n[HC] Zapisano CSV: {output} (wiersze: {exported})");
            ed.WriteMessage($"\n[HC] Podsumowanie: zaznaczone={psr.Value.Count}, wyeksportowane={exported}");
        }

        [CommandMethod("HC_ZMIENWARSTWE")]
        public void MoveToPrefixedLayer()
        {
            Document? doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null)
            {
                return;
            }

            Editor ed = doc.Editor;
            Database db = doc.Database;
            if (!HcExtension.EnsurePluginEnabled(ed))
            {
                return;
            }

            PromptStringOptions pso = new PromptStringOptions("\nPodaj prefiks dla nowej warstwy: ")
            {
                AllowSpaces = true
            };
            PromptResult prefixResult = ed.GetString(pso);
            if (prefixResult.Status != PromptStatus.OK || string.IsNullOrWhiteSpace(prefixResult.StringResult))
            {
                ed.WriteMessage("\nAnulowano.");
                return;
            }
            string prefix = prefixResult.StringResult.Trim();

            PromptSelectionResult psr = ed.GetSelection();
            if (psr.Status != PromptStatus.OK)
            {
                ed.WriteMessage("\nBrak zaznaczenia.");
                return;
            }

            int moved = 0;

            using (doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                LayerTable lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);

                foreach (ObjectId id in psr.Value.GetObjectIds())
                {
                    Entity? ent = tr.GetObject(id, OpenMode.ForWrite) as Entity;
                    if (ent == null)
                    {
                        continue;
                    }

                    string srcName = ent.Layer;
                    string dstName = $"{prefix}_{srcName}";
                    ObjectId dstLayerId = EnsureLayer(tr, lt, srcName, dstName);
                    ent.LayerId = dstLayerId;
                    moved++;
                }

                tr.Commit();
            }

            ed.WriteMessage($"\n[HC] Przeniesiono {moved} obiektow.");
            ed.WriteMessage($"\n[HC] Podsumowanie: prefiks='{prefix}', zaznaczone={psr.Value.Count}, przeniesione={moved}");
        }

        [CommandMethod("HC_KEEPSELECTEDLAYERS")]
        public void KeepOnlySelectedLayersVisible()
        {
            Document? doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null)
            {
                return;
            }

            Editor ed = doc.Editor;
            Database db = doc.Database;
            if (!HcExtension.EnsurePluginEnabled(ed))
            {
                return;
            }

            PromptSelectionResult psr = ed.GetSelection();
            if (psr.Status != PromptStatus.OK)
            {
                ed.WriteMessage("\nBrak zaznaczenia.");
                return;
            }

            var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "0", "Defpoints" };

            using (doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                LayerTable lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);

                foreach (ObjectId id in psr.Value.GetObjectIds())
                {
                    Entity ent = tr.GetObject(id, OpenMode.ForRead) as Entity;
                    if (ent != null && !string.IsNullOrWhiteSpace(ent.Layer))
                    {
                        keep.Add(ent.Layer);
                    }
                }

                LayerTableRecord currentLayer = (LayerTableRecord)tr.GetObject(db.Clayer, OpenMode.ForRead);
                keep.Add(currentLayer.Name);

                int skipped = 0;
                foreach (ObjectId layerId in lt)
                {
                    try
                    {
                        LayerTableRecord ltr = (LayerTableRecord)tr.GetObject(layerId, OpenMode.ForWrite);
                        ltr.IsOff = !keep.Contains(ltr.Name);
                    }
                    catch
                    {
                        skipped++;
                    }
                }

                tr.Commit();
                if (skipped > 0)
                {
                    ed.WriteMessage($"\n[HC] Pominieto warstwy (nie mozna zmienic): {skipped}");
                }
            }

            ed.WriteMessage($"\n[HC] Pozostawiono widoczne warstwy: {keep.Count}");
            ed.WriteMessage($"\n[HC] Podsumowanie: obiekty zaznaczone={psr.Value.Count}, warstwy zachowane={keep.Count}");
        }

        [CommandMethod("HC_USUNFRAZEZWARSTW")]
        public void RemovePhraseFromLayerNames()
        {
            Document? doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null)
            {
                return;
            }

            Editor ed = doc.Editor;
            Database db = doc.Database;
            if (!HcExtension.EnsurePluginEnabled(ed))
            {
                return;
            }

            PromptStringOptions phrasePrompt = new PromptStringOptions("\nPodaj fraze do usuniecia z nazw warstw: ")
            {
                AllowSpaces = true
            };
            PromptResult phraseResult = ed.GetString(phrasePrompt);
            if (phraseResult.Status != PromptStatus.OK || string.IsNullOrWhiteSpace(phraseResult.StringResult))
            {
                ed.WriteMessage("\nAnulowano.");
                return;
            }

            string phrase = phraseResult.StringResult;
            var selectionPrompt = new PromptSelectionOptions
            {
                MessageForAdding = "\nWybierz obiekty (ich warstwy beda edytowane) lub Enter = wszystkie warstwy: "
            };
            PromptSelectionResult psr = ed.GetSelection(selectionPrompt);
            bool useAllLayers = psr.Status != PromptStatus.OK;
            if (psr.Status == PromptStatus.Cancel)
            {
                ed.WriteMessage("\nAnulowano.");
                return;
            }

            var targetLayers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            using (doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                LayerTable lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
                LayerTableRecord currentLayer = (LayerTableRecord)tr.GetObject(db.Clayer, OpenMode.ForRead);

                if (useAllLayers)
                {
                    foreach (ObjectId layerId in lt)
                    {
                        LayerTableRecord ltr = (LayerTableRecord)tr.GetObject(layerId, OpenMode.ForRead);
                        targetLayers.Add(ltr.Name);
                    }
                }
                else
                {
                    foreach (ObjectId entId in psr.Value.GetObjectIds())
                    {
                        Entity? ent = tr.GetObject(entId, OpenMode.ForRead) as Entity;
                        if (ent != null && !string.IsNullOrWhiteSpace(ent.Layer))
                        {
                            targetLayers.Add(ent.Layer);
                        }
                    }
                }

                int renamed = 0;
                int unchanged = 0;
                int emptyName = 0;
                int conflicts = 0;
                int skipped = 0;
                int protectedCurrent = 0;

                foreach (string oldName in targetLayers.OrderBy(n => n, StringComparer.OrdinalIgnoreCase))
                {
                    string newName = oldName.Replace(phrase, string.Empty, StringComparison.OrdinalIgnoreCase).Trim();
                    if (string.Equals(oldName, newName, StringComparison.Ordinal))
                    {
                        unchanged++;
                        continue;
                    }

                    if (string.IsNullOrWhiteSpace(newName))
                    {
                        emptyName++;
                        continue;
                    }

                    if (string.Equals(oldName, currentLayer.Name, StringComparison.OrdinalIgnoreCase))
                    {
                        protectedCurrent++;
                        continue;
                    }

                    if (lt.Has(newName))
                    {
                        conflicts++;
                        continue;
                    }

                    try
                    {
                        LayerTableRecord ltr = (LayerTableRecord)tr.GetObject(lt[oldName], OpenMode.ForWrite);
                        ltr.Name = newName;
                        renamed++;
                    }
                    catch
                    {
                        skipped++;
                    }
                }

                tr.Commit();

                ed.WriteMessage($"\n[HC] Usuwanie frazy '{phrase}' zakonczone.");
                ed.WriteMessage($"\n[HC] Zmieniono nazwy warstw: {renamed}");
                ed.WriteMessage($"\n[HC] Bez zmian (fraza nie wystepuje): {unchanged}");
                ed.WriteMessage($"\n[HC] Pominieto (pusta nazwa po zmianie): {emptyName}");
                ed.WriteMessage($"\n[HC] Pominieto (konflikt nazwy): {conflicts}");
                ed.WriteMessage($"\n[HC] Pominieto (aktywna biezaca warstwa): {protectedCurrent}");
                ed.WriteMessage($"\n[HC] Pominieto (blokada/system/xref): {skipped}");
                ed.WriteMessage($"\n[HC] Podsumowanie: tryb={(useAllLayers ? "wszystkie warstwy" : "warstwy z zaznaczenia")}, kandydaci={targetLayers.Count}, zmienione={renamed}");
            }
        }

        private static ObjectId EnsureLayer(Transaction tr, LayerTable lt, string srcLayerName, string dstLayerName)
        {
            if (lt.Has(dstLayerName))
            {
                return lt[dstLayerName];
            }

            lt.UpgradeOpen();
            LayerTableRecord src = (LayerTableRecord)tr.GetObject(lt[srcLayerName], OpenMode.ForRead);
            var dst = new LayerTableRecord
            {
                Name = dstLayerName,
                Color = src.Color,
                IsFrozen = src.IsFrozen,
                IsLocked = src.IsLocked,
                IsPlottable = src.IsPlottable,
                LineWeight = src.LineWeight,
                LinetypeObjectId = src.LinetypeObjectId
            };

            ObjectId id = lt.Add(dst);
            tr.AddNewlyCreatedDBObject(dst, true);
            return id;
        }

        private static bool TryGetLength(Entity ent, out double length)
        {
            length = 0.0;
            if (ent is Curve curve)
            {
                try
                {
                    double start = curve.GetDistanceAtParameter(curve.StartParam);
                    double end = curve.GetDistanceAtParameter(curve.EndParam);
                    length = Math.Abs(end - start);
                    return true;
                }
                catch
                {
                    return false;
                }
            }

            return false;
        }

        private static bool TryGetArea(Entity ent, out double area)
        {
            area = 0.0;
            try
            {
                dynamic dyn = ent;
                area = (double)dyn.Area;
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static string BuildDefaultCsvPath(string dwgPath)
        {
            string baseDir = !string.IsNullOrWhiteSpace(dwgPath) && File.Exists(dwgPath)
                ? Path.GetDirectoryName(dwgPath)
                : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

            if (string.IsNullOrWhiteSpace(baseDir))
            {
                baseDir = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            }

            string outputDir = Path.Combine(baseDir, OutputFolderName);
            Directory.CreateDirectory(outputDir);

            string ts = DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
            return Path.Combine(outputDir, $"ExportDlugosci_{ts}.csv");
        }

        private static string EscapeCsv(string value)
        {
            if (value == null)
            {
                return string.Empty;
            }

            return value.Replace(";", "_").Replace("\r", " ").Replace("\n", " ");
        }

    }
}
