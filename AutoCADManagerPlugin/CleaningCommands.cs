using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Runtime;

namespace AutoCADCleanerPlugin
{
    public class CleaningCommands
    {
        private const string OutputFolderName = "FromPluginAutoCad";

        private static readonly HashSet<string> DefaultProtectedLayers = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "0",
            "Defpoints"
        };

        [CommandMethod("HC_CLEAN_PLAN")]
        public void BuildCleaningPlan()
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

            CleanPlan plan;

            using (doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                PlanStats stats = CollectPlanStats(db, tr);

                plan = new CleanPlan
                {
                    SchemaVersion = 1,
                    CreatedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                    DrawingPath = string.IsNullOrWhiteSpace(db.Filename) ? "<UNSAVED_DWG>" : db.Filename,
                    ProtectedLayers = DefaultProtectedLayers.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList(),
                    TotalEntities = stats.TotalEntities,
                    Operations = new List<PlanOperation>
                    {
                        new PlanOperation
                        {
                            Type = "NormalizeByLayer",
                            Enabled = true,
                            Candidates = stats.NormalizeCandidates,
                            Notes = "Ustawia Color/Linetype/Lineweight na ByLayer."
                        },
                        new PlanOperation
                        {
                            Type = "PurgeEmptyLayers",
                            Enabled = true,
                            Candidates = stats.EmptyDeletableLayers.Count,
                            Notes = "Usuwa puste warstwy z wykluczeniem warstw chronionych.",
                            LayerNames = stats.EmptyDeletableLayers
                        }
                    }
                };

                tr.Commit();
            }

            string planPath = GetPlanPath(doc.Name, db.Filename);
            WriteJson(planPath, plan);

            ed.WriteMessage($"\n[HC] Plan zapisany: {planPath}");
            ed.WriteMessage($"\n[HC] NormalizeByLayer: {plan.Operations[0].Candidates}, PurgeEmptyLayers: {plan.Operations[1].Candidates}");
            ed.WriteMessage($"\n[HC] Podsumowanie planu: encje={plan.TotalEntities}, warstwy chronione={plan.ProtectedLayers.Count}");
        }
        [CommandMethod("HC_CLEAN_APPLY")]
        public void ApplyCleaningPlan()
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

            if (!EnsureSavedDrawing(ed, db))
            {
                return;
            }

            string backupPath = CreateBackup(db.Filename);
            ApplyResult result;

            using (doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                result = new ApplyResult();
                result.OperationMode = "Combined";
                ApplyNormalizeByLayer(db, tr, result);
                PlanStats stats = CollectPlanStats(db, tr);
                ApplyPurgeLayers(db, tr, stats.EmptyDeletableLayers, DefaultProtectedLayers.ToList(), result);
                tr.Commit();
            }

            result.AppliedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            result.DrawingPath = db.Filename;
            result.PlanPath = GetPlanPath(doc.Name, db.Filename);
            result.BackupPath = backupPath;

            string resultPath = GetApplyResultPath(doc.Name, db.Filename);
            WriteJson(resultPath, result);

            ed.WriteMessage($"\n[HC] Apply (combined) zakonczony. Backup: {backupPath}");
            ed.WriteMessage($"\n[HC] Zmieniono ByLayer: {result.NormalizeByLayerChanged}, pominieto: {result.NormalizeByLayerSkipped}");
            ed.WriteMessage($"\n[HC] Usuniete puste warstwy: {result.PurgedLayers.Count}");
            ed.WriteMessage($"\n[HC] Raport apply: {resultPath}");
            ed.WriteMessage($"\n[HC] Podsumowanie apply: tryb={result.OperationMode}, purge skipped={result.PurgeSkipped.Count}");
        }

        [CommandMethod("HC_CLEAN_APPLY_BYLAYER")]
        public void ApplyByLayerOnly()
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

            if (!EnsureSavedDrawing(ed, db))
            {
                return;
            }

            if (!ConfirmAction(ed,
                "Wykonac tylko ByLayer?",
                "Operacja zmieni rysunek: ustawi Color/Linetype/Lineweight na ByLayer. Przed wykonaniem powstanie backup DWG."))
            {
                ed.WriteMessage("\n[HC] Anulowano.");
                return;
            }

            string backupPath = CreateBackup(db.Filename);
            ApplyResult result;

            using (doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                result = new ApplyResult { OperationMode = "ByLayerOnly" };
                ApplyNormalizeByLayer(db, tr, result);
                tr.Commit();
            }

            result.AppliedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            result.DrawingPath = db.Filename;
            result.PlanPath = string.Empty;
            result.BackupPath = backupPath;

            string resultPath = GetApplyResultPath(doc.Name, db.Filename);
            WriteJson(resultPath, result);

            ed.WriteMessage($"\n[HC] Apply ByLayer zakonczony. Backup: {backupPath}");
            ed.WriteMessage($"\n[HC] Zmieniono ByLayer: {result.NormalizeByLayerChanged}, pominieto: {result.NormalizeByLayerSkipped}");
            ed.WriteMessage($"\n[HC] Raport apply: {resultPath}");
            ed.WriteMessage($"\n[HC] Podsumowanie apply: tryb={result.OperationMode}");
        }

        [CommandMethod("HC_CLEAN_APPLY_PURGEEMPTY")]
        public void ApplyPurgeEmptyLayersOnly()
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

            if (!EnsureSavedDrawing(ed, db))
            {
                return;
            }

            if (!ConfirmAction(ed,
                "Usunac puste warstwy?",
                "Operacja zmieni rysunek: sprobuje usunac puste warstwy (z ochrona warstw systemowych). Przed wykonaniem powstanie backup DWG."))
            {
                ed.WriteMessage("\n[HC] Anulowano.");
                return;
            }

            string backupPath = CreateBackup(db.Filename);
            ApplyResult result;

            using (doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                result = new ApplyResult { OperationMode = "PurgeEmptyOnly" };
                PlanStats stats = CollectPlanStats(db, tr);
                ApplyPurgeLayers(db, tr, stats.EmptyDeletableLayers, DefaultProtectedLayers.ToList(), result);
                tr.Commit();
            }

            result.AppliedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            result.DrawingPath = db.Filename;
            result.PlanPath = string.Empty;
            result.BackupPath = backupPath;

            string resultPath = GetApplyResultPath(doc.Name, db.Filename);
            WriteJson(resultPath, result);

            ed.WriteMessage($"\n[HC] Apply PurgeEmpty zakonczony. Backup: {backupPath}");
            ed.WriteMessage($"\n[HC] Usuniete puste warstwy: {result.PurgedLayers.Count}");
            ed.WriteMessage($"\n[HC] Raport apply: {resultPath}");
            ed.WriteMessage($"\n[HC] Podsumowanie apply: tryb={result.OperationMode}, purge skipped={result.PurgeSkipped.Count}");
        }

        [CommandMethod("HC_CLEAN_VERIFY")]
        public void VerifyCleaningState()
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

            PlanStats stats;
            using (doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                stats = CollectPlanStats(db, tr);
                tr.Commit();
            }

            string verifyPath = GetVerifyPath(doc.Name, db.Filename);
            string text = string.Join(Environment.NewLine, new[]
            {
                "HC CLEAN VERIFY",
                new string('=', 60),
                $"Data: {DateTime.Now:yyyy-MM-dd HH:mm:ss}",
                $"Rysunek: {(string.IsNullOrWhiteSpace(db.Filename) ? "<UNSAVED_DWG>" : db.Filename)}",
                $"Obiekty lacznie: {stats.TotalEntities}",
                $"Obiekty nie-ByLayer (kandydaci): {stats.NormalizeCandidates}",
                $"Puste warstwy usuwalne: {stats.EmptyDeletableLayers.Count}",
                "",
                "Top pustych warstw (max 50):",
                stats.EmptyDeletableLayers.Count == 0 ? "Brak" : string.Join(Environment.NewLine, stats.EmptyDeletableLayers.Take(50).Select(x => "- " + x))
            });

            File.WriteAllText(verifyPath, text);
            ed.WriteMessage($"\n[HC] Verify zapisany: {verifyPath}");
            ed.WriteMessage($"\n[HC] Podsumowanie verify: encje={stats.TotalEntities}, nie-ByLayer={stats.NormalizeCandidates}, puste warstwy={stats.EmptyDeletableLayers.Count}");
        }

        private static PlanStats CollectPlanStats(Database db, Transaction tr)
        {
            Dictionary<string, int> countPerLayer = CountEntitiesPerLayerAcrossAllBlocks(db, tr);
            int normalizeCandidates = 0;
            int totalEntities = countPerLayer.Values.Sum();

            BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
            foreach (ObjectId btrId in bt)
            {
                BlockTableRecord btr = (BlockTableRecord)tr.GetObject(btrId, OpenMode.ForRead);
                foreach (ObjectId entId in btr)
                {
                    Entity? ent = tr.GetObject(entId, OpenMode.ForRead) as Entity;
                    if (ent == null)
                    {
                        continue;
                    }

                    bool notByColor = !ent.Color.IsByLayer;
                    bool notByLinetype = !(ent.Linetype ?? string.Empty).Equals("ByLayer", StringComparison.OrdinalIgnoreCase);
                    bool notByLineweight = ent.LineWeight != LineWeight.ByLayer;
                    if (notByColor || notByLinetype || notByLineweight)
                    {
                        normalizeCandidates++;
                    }
                }
            }

            LayerTable lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
            List<string> emptyDeletable = new List<string>();
            foreach (ObjectId layerId in lt)
            {
                LayerTableRecord ltr = (LayerTableRecord)tr.GetObject(layerId, OpenMode.ForRead);
                if (DefaultProtectedLayers.Contains(ltr.Name) || ltr.IsDependent)
                {
                    continue;
                }

                if (!countPerLayer.ContainsKey(ltr.Name))
                {
                    emptyDeletable.Add(ltr.Name);
                }
            }

            emptyDeletable.Sort(StringComparer.OrdinalIgnoreCase);

            return new PlanStats
            {
                TotalEntities = totalEntities,
                NormalizeCandidates = normalizeCandidates,
                EmptyDeletableLayers = emptyDeletable
            };
        }

        private static ApplyResult ExecutePlan(Database db, Transaction tr, CleanPlan plan)
        {
            var result = new ApplyResult();

            PlanOperation? normalizeOp = plan.Operations.FirstOrDefault(x => x.Enabled && x.Type.Equals("NormalizeByLayer", StringComparison.OrdinalIgnoreCase));
            if (normalizeOp != null)
            {
                ApplyNormalizeByLayer(db, tr, result);
            }

            PlanOperation? purgeOp = plan.Operations.FirstOrDefault(x => x.Enabled && x.Type.Equals("PurgeEmptyLayers", StringComparison.OrdinalIgnoreCase));
            if (purgeOp != null)
            {
                ApplyPurgeLayers(db, tr, purgeOp.LayerNames ?? new List<string>(), plan.ProtectedLayers ?? new List<string>(), result);
            }

            return result;
        }

        private static void ApplyNormalizeByLayer(Database db, Transaction tr, ApplyResult result)
        {
            BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
            ObjectId[] spaces =
            {
                bt[BlockTableRecord.ModelSpace],
                bt[BlockTableRecord.PaperSpace]
            };

            foreach (ObjectId spaceId in spaces)
            {
                BlockTableRecord btr = (BlockTableRecord)tr.GetObject(spaceId, OpenMode.ForRead);
                foreach (ObjectId entId in btr)
                {
                    Entity? ent = tr.GetObject(entId, OpenMode.ForRead) as Entity;
                    if (ent == null)
                    {
                        continue;
                    }

                    bool needsColor = !ent.Color.IsByLayer;
                    bool needsLinetype = !(ent.Linetype ?? string.Empty).Equals("ByLayer", StringComparison.OrdinalIgnoreCase);
                    bool needsWeight = ent.LineWeight != LineWeight.ByLayer;
                    if (!needsColor && !needsLinetype && !needsWeight)
                    {
                        continue;
                    }

                    try
                    {
                        ent.UpgradeOpen();
                        if (needsColor)
                        {
                            ent.Color = Color.FromColorIndex(ColorMethod.ByLayer, 256);
                        }
                        if (needsLinetype)
                        {
                            ent.Linetype = "ByLayer";
                        }
                        if (needsWeight)
                        {
                            ent.LineWeight = LineWeight.ByLayer;
                        }
                        result.NormalizeByLayerChanged++;
                    }
                    catch
                    {
                        result.NormalizeByLayerSkipped++;
                    }
                }
            }
        }

        private static void ApplyPurgeLayers(Database db, Transaction tr, List<string> candidateLayers, List<string> protectedLayers, ApplyResult result)
        {
            var protectedSet = new HashSet<string>(protectedLayers ?? new List<string>(), StringComparer.OrdinalIgnoreCase);
            LayerTable lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);

            foreach (string layerName in candidateLayers)
            {
                if (string.IsNullOrWhiteSpace(layerName) || protectedSet.Contains(layerName))
                {
                    continue;
                }

                if (!lt.Has(layerName))
                {
                    continue;
                }

                ObjectId layerId = lt[layerName];
                if (layerId == db.Clayer)
                {
                    result.PurgeSkipped.Add(layerName + " (current layer)");
                    continue;
                }

                try
                {
                    LayerTableRecord ltr = (LayerTableRecord)tr.GetObject(layerId, OpenMode.ForRead);
                    if (ltr.IsDependent)
                    {
                        result.PurgeSkipped.Add(layerName + " (dependent)");
                        continue;
                    }

                    if (!CanPurgeLayer(db, layerId))
                    {
                        result.PurgeSkipped.Add(layerName + " (in use)");
                        continue;
                    }

                    ltr.UpgradeOpen();
                    ltr.Erase(true);
                    result.PurgedLayers.Add(layerName);
                }
                catch
                {
                    result.PurgeSkipped.Add(layerName + " (cannot erase)");
                }
            }
        }

        private static bool CanPurgeLayer(Database db, ObjectId layerId)
        {
            var ids = new ObjectIdCollection { layerId };
            db.Purge(ids);
            return ids.Count > 0;
        }

        private static Dictionary<string, int> CountEntitiesPerLayerAcrossAllBlocks(Database db, Transaction tr)
        {
            var countPerLayer = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);

            foreach (ObjectId btrId in bt)
            {
                BlockTableRecord btr = (BlockTableRecord)tr.GetObject(btrId, OpenMode.ForRead);
                foreach (ObjectId entId in btr)
                {
                    Entity? ent = tr.GetObject(entId, OpenMode.ForRead) as Entity;
                    if (ent == null)
                    {
                        continue;
                    }

                    string layer = ent.Layer ?? "<NO_LAYER>";
                    if (countPerLayer.TryGetValue(layer, out int cnt))
                    {
                        countPerLayer[layer] = cnt + 1;
                    }
                    else
                    {
                        countPerLayer[layer] = 1;
                    }
                }
            }

            return countPerLayer;
        }

        private static bool EnsureSavedDrawing(Editor ed, Database db)
        {
            if (string.IsNullOrWhiteSpace(db.Filename) || !File.Exists(db.Filename))
            {
                ed.WriteMessage("\n[HC] Przed apply zapisz rysunek do pliku DWG.");
                return false;
            }

            return true;
        }

        private static string GetPlanPath(string docName, string dbFilename)
        {
            string dir = ResolveOutputDir(dbFilename);
            string drawingName = ResolveDrawingName(docName, dbFilename);
            return Path.Combine(dir, drawingName + "__HC_CleanPlan.json");
        }

        private static string GetApplyResultPath(string docName, string dbFilename)
        {
            string dir = ResolveOutputDir(dbFilename);
            string drawingName = ResolveDrawingName(docName, dbFilename);
            string ts = DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
            return Path.Combine(dir, drawingName + "__HC_CleanApply__" + ts + ".json");
        }

        private static string GetVerifyPath(string docName, string dbFilename)
        {
            string dir = ResolveOutputDir(dbFilename);
            string drawingName = ResolveDrawingName(docName, dbFilename);
            string ts = DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
            return Path.Combine(dir, drawingName + "__HC_CleanVerify__" + ts + ".txt");
        }

        private static string ResolveOutputDir(string dbFilename)
        {
            string baseDir;

            if (!string.IsNullOrWhiteSpace(dbFilename) && File.Exists(dbFilename))
            {
                string? d = Path.GetDirectoryName(dbFilename);
                if (!string.IsNullOrWhiteSpace(d))
                {
                    baseDir = d;
                    string outputDir = Path.Combine(baseDir, OutputFolderName);
                    Directory.CreateDirectory(outputDir);
                    return outputDir;
                }
            }

            baseDir = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string fallbackOutputDir = Path.Combine(baseDir, OutputFolderName);
            Directory.CreateDirectory(fallbackOutputDir);
            return fallbackOutputDir;
        }

        private static string ResolveDrawingName(string docName, string dbFilename)
        {
            if (!string.IsNullOrWhiteSpace(dbFilename) && File.Exists(dbFilename))
            {
                return Path.GetFileNameWithoutExtension(dbFilename);
            }

            string name = Path.GetFileNameWithoutExtension(docName);
            return string.IsNullOrWhiteSpace(name) ? "UNSAVED_DWG" : name;
        }

        private static string CreateBackup(string dwgPath)
        {
            string dir = Path.GetDirectoryName(dwgPath) ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string name = Path.GetFileNameWithoutExtension(dwgPath);
            string ext = Path.GetExtension(dwgPath);
            string ts = DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
            string backupPath = Path.Combine(dir, name + "__HC_BACKUP__" + ts + ext);
            File.Copy(dwgPath, backupPath, overwrite: false);
            return backupPath;
        }

        private static void WriteJson<T>(string path, T data)
        {
            var opts = new JsonSerializerOptions { WriteIndented = true };
            string json = JsonSerializer.Serialize(data, opts);
            File.WriteAllText(path, json);
        }

        private static T? ReadJson<T>(string path)
        {
            try
            {
                string json = File.ReadAllText(path);
                return JsonSerializer.Deserialize<T>(json);
            }
            catch
            {
                return default;
            }
        }

        private static bool ConfirmAction(Editor ed, string title, string details)
        {
            PromptKeywordOptions pko = new PromptKeywordOptions($"\n{title}\n{details}\nKontynuowac? [Yes/No]", "Yes No")
            {
                AllowNone = false
            };
            PromptResult pr = ed.GetKeywords(pko);
            return pr.Status == PromptStatus.OK && string.Equals(pr.StringResult, "Yes", StringComparison.OrdinalIgnoreCase);
        }

        private sealed class PlanStats
        {
            public int TotalEntities { get; set; }
            public int NormalizeCandidates { get; set; }
            public List<string> EmptyDeletableLayers { get; set; } = new List<string>();
        }

        private sealed class CleanPlan
        {
            public int SchemaVersion { get; set; }
            public string CreatedAt { get; set; } = string.Empty;
            public string DrawingPath { get; set; } = string.Empty;
            public int TotalEntities { get; set; }
            public List<string> ProtectedLayers { get; set; } = new List<string>();
            public List<PlanOperation> Operations { get; set; } = new List<PlanOperation>();
        }

        private sealed class PlanOperation
        {
            public string Type { get; set; } = string.Empty;
            public bool Enabled { get; set; }
            public int Candidates { get; set; }
            public string Notes { get; set; } = string.Empty;
            public List<string>? LayerNames { get; set; }
        }

        private sealed class ApplyResult
        {
            public string OperationMode { get; set; } = string.Empty;
            public string AppliedAt { get; set; } = string.Empty;
            public string DrawingPath { get; set; } = string.Empty;
            public string PlanPath { get; set; } = string.Empty;
            public string BackupPath { get; set; } = string.Empty;
            public int NormalizeByLayerChanged { get; set; }
            public int NormalizeByLayerSkipped { get; set; }
            public List<string> PurgedLayers { get; set; } = new List<string>();
            public List<string> PurgeSkipped { get; set; } = new List<string>();
        }
    }
}
