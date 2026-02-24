using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Runtime;

namespace AutoCADCleanerPlugin
{
    public class AuditCommands
    {
        private const string OutputFolderName = "FromPluginAutoCad";

        private static readonly HashSet<string> EssentialLayers = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "0",
            "Defpoints"
        };

        [CommandMethod("AUDIT_ACAD_REPORT")]
        public void AuditAcadReport()
        {
            Document? doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null)
            {
                return;
            }

            if (!HcExtension.EnsurePluginEnabled(doc.Editor))
            {
                return;
            }

            Database db = doc.Database;
            string reportPath;
            int layerCount;
            int objectCount;
            int emptyLayerCount;
            int issueCount;

            using (DocumentLock docLock = doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                LayerStats layerStats = AnalyzeLayers(db, tr);
                ObjectStats objectStats = AnalyzeObjects(db, tr);
                List<string> emptyLayers = layerStats.ByName.Keys
                    .Where(name => !objectStats.CountPerLayer.ContainsKey(name))
                    .ToList();
                int layerIssues = CountLayerIssues(layerStats.ByName.Values);
                issueCount = objectStats.Layer0Suspicious.Count + objectStats.NonByLayer.Count + layerIssues;
                layerCount = layerStats.ByName.Count;
                objectCount = objectStats.TotalObjects;
                emptyLayerCount = emptyLayers.Count;

                string report = BuildReport(doc, layerStats, objectStats);
                reportPath = GetReportPath(doc.Name, db.Filename);
                File.WriteAllText(reportPath, report, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

                tr.Commit();
            }

            doc.Editor.WriteMessage($"\n[AUDIT] Raport zapisany: {reportPath}");
            doc.Editor.WriteMessage($"\n[AUDIT] Podsumowanie: warstwy={layerCount}, obiekty={objectCount}, puste warstwy={emptyLayerCount}, problemy={issueCount}");
        }

        private static LayerStats AnalyzeLayers(Database db, Transaction tr)
        {
            var byName = new Dictionary<string, LayerInfo>(StringComparer.OrdinalIgnoreCase);
            LayerTable lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);

            foreach (ObjectId layerId in lt)
            {
                LayerTableRecord ltr = (LayerTableRecord)tr.GetObject(layerId, OpenMode.ForRead);
                var info = new LayerInfo
                {
                    Name = ltr.Name,
                    IsFrozen = ltr.IsFrozen,
                    IsLocked = ltr.IsLocked,
                    IsOff = ltr.IsOff,
                    IsPlottable = ltr.IsPlottable,
                    LinetypeObjectId = ltr.LinetypeObjectId,
                    ColorDescription = DescribeColor(ltr.Color)
                };

                byName[ltr.Name] = info;
            }

            return new LayerStats { ByName = byName };
        }

        private static ObjectStats AnalyzeObjects(Database db, Transaction tr)
        {
            var countPerLayer = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var typesPerLayer = new Dictionary<string, Dictionary<string, int>>(StringComparer.OrdinalIgnoreCase);
            var layer0Suspicious = new List<string>();
            var nonByLayer = new List<string>();
            var unreadable = new List<string>();

            int total = 0;

            BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
            var spaces = new[]
            {
                (Name: "ModelSpace", Id: bt[BlockTableRecord.ModelSpace]),
                (Name: "PaperSpace", Id: bt[BlockTableRecord.PaperSpace])
            };

            foreach ((string spaceName, ObjectId btrId) in spaces)
            {
                BlockTableRecord btr = (BlockTableRecord)tr.GetObject(btrId, OpenMode.ForRead);

                foreach (ObjectId entId in btr)
                {
                    total++;
                    try
                    {
                        Entity ent = (Entity)tr.GetObject(entId, OpenMode.ForRead);
                        string layer = ent.Layer ?? "<NO_LAYER>";
                        string typeName = ent.GetType().Name;
                        string handle = ent.Handle.ToString();

                        Increment(countPerLayer, layer);
                        IncrementNested(typesPerLayer, layer, typeName);

                        if (string.Equals(layer, "0", StringComparison.OrdinalIgnoreCase) &&
                            !string.Equals(typeName, "BlockReference", StringComparison.Ordinal))
                        {
                            layer0Suspicious.Add($"{spaceName} | {typeName} | Handle={handle}");
                        }

                        if (!ent.Color.IsByLayer)
                        {
                            nonByLayer.Add($"{spaceName} | Layer={layer} | {typeName} | Color={DescribeColor(ent.Color)} | Handle={handle}");
                        }

                        string lineType = ent.Linetype ?? string.Empty;
                        if (!lineType.Equals("ByLayer", StringComparison.OrdinalIgnoreCase))
                        {
                            nonByLayer.Add($"{spaceName} | Layer={layer} | {typeName} | Linetype={lineType} | Handle={handle}");
                        }

                        if (ent.LineWeight != LineWeight.ByLayer)
                        {
                            nonByLayer.Add($"{spaceName} | Layer={layer} | {typeName} | Lineweight={ent.LineWeight} | Handle={handle}");
                        }
                    }
                    catch (System.Exception ex)
                    {
                        unreadable.Add($"{spaceName} | {ex.GetType().Name}: {ex.Message}");
                    }
                }
            }

            return new ObjectStats
            {
                TotalObjects = total,
                CountPerLayer = countPerLayer,
                TypesPerLayer = typesPerLayer,
                Layer0Suspicious = layer0Suspicious,
                NonByLayer = nonByLayer,
                Unreadable = unreadable
            };
        }

        private static string BuildReport(Document doc, LayerStats layers, ObjectStats objects)
        {
            var sb = new StringBuilder();
            string drawingPath = string.IsNullOrWhiteSpace(doc.Database.Filename) ? "<UNSAVED_DWG>" : doc.Database.Filename;

            sb.AppendLine("AUTOCAD - RAPORT WERYFIKACJI WARSTW I OBIEKTOW (REPORT-ONLY)");
            sb.AppendLine(new string('=', 72));
            sb.AppendLine($"Rysunek: {doc.Name}");
            sb.AppendLine($"Sciezka: {drawingPath}");
            sb.AppendLine($"Data analizy: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            sb.AppendLine();

            List<string> emptyLayers = layers.ByName.Keys
                .Where(name => !objects.CountPerLayer.ContainsKey(name))
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            int issues = objects.Layer0Suspicious.Count + objects.NonByLayer.Count + CountLayerIssues(layers.ByName.Values);

            sb.AppendLine("PODSUMOWANIE");
            sb.AppendLine(new string('-', 72));
            sb.AppendLine($"Liczba warstw: {layers.ByName.Count}");
            sb.AppendLine($"Liczba obiektow (ModelSpace+PaperSpace): {objects.TotalObjects}");
            sb.AppendLine($"Warstwy puste: {emptyLayers.Count}");
            sb.AppendLine($"Wykryte problemy (lacznie): {issues}");
            sb.AppendLine();

            sb.AppendLine("LISTA WARSTW I WLASCIWOSCI");
            sb.AppendLine(new string('-', 72));
            foreach (LayerInfo layer in layers.ByName.Values.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase))
            {
                int layerCount = objects.CountPerLayer.TryGetValue(layer.Name, out int c) ? c : 0;
                sb.AppendLine($"- {layer.Name} | Obiekty: {layerCount} | {DescribeLayer(layer)}");
            }
            sb.AppendLine();

            sb.AppendLine("WARSTWY PUSTE (BRAK OBIEKTOW)");
            sb.AppendLine(new string('-', 72));
            if (emptyLayers.Count == 0)
            {
                sb.AppendLine("Brak.");
            }
            else
            {
                foreach (string layerName in emptyLayers)
                {
                    if (EssentialLayers.Contains(layerName))
                    {
                        sb.AppendLine($"- {layerName} (systemowa) - NIE zaleca sie usuwac automatycznie.");
                    }
                    else
                    {
                        sb.AppendLine($"- {layerName} - kandydat do usuniecia, jesli nie jest wymagana przez standard/XREF.");
                    }
                }
            }
            sb.AppendLine();

            sb.AppendLine("OBIEKTY NA WARSTWIE 0 (POZA BLOCKREFERENCE)");
            sb.AppendLine(new string('-', 72));
            AppendPreview(sb, objects.Layer0Suspicious, 200);
            sb.AppendLine();

            sb.AppendLine("OBIEKTY NIE-BYLAYER (KOLOR/LINETYPE/LINEWEIGHT)");
            sb.AppendLine(new string('-', 72));
            AppendPreview(sb, objects.NonByLayer, 300);
            sb.AppendLine();

            sb.AppendLine("OBIEKTY PROBLEMATYCZNE (NIE ODCZYTANO)");
            sb.AppendLine(new string('-', 72));
            AppendPreview(sb, objects.Unreadable, 80);
            sb.AppendLine();

            sb.AppendLine("KONIEC RAPORTU");
            sb.AppendLine(new string('=', 72));
            return sb.ToString();
        }

        private static int CountLayerIssues(IEnumerable<LayerInfo> layers)
        {
            int issues = 0;
            foreach (LayerInfo li in layers)
            {
                if (li.Name.IndexOf(' ') >= 0)
                {
                    issues++;
                }

                if (li.Name.Equals("0", StringComparison.OrdinalIgnoreCase) && (li.IsFrozen || li.IsLocked || li.IsOff))
                {
                    issues++;
                }

                if (li.Name.Equals("Defpoints", StringComparison.OrdinalIgnoreCase) && li.IsPlottable)
                {
                    issues++;
                }
            }
            return issues;
        }

        private static string DescribeLayer(LayerInfo li)
        {
            return $"Color={li.ColorDescription}, Frozen={li.IsFrozen}, Locked={li.IsLocked}, Off={li.IsOff}, Plottable={li.IsPlottable}";
        }

        private static string DescribeColor(Autodesk.AutoCAD.Colors.Color color)
        {
            if (color == null)
            {
                return "<NULL>";
            }

            if (color.IsByLayer)
            {
                return "ByLayer";
            }

            if (color.IsByBlock)
            {
                return "ByBlock";
            }

            return color.ColorMethod == Autodesk.AutoCAD.Colors.ColorMethod.ByAci
                ? $"ACI:{color.ColorIndex}"
                : color.ColorValue.ToString();
        }

        private static string GetReportPath(string docName, string dbFilename)
        {
            string baseDir;
            string drawingName;

            if (!string.IsNullOrWhiteSpace(dbFilename) && File.Exists(dbFilename))
            {
                baseDir = Path.GetDirectoryName(dbFilename) ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                drawingName = Path.GetFileNameWithoutExtension(dbFilename);
            }
            else
            {
                baseDir = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                drawingName = Path.GetFileNameWithoutExtension(docName);
                if (string.IsNullOrWhiteSpace(drawingName))
                {
                    drawingName = "UNSAVED_DWG";
                }
            }

            string outputDir = Path.Combine(baseDir, OutputFolderName);
            Directory.CreateDirectory(outputDir);
            string ts = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            return Path.Combine(outputDir, $"{drawingName}__LayerObject_Audit__{ts}.txt");
        }

        private static void AppendPreview(StringBuilder sb, List<string> items, int max)
        {
            if (items.Count == 0)
            {
                sb.AppendLine("Brak.");
                return;
            }

            int take = Math.Min(items.Count, max);
            for (int i = 0; i < take; i++)
            {
                sb.AppendLine($"- {items[i]}");
            }

            if (items.Count > take)
            {
                sb.AppendLine($"... oraz {items.Count - take} kolejnych.");
            }
        }

        private static void Increment(Dictionary<string, int> dict, string key)
        {
            if (dict.TryGetValue(key, out int value))
            {
                dict[key] = value + 1;
            }
            else
            {
                dict[key] = 1;
            }
        }

        private static void IncrementNested(Dictionary<string, Dictionary<string, int>> dict, string key1, string key2)
        {
            if (!dict.TryGetValue(key1, out Dictionary<string, int>? nested))
            {
                nested = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                dict[key1] = nested;
            }

            if (nested.TryGetValue(key2, out int value))
            {
                nested[key2] = value + 1;
            }
            else
            {
                nested[key2] = 1;
            }
        }

        private sealed class LayerStats
        {
            public Dictionary<string, LayerInfo> ByName { get; set; } = new Dictionary<string, LayerInfo>(StringComparer.OrdinalIgnoreCase);
        }

        private sealed class LayerInfo
        {
            public string Name { get; set; } = string.Empty;
            public bool IsFrozen { get; set; }
            public bool IsLocked { get; set; }
            public bool IsOff { get; set; }
            public bool IsPlottable { get; set; }
            public ObjectId LinetypeObjectId { get; set; }
            public string ColorDescription { get; set; } = string.Empty;
        }

        private sealed class ObjectStats
        {
            public int TotalObjects { get; set; }
            public Dictionary<string, int> CountPerLayer { get; set; } = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            public Dictionary<string, Dictionary<string, int>> TypesPerLayer { get; set; } = new Dictionary<string, Dictionary<string, int>>(StringComparer.OrdinalIgnoreCase);
            public List<string> Layer0Suspicious { get; set; } = new List<string>();
            public List<string> NonByLayer { get; set; } = new List<string>();
            public List<string> Unreadable { get; set; } = new List<string>();
        }
    }
}
