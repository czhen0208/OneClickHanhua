using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

sealed class RecentProjectItem
{
    public string TargetPath { get; set; }
    public string Name { get; set; }
    public string Kind { get; set; } // "Unity", "RPG/通用", "Ren'Py", "文本/字幕"
    public int Total { get; set; }
    public int Done { get; set; }
    public int Review { get; set; }
    public string UpdatedAt { get; set; }

    public int Remaining { get { return Math.Max(0, Total - Done); } }
    public int Percent { get { return Total > 0 ? Math.Min(100, (int)(Done * 100L / Total)) : 0; } }
}

static class RecentHistoryStore
{
    public static string StorePath(string overrideDir = null)
    {
        string dir = !string.IsNullOrWhiteSpace(overrideDir)
            ? overrideDir
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CodexHanhua");
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, "recent_projects_v10.json");
    }

    public static List<RecentProjectItem> Load(string overrideDir = null)
    {
        try
        {
            string p = StorePath(overrideDir);
            if (!File.Exists(p)) return new List<RecentProjectItem>();
            var ser = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            var items = ser.Deserialize<List<RecentProjectItem>>(File.ReadAllText(p, Encoding.UTF8));
            return items ?? new List<RecentProjectItem>();
        }
        catch { return new List<RecentProjectItem>(); }
    }

    public static void Save(List<RecentProjectItem> items, string overrideDir = null)
    {
        try
        {
            string p = StorePath(overrideDir);
            var ser = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            string tmp = p + ".tmp";
            File.WriteAllText(tmp, ser.Serialize(items.Take(30).ToList()), new UTF8Encoding(false));
            if (File.Exists(p)) File.Replace(tmp, p, null); else File.Move(tmp, p);
        }
        catch { }
    }

    public static List<RecentProjectItem> Record(string targetPath, string name, string kind, int total, int done, int review, string overrideDir = null)
    {
        if (string.IsNullOrWhiteSpace(targetPath)) return Load(overrideDir);
        var list = Load(overrideDir);
        string full = Path.GetFullPath(targetPath);
        list.RemoveAll(x => string.Equals(x.TargetPath, full, StringComparison.OrdinalIgnoreCase));
        list.Insert(0, new RecentProjectItem
        {
            TargetPath = full,
            Name = string.IsNullOrWhiteSpace(name) ? Path.GetFileName(full) : name,
            Kind = string.IsNullOrWhiteSpace(kind) ? "项目" : kind,
            Total = Math.Max(0, total),
            Done = Math.Max(0, done),
            Review = Math.Max(0, review),
            UpdatedAt = DateTime.Now.ToString("MM-dd HH:mm")
        });
        if (list.Count > 40) list = list.Take(40).ToList();
        Save(list, overrideDir);
        return list;
    }

    public static List<RecentProjectItem> RefreshAndDiscover(string overrideDir = null)
    {
        var list = Load(overrideDir);
        bool changed = false;

        // 1. Sync each known entry with live on-disk checkpoint/log so progress is always fresh on startup
        for (int i = 0; i < list.Count; i++)
        {
            var item = list[i];
            if (item == null || string.IsNullOrWhiteSpace(item.TargetPath)) continue;
            if (Directory.Exists(item.TargetPath))
            {
                var fresh = TryReadProjectFromDir(item.TargetPath);
                if (fresh != null)
                {
                    if (fresh.Total > 0 && (item.Total == 0 || fresh.Total != item.Total || fresh.Done != item.Done || fresh.Review != item.Review))
                    {
                        item.Total = fresh.Total;
                        item.Done = fresh.Done;
                        item.Review = fresh.Review;
                        if (!string.IsNullOrWhiteSpace(fresh.UpdatedAt)) item.UpdatedAt = fresh.UpdatedAt;
                        changed = true;
                    }
                    else if (item.Total == 0 && fresh.Done > 0)
                    {
                        item.Done = fresh.Done;
                        if (!string.IsNullOrWhiteSpace(fresh.UpdatedAt)) item.UpdatedAt = fresh.UpdatedAt;
                        changed = true;
                    }
                }
            }
        }

        // 2. Auto-discover sibling translated games in parent directories of known projects (fast, depth <= 2)
        var parents = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in list)
        {
            if (item == null || string.IsNullOrWhiteSpace(item.TargetPath)) continue;
            try
            {
                string parent = Path.GetDirectoryName(item.TargetPath.TrimEnd('\\', '/'));
                if (!string.IsNullOrWhiteSpace(parent) && Directory.Exists(parent) && parent.Length > 3)
                    parents.Add(parent);
                string grand = !string.IsNullOrWhiteSpace(parent) ? Path.GetDirectoryName(parent) : null;
                if (!string.IsNullOrWhiteSpace(grand) && Directory.Exists(grand) && grand.Length > 3)
                    parents.Add(grand);
            }
            catch { }
        }
        var known = new HashSet<string>(list.Where(x => x != null && !string.IsNullOrWhiteSpace(x.TargetPath)).Select(x => Path.GetFullPath(x.TargetPath)), StringComparer.OrdinalIgnoreCase);
        foreach (string parent in parents)
        {
            var discovered = FindTranslatedDirs(parent, 2);
            foreach (var d in discovered)
            {
                string full = Path.GetFullPath(d.TargetPath);
                if (!known.Contains(full))
                {
                    known.Add(full);
                    list.Add(d);
                    changed = true;
                }
            }
        }

        list = SortPriority(list);
        if (changed) Save(list, overrideDir);
        return list;
    }

    public static int ScanFolderForTranslatedProjects(string rootFolder, string overrideDir = null)
    {
        if (string.IsNullOrWhiteSpace(rootFolder) || !Directory.Exists(rootFolder)) return 0;
        var found = FindTranslatedDirs(rootFolder, 3);
        if (found.Count == 0) return 0;
        var list = Load(overrideDir);
        int addedOrUpdated = 0;
        foreach (var item in found)
        {
            string full = Path.GetFullPath(item.TargetPath);
            int idx = list.FindIndex(x => string.Equals(x.TargetPath, full, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0)
            {
                if (item.Total > 0 || item.Done > list[idx].Done)
                {
                    list[idx].Total = Math.Max(list[idx].Total, item.Total);
                    list[idx].Done = Math.Max(list[idx].Done, item.Done);
                    list[idx].Review = item.Review;
                    if (!string.IsNullOrWhiteSpace(item.UpdatedAt)) list[idx].UpdatedAt = item.UpdatedAt;
                    addedOrUpdated++;
                }
            }
            else
            {
                list.Add(item);
                addedOrUpdated++;
            }
        }
        list = SortPriority(list);
        Save(list, overrideDir);
        return addedOrUpdated;
    }

    public static List<RecentProjectItem> SortPriority(List<RecentProjectItem> list)
    {
        return list
            .Where(x => x != null && !string.IsNullOrWhiteSpace(x.TargetPath))
            .OrderByDescending(x => x.Remaining > 0 ? 2 : (x.Review > 0 ? 1 : 0))
            .ThenByDescending(x => x.UpdatedAt ?? "")
            .Take(40)
            .ToList();
    }

    static List<RecentProjectItem> FindTranslatedDirs(string rootFolder, int maxDepth)
    {
        var results = new List<RecentProjectItem>();
        var queue = new Queue<Tuple<string, int>>();
        queue.Enqueue(Tuple.Create(rootFolder, 0));
        int visited = 0;
        while (queue.Count > 0 && visited < 400)
        {
            var cur = queue.Dequeue();
            string dir = cur.Item1;
            int depth = cur.Item2;
            visited++;

            var item = TryReadProjectFromDir(dir);
            if (item != null)
            {
                results.Add(item);
                continue; // Found a game root; no need to descend into its internal subfolders
            }
            if (depth >= maxDepth) continue;
            try
            {
                foreach (string sub in Directory.GetDirectories(dir))
                {
                    string name = Path.GetFileName(sub);
                    if (string.IsNullOrEmpty(name)) continue;
                    if (name.Equals("BepInEx", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("MonoBleedingEdge", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("Plugins", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("node_modules", StringComparison.OrdinalIgnoreCase) ||
                        name.StartsWith(".") ||
                        name.EndsWith("_Data", StringComparison.OrdinalIgnoreCase)) continue;
                    queue.Enqueue(Tuple.Create(sub, depth + 1));
                }
            }
            catch { }
        }
        return results;
    }

    public static RecentProjectItem TryReadProjectFromDir(string dir)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return null;
            bool isUnity = Unity10.Is(dir);
            string unityCp = Nani.CheckpointPath(dir);
            string unityLog = Nani.ProgressLogPath(dir);
            string naniDict = Nani.Target(dir);
            string autoGen = Path.Combine(Path.GetDirectoryName(naniDict), "_AutoGeneratedTranslations.txt");
            string genCp = Path.Combine(dir, ".hanhua10_checkpoint.json");
            string genLog = Path.Combine(dir, ".hanhua10_progress.log");
            string legacyDict = Path.Combine(dir, "hanhua_dict.txt");

            bool hasUnityFiles = File.Exists(unityCp) || File.Exists(unityLog) || File.Exists(naniDict) || File.Exists(autoGen);
            bool hasGenFiles = File.Exists(genCp) || File.Exists(genLog) || File.Exists(legacyDict);
            if (!hasUnityFiles && !hasGenFiles) return null;

            bool useUnityLayout = hasUnityFiles || isUnity;
            string cpPath = useUnityLayout ? unityCp : genCp;
            string logPath = useUnityLayout ? unityLog : genLog;

            int total = 0, done = 0, review = 0;
            DateTime latest = DateTime.MinValue;
            if (File.Exists(cpPath))
            {
                latest = File.GetLastWriteTime(cpPath);
                var cp = ResumeJournal.LoadCheckpoint(dir, useUnityLayout);
                if (cp != null)
                {
                    total = Math.Max(0, cp.TotalUnique);
                    done = Math.Max(0, cp.TranslatedCount);
                    review = Math.Max(0, cp.ReviewFlagCount);
                }
            }
            if (File.Exists(logPath))
            {
                var wt = File.GetLastWriteTime(logPath);
                if (wt > latest) latest = wt;
                if (done == 0)
                {
                    var d = new Dictionary<string, string>(StringComparer.Ordinal);
                    var r = new Dictionary<string, string>(StringComparer.Ordinal);
                    ResumeJournal.ReplayInto(dir, useUnityLayout, d, r);
                    done = d.Count;
                    review = r.Count;
                }
            }
            if (done == 0 && File.Exists(naniDict))
            {
                var wt = File.GetLastWriteTime(naniDict);
                if (wt > latest) latest = wt;
                try { done = File.ReadLines(naniDict, Encoding.UTF8).Count(l => l.Contains("=")); } catch { }
            }
            if (total > 0 && done > total) done = total;

            string full = Path.GetFullPath(dir);
            string kind = useUnityLayout ? "Unity" : (Directory.Exists(Path.Combine(dir, "game")) ? "Ren'Py" : "RPG/通用");
            return new RecentProjectItem
            {
                TargetPath = full,
                Name = Path.GetFileName(full.TrimEnd('\\', '/')),
                Kind = kind,
                Total = total,
                Done = done,
                Review = review,
                UpdatedAt = latest > DateTime.MinValue ? latest.ToString("MM-dd HH:mm") : DateTime.Now.ToString("MM-dd HH:mm")
            };
        }
        catch { return null; }
    }
}

static class DocTranslator
{
    static readonly Regex ReSrtIndex = new Regex(@"^\s*\d+\s*$", RegexOptions.Compiled);
    static readonly Regex ReSrtTime = new Regex(@"^\s*\d{2}:\d{2}:\d{2}[,\.]\d{3}\s*-->\s*\d{2}:\d{2}:\d{2}[,\.]\d{3}", RegexOptions.Compiled);

    public static bool IsSupportedDocExt(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return false;
        string ext = Path.GetExtension(path).ToLowerInvariant();
        return ext == ".txt" || ext == ".md" || ext == ".srt" || ext == ".ass";
    }

    // Distinguish raw novel/subtitle/markdown files from bilingual translation dictionaries (key=val or TSV)
    public static bool IsRawDocumentFile(string path)
    {
        if (!IsSupportedDocExt(path)) return false;
        string ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext == ".srt" || ext == ".ass" || ext == ".md") return true;

        // For .txt: inspect first 40 non-empty lines to see if it's a bilingual dictionary (key=val or tab-separated)
        try
        {
            int checkedLines = 0, dictLike = 0;
            foreach (string raw in File.ReadLines(path, Encoding.UTF8))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#") || line.StartsWith("//")) continue;
                checkedLines++;
                if (line.Contains("\t"))
                {
                    var parts = line.Split('\t');
                    if (parts.Length >= 2 && !string.IsNullOrWhiteSpace(parts[0]) && !string.IsNullOrWhiteSpace(parts[1])) dictLike++;
                }
                else
                {
                    string k, v;
                    if (XUnityCodec.TrySplitPair(line, out k, out v) && !string.IsNullOrWhiteSpace(v) && k != v) dictLike++;
                }
                if (checkedLines >= 40) break;
            }
            if (checkedLines == 0) return false;
            return (double)dictLike / checkedLines < 0.35;
        }
        catch { return false; }
    }

    static Encoding DetectEncoding(string path)
    {
        try
        {
            byte[] buf = new byte[4096];
            int n;
            using (var fs = File.OpenRead(path)) n = fs.Read(buf, 0, buf.Length);
            if (n >= 3 && buf[0] == 0xEF && buf[1] == 0xBB && buf[2] == 0xBF) return new UTF8Encoding(true);
            if (n >= 2 && buf[0] == 0xFF && buf[1] == 0xFE) return Encoding.Unicode;
            if (n >= 2 && buf[0] == 0xFE && buf[1] == 0xFF) return Encoding.BigEndianUnicode;
            try { new UTF8Encoding(false, true).GetString(buf, 0, n); return new UTF8Encoding(false); }
            catch { return Encoding.GetEncoding(932); }
        }
        catch { return Encoding.UTF8; }
    }

    public static string OutputPathFor(string sourceFile)
    {
        string dir = Path.GetDirectoryName(sourceFile);
        string name = Path.GetFileNameWithoutExtension(sourceFile);
        string ext = Path.GetExtension(sourceFile);
        return Path.Combine(dir, name + "_中文" + ext);
    }

    public static List<TextEntry> ScanDocument(string filePath, Dictionary<string, string> dict)
    {
        var list = new List<TextEntry>();
        var byOriginal = new Dictionary<string, TextEntry>(StringComparer.Ordinal);
        if (!File.Exists(filePath)) return list;

        Encoding enc = DetectEncoding(filePath);
        string[] lines = File.ReadAllLines(filePath, enc);
        string ext = Path.GetExtension(filePath).ToLowerInvariant();
        string fileName = Path.GetFileName(filePath);

        var extracted = new List<Tuple<int, string>>();
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];
            if (string.IsNullOrWhiteSpace(line)) continue;

            if (ext == ".srt")
            {
                if (ReSrtIndex.IsMatch(line) || ReSrtTime.IsMatch(line)) continue;
                string text = line.Trim();
                if (ProjectScanner.ShouldTranslateText(text)) extracted.Add(Tuple.Create(i + 1, text));
            }
            else if (ext == ".ass")
            {
                if (!line.StartsWith("Dialogue:", StringComparison.OrdinalIgnoreCase)) continue;
                int textStart = FindAssTextStart(line);
                if (textStart < 0 || textStart >= line.Length) continue;
                string text = line.Substring(textStart).Trim();
                if (ProjectScanner.ShouldTranslateText(text)) extracted.Add(Tuple.Create(i + 1, text));
            }
            else
            {
                string trimmed = line.Trim();
                if (ext == ".md" && (trimmed.StartsWith("```") || trimmed.StartsWith("---") || trimmed.StartsWith("<!--"))) continue;
                if (ProjectScanner.ShouldTranslateText(trimmed)) extracted.Add(Tuple.Create(i + 1, trimmed));
            }
        }

        for (int i = 0; i < extracted.Count; i++)
        {
            int lineNo = extracted[i].Item1;
            string orig = extracted[i].Item2;
            string loc = "L" + lineNo;
            TextEntry existing;
            if (byOriginal.TryGetValue(orig, out existing))
            {
                existing.OccurrenceCount++;
                if (existing.OccurrenceCount <= 6) existing.AllLocations += "; " + loc;
                continue;
            }
            string prev = i > 0 ? Compact(extracted[i - 1].Item2) : "";
            string next = i + 1 < extracted.Count ? Compact(extracted[i + 1].Item2) : "";
            string ctx = (prev != "" && next != "") ? ("上:" + prev + " | 下:" + next) : (prev != "" ? "上:" + prev : (next != "" ? "下:" + next : ""));
            string tr = null;
            if (dict != null) dict.TryGetValue(orig, out tr);
            var entry = new TextEntry
            {
                Status = string.IsNullOrWhiteSpace(tr) ? "待译" : "已译",
                File = fileName,
                Path = loc,
                Original = orig,
                Translation = tr,
                Kind = "doc-" + ext.TrimStart('.'),
                Context = ctx,
                OccurrenceCount = 1,
                AllLocations = loc
            };
            byOriginal[orig] = entry;
            list.Add(entry);
        }
        return list;
    }

    public static string WriteTranslatedDocument(string filePath, Dictionary<string, string> dict, out int replaced)
    {
        replaced = 0;
        Encoding enc = DetectEncoding(filePath);
        string[] lines = File.ReadAllLines(filePath, enc);
        string ext = Path.GetExtension(filePath).ToLowerInvariant();
        var outLines = new string[lines.Length];

        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];
            outLines[i] = line;
            if (string.IsNullOrWhiteSpace(line)) continue;

            if (ext == ".srt")
            {
                if (ReSrtIndex.IsMatch(line) || ReSrtTime.IsMatch(line)) continue;
                string key = line.Trim();
                string tr;
                if (dict.TryGetValue(key, out tr) && !string.IsNullOrWhiteSpace(tr))
                {
                    outLines[i] = tr.Replace("\r", "").Replace("\n", " ");
                    replaced++;
                }
            }
            else if (ext == ".ass")
            {
                if (!line.StartsWith("Dialogue:", StringComparison.OrdinalIgnoreCase)) continue;
                int textStart = FindAssTextStart(line);
                if (textStart < 0 || textStart >= line.Length) continue;
                string key = line.Substring(textStart).Trim();
                string tr;
                if (dict.TryGetValue(key, out tr) && !string.IsNullOrWhiteSpace(tr))
                {
                    outLines[i] = line.Substring(0, textStart) + tr.Replace("\r", "").Replace("\n", "\\N");
                    replaced++;
                }
            }
            else
            {
                string trimmed = line.Trim();
                string tr;
                if (dict.TryGetValue(trimmed, out tr) && !string.IsNullOrWhiteSpace(tr))
                {
                    int lead = line.Length - line.TrimStart().Length;
                    outLines[i] = line.Substring(0, lead) + tr;
                    replaced++;
                }
            }
        }

        string outPath = OutputPathFor(filePath);
        string tmp = outPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllLines(tmp, outLines, new UTF8Encoding(ext == ".srt" || ext == ".ass"));
        if (File.Exists(outPath)) File.Replace(tmp, outPath, null); else File.Move(tmp, outPath);
        return outPath;
    }

    static int FindAssTextStart(string line)
    {
        int commas = 0;
        for (int i = 0; i < line.Length; i++)
        {
            if (line[i] == ',')
            {
                commas++;
                if (commas == 9) return i + 1;
            }
        }
        return -1;
    }

    static string Compact(string s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";
        string t = s.Replace("\r", " ").Replace("\n", " ").Trim();
        return t.Length > 40 ? t.Substring(0, 40) + "…" : t;
    }
}
