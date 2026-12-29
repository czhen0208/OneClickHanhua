using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

sealed class TranslatorConfig
{
    public string Mode { get; set; } // "google", "hybrid", "openai", "local"
    public string OpenAiBaseUrl { get; set; }
    public string OpenAiApiKey { get; set; }
    public string OpenAiModel { get; set; }
    public bool EnableLocalFallback { get; set; }
    public string LocalBaseUrl { get; set; }
    public string LocalModel { get; set; }
    public bool DisableLocalThinking { get; set; }
    public int BatchMaxItems { get; set; }
    public int BatchMaxChars { get; set; }
    public int MaxConcurrency { get; set; }
    public int RequestDelayMs { get; set; }
    public int LocalBatchMaxItems { get; set; }
    public int LocalMaxConcurrency { get; set; }
    public int LocalRequestDelayMs { get; set; }
    public bool AutoUseGlossary { get; set; }

    public TranslatorConfig()
    {
        Mode = "hybrid";
        OpenAiBaseUrl = "https://dashscope.aliyuncs.com/compatible-mode/v1";
        OpenAiApiKey = "";
        OpenAiModel = "qwen-plus";
        EnableLocalFallback = true;
        LocalBaseUrl = "http://127.0.0.1:11434/v1";
        LocalModel = "sakura-8b";
        DisableLocalThinking = true;
        BatchMaxItems = 24;
        BatchMaxChars = 2200;
        MaxConcurrency = 4;
        RequestDelayMs = 150;
        LocalBatchMaxItems = 10;
        LocalMaxConcurrency = 1;
        LocalRequestDelayMs = 0;
        AutoUseGlossary = true;
    }

    public bool HasOpenAiEndpoint
    {
        get { return !string.IsNullOrWhiteSpace(OpenAiBaseUrl) && !string.IsNullOrWhiteSpace(OpenAiModel); }
    }

    public bool HasLocalEndpoint
    {
        get { return EnableLocalFallback && !string.IsNullOrWhiteSpace(LocalBaseUrl) && !string.IsNullOrWhiteSpace(LocalModel); }
    }

    public bool UseLocalOnly
    {
        get { return string.Equals(Mode, "local", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(LocalBaseUrl) && !string.IsNullOrWhiteSpace(LocalModel); }
    }

    public bool UseOpenAi
    {
        get { return string.Equals(Mode, "openai", StringComparison.OrdinalIgnoreCase) && HasOpenAiEndpoint; }
    }

    public bool UseHybrid
    {
        get { return string.Equals(Mode, "hybrid", StringComparison.OrdinalIgnoreCase) && HasOpenAiEndpoint; }
    }

    public TranslatorConfig CreateLocalCallConfig()
    {
        return new TranslatorConfig
        {
            Mode = "local",
            OpenAiBaseUrl = LocalBaseUrl,
            OpenAiApiKey = "",
            OpenAiModel = LocalModel,
            DisableLocalThinking = DisableLocalThinking,
            AutoUseGlossary = AutoUseGlossary
        };
    }

    public static string ConfigPath()
    {
        string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CodexHanhua");
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, "translator_config_v10.json");
    }

    public static TranslatorConfig Load()
    {
        var cfg = new TranslatorConfig();
        try
        {
            string p = ConfigPath();
            if (!File.Exists(p)) return cfg;
            var ser = new JavaScriptSerializer();
            var loaded = ser.Deserialize<TranslatorConfig>(File.ReadAllText(p, Encoding.UTF8));
            if (loaded != null)
            {
                if (string.IsNullOrWhiteSpace(loaded.Mode)) loaded.Mode = "google";
                if (string.IsNullOrWhiteSpace(loaded.LocalBaseUrl)) loaded.LocalBaseUrl = "http://127.0.0.1:11434/v1";
                if (string.IsNullOrWhiteSpace(loaded.LocalModel)) loaded.LocalModel = "sakura-8b";
                if (loaded.BatchMaxItems < 4 || loaded.BatchMaxItems > 80) loaded.BatchMaxItems = 24;
                if (loaded.BatchMaxChars < 400 || loaded.BatchMaxChars > 8000) loaded.BatchMaxChars = 2200;
                if (loaded.MaxConcurrency < 1 || loaded.MaxConcurrency > 12) loaded.MaxConcurrency = 8;
                if (loaded.RequestDelayMs < 0 || loaded.RequestDelayMs > 5000) loaded.RequestDelayMs = 150;
                if (loaded.LocalBatchMaxItems < 2 || loaded.LocalBatchMaxItems > 40) loaded.LocalBatchMaxItems = 10;
                if (loaded.LocalMaxConcurrency < 1 || loaded.LocalMaxConcurrency > 4) loaded.LocalMaxConcurrency = 1;
                if (loaded.LocalRequestDelayMs < 0 || loaded.LocalRequestDelayMs > 5000) loaded.LocalRequestDelayMs = 0;
                return loaded;
            }
        }
        catch { }
        return cfg;
    }

    public void Save()
    {
        try
        {
            var ser = new JavaScriptSerializer();
            string p = ConfigPath();
            string tmp = p + ".tmp";
            File.WriteAllText(tmp, ser.Serialize(this), new UTF8Encoding(false));
            if (File.Exists(p)) File.Replace(tmp, p, null); else File.Move(tmp, p);
        }
        catch { }
    }
}

sealed class ResumeCheckpoint
{
    public string Engine { get; set; }
    public int TotalUnique { get; set; }
    public int TranslatedCount { get; set; }
    public int LastBatchIndex { get; set; }
    public int FailedCount { get; set; }
    public int ReviewFlagCount { get; set; }
    public string UpdatedAt { get; set; }
    public List<string> FailedKeys { get; set; }

    public ResumeCheckpoint()
    {
        FailedKeys = new List<string>();
        UpdatedAt = "";
    }
}

sealed class ProtectedText
{
    public string Masked { get; set; }
    public List<string> Tokens { get; set; }
    public ProtectedText() { Tokens = new List<string>(); }
}

static class PlaceholderProtector
{
    // Protect HTML/TMP rich-text tags, Naninovel/Ren'Py inline vars/commands, RPG Maker codes, and newlines
    static readonly Regex ReToken = new Regex(
        @"<\/?[a-zA-Z][^>\r\n]{0,60}>|\{[^{}\r\n]{1,60}\}|\[[^\[\]\r\n]{1,60}\]|\\[CNVIPG]\[\d+\]|\\[.|!><^$]|\\n|\r\n|\r|\n",
        RegexOptions.Compiled);

    public static bool Valid(string source, string target)
    {
        if (string.IsNullOrWhiteSpace(target) || Regex.IsMatch(target, @"⟦[PH]\d+⟧")) return false;
        return Protect((source??"").Replace("\r\n","\n")).Tokens.SequenceEqual(Protect(target.Replace("\r\n","\n")).Tokens);
    }

    public static ProtectedText Protect(string input)
    {
        var result = new ProtectedText();
        if (string.IsNullOrEmpty(input)) { result.Masked = ""; return result; }
        result.Masked = ReToken.Replace(input, m =>
        {
            int idx = result.Tokens.Count;
            result.Tokens.Add(m.Value);
            return "⟦P" + idx + "⟧";
        });
        return result;
    }

    public static string Restore(string translated, ProtectedText pt, out bool intact)
    {
        intact = true;
        if (string.IsNullOrEmpty(translated) || pt == null || pt.Tokens.Count == 0) return translated ?? "";
        string output = translated;
        for (int i = 0; i < pt.Tokens.Count; i++)
        {
            string pattern = @"(?:⟦|\[|\(|【)\s*[Pp]\s*" + i + @"\s*(?:⟧|\]|\)|】)";
            if (Regex.Matches(output, pattern).Count == 1)
            {
                string tok = pt.Tokens[i];
                output = Regex.Replace(output, pattern, m => tok, RegexOptions.None);
            }
            else
            {
                intact = false;
            }
        }
        return output;
    }
}

static class GlossaryStore
{
    public static Dictionary<string, string> Load(string root)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) return map;
        string path = Nani.GlossaryPath(root);
        if (!File.Exists(path)) return map;
        try
        {
            foreach (string line in File.ReadLines(path, Encoding.UTF8))
            {
                if (string.IsNullOrWhiteSpace(line) || line.TrimStart().StartsWith("#")) continue;
                string[] parts = line.Contains("\t") ? line.Split('\t') : line.Split('=');
                if (parts.Length < 2) continue;
                string src = parts[0].Trim(), dst = parts[1].Trim();
                if (src.Length == 0 || dst.Length == 0) continue;
                if (src.Equals("原文", StringComparison.OrdinalIgnoreCase) && dst.Equals("译文", StringComparison.OrdinalIgnoreCase)) continue;
                map[src] = dst;
            }
        }
        catch { }
        return map;
    }

    public static string EnsureTemplate(string root)
    {
        string path = Nani.GlossaryPath(root);
        if (!File.Exists(path))
        {
            File.WriteAllLines(path, new[]
            {
                "# 汉化工作台 10.2 术语表（Tab 分隔：原文<Tab>译文，以 # 开头为注释）",
                "# 示例：",
                "# いまだ！\t就是现在！",
                "原文\t译文"
            }, new UTF8Encoding(false));
        }
        return path;
    }

    public static void Save(string root, Dictionary<string, string> glossary)
    {
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) return;
        string path = Nani.GlossaryPath(root);
        var lines = new List<string>
        {
            "# 汉化工作台术语表（Tab 分隔：原文或旧译名<Tab>标准译名）",
            "原文\t译文"
        };
        if (glossary != null)
        {
            foreach (var kv in glossary)
            {
                string k = (kv.Key ?? "").Replace("\t", " ").Replace("\r", "").Replace("\n", "").Trim();
                string v = (kv.Value ?? "").Replace("\t", " ").Replace("\r", "").Replace("\n", "").Trim();
                if (k.Length == 0 || v.Length == 0) continue;
                lines.Add(k + "\t" + v);
            }
        }
        string tmp = path + ".tmp";
        File.WriteAllLines(tmp, lines, new UTF8Encoding(false));
        if (File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path);
    }

    public static int ApplyToTranslations(Dictionary<string, string> dict, Dictionary<string, string> glossary, out List<Tuple<string, string, string>> changed)
    {
        changed = new List<Tuple<string, string, string>>();
        if (dict == null || glossary == null || glossary.Count == 0) return 0;
        var ordered = glossary.Where(kv => !string.IsNullOrWhiteSpace(kv.Key) && !string.IsNullOrWhiteSpace(kv.Value) && kv.Key != kv.Value)
            .OrderByDescending(kv => kv.Key.Length).ToList();
        if (ordered.Count == 0) return 0;

        // P1: Single-pass regex alternation prevents cascading replacements (e.g., A->B then B->C in the same run)
        var multiTerms = ordered.Where(kv => kv.Key.Length >= 2).ToList();
        Regex singlePassRx = multiTerms.Count > 0
            ? new Regex(string.Join("|", multiTerms.Select(kv => Regex.Escape(kv.Key)).ToArray()), RegexOptions.Compiled)
            : null;
        var multiMap = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var kv in multiTerms) multiMap[kv.Key] = kv.Value;

        var keys = dict.Keys.ToList();
        foreach (string orig in keys)
        {
            string oldTr = dict[orig];
            if (string.IsNullOrWhiteSpace(oldTr)) continue;
            string newTr = oldTr;

            string exact;
            if (glossary.TryGetValue(orig.Trim(), out exact) && !string.IsNullOrWhiteSpace(exact))
            {
                newTr = exact;
            }
            else if (singlePassRx != null)
            {
                newTr = singlePassRx.Replace(newTr, m =>
                {
                    string rep;
                    return multiMap.TryGetValue(m.Value, out rep) ? rep : m.Value;
                });
            }

            if (!string.Equals(newTr, oldTr, StringComparison.Ordinal))
            {
                dict[orig] = newTr;
                changed.Add(Tuple.Create(orig, newTr, ""));
            }
        }
        return changed.Count;
    }

    public static ProtectedText ApplyGlossaryMasks(string maskedText, Dictionary<string, string> glossary, ProtectedText existing)
    {
        if (glossary == null || glossary.Count == 0 || string.IsNullOrEmpty(maskedText)) return existing;
        string s = maskedText;
        foreach (var kv in glossary.OrderByDescending(k => k.Key.Length))
        {
            if (kv.Key.Length < 2 || !s.Contains(kv.Key)) continue;
            s = Regex.Replace(s, @"⟦P\d+⟧|" + Regex.Escape(kv.Key), m => {
                if (m.Value.StartsWith("⟦")) return m.Value;
                int idx = existing.Tokens.Count;
                existing.Tokens.Add(kv.Value);
                return "⟦P" + idx + "⟧";
            });
        }
        existing.Masked = s;
        return existing;
    }
}

static class ReviewDetector
{
    static readonly Regex ReKana = new Regex("[ぁ-んァ-ヶ]", RegexOptions.Compiled);
    static readonly Regex ReHan = new Regex("[一-龥]", RegexOptions.Compiled);

    // High-ambiguity Japanese short dialogue phrases prone to literal MT mistranslation
    static readonly string[] AmbiguousPhrases =
    {
        "いまだ", "今だ", "そっち", "こっち", "あっち", "やめて", "いいよ", "もう", "だめ", "いく", "イク", "イく", "待って", "まさか"
    };

    public static string Check(string original, string translation, bool placeholdersIntact, Dictionary<string, string> glossary)
    {
        var reasons = new List<string>();
        if (string.IsNullOrWhiteSpace(translation)) return "空译文";
        if (!placeholdersIntact) reasons.Add("标签/变量变化");

        string src = (original ?? "").Trim();
        string dst = translation.Trim();

        if (src.Length <= 14)
        {
            foreach (string p in AmbiguousPhrases)
            {
                if (src.Contains(p)) { reasons.Add("短句易歧义"); break; }
            }
        }

        int kana = ReKana.Matches(dst).Count;
        int han = ReHan.Matches(dst).Count;
        if (kana >= 2) reasons.Add("残留假名(" + kana + ")");
        if (han == 0 && ReKana.IsMatch(src)) reasons.Add("缺少中文");

        if (src.Length >= 8)
        {
            double ratio = (double)dst.Length / Math.Max(1, src.Length);
            if (ratio < 0.25 || ratio > 3.2) reasons.Add("长度比例异常");
        }

        if (glossary != null && glossary.Count > 0)
        {
            foreach (var kv in glossary)
            {
                if (kv.Key.Length >= 2 && src.Contains(kv.Key) && !dst.Contains(kv.Value))
                {
                    reasons.Add("未命中术语:" + kv.Key);
                    break;
                }
            }
        }

        return string.Join(";", reasons.ToArray());
    }
}

sealed class TranslationBatchItem
{
    public string Original { get; set; }
    public string Scene { get; set; }
    public string Speaker { get; set; }
    public string Context { get; set; }
}

sealed class BatchRunProgress
{
    public int TotalUnique { get; set; }
    public int PreviouslyDone { get; set; }
    public int SessionDone { get; set; }
    public int SessionOk { get; set; }
    public int SessionFail { get; set; }
    public int ReviewCount { get; set; }
    public string CurrentScene { get; set; }
    public string LastError { get; set; }
    public bool Cancelled { get; set; }
}

static class ResumeJournal
{
    public static string JournalPath(string root, bool isUnity)
    {
        if (isUnity) return Nani.ProgressLogPath(root);
        return Path.Combine(root, ".hanhua10_progress.log");
    }

    public static string CheckpointFile(string root, bool isUnity)
    {
        if (isUnity) return Nani.CheckpointPath(root);
        return Path.Combine(root, ".hanhua10_checkpoint.json");
    }

    public static int ReplayInto(string root, bool isUnity, Dictionary<string, string> dict, Dictionary<string, string> reviewMap)
    {
        string path = JournalPath(root, isUnity);
        if (!File.Exists(path)) return 0;
        int loaded = 0;
        try
        {
            foreach (string line in File.ReadLines(path, Encoding.UTF8))
            {
                string[] parts = line.Split('\t');
                if (parts.Length < 2) continue;
                string k = XUnityCodec.Unescape(parts[0]);
                string v = XUnityCodec.Unescape(parts[1]);
                string provider = parts.Length >= 3 ? parts[2].Trim() : "";
                v = Translator10.CleanPollutedTranslation(v, provider.IndexOf("proofread", StringComparison.OrdinalIgnoreCase) >= 0);
                if (string.IsNullOrWhiteSpace(k) || string.IsNullOrWhiteSpace(v) || k == v) continue;
                if (isUnity && !Nani.Pair(k, v)) continue;
                dict[k] = v;
                loaded++;
                if (reviewMap != null && parts.Length >= 4)
                {
                    if (!string.IsNullOrWhiteSpace(parts[3])) reviewMap[k] = parts[3].Trim();
                    else reviewMap.Remove(k);
                }
            }
        }
        catch { }
        return loaded;
    }

    public static void AppendBatch(string root, bool isUnity, IEnumerable<Tuple<string, string, string>> items, string providerTag)
    {
        string path = JournalPath(root, isUnity);
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        string ts = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
        var lines = new List<string>();
        foreach (var item in items)
        {
            if (string.IsNullOrWhiteSpace(item.Item1) || string.IsNullOrWhiteSpace(item.Item2)) continue;
            if (isUnity && !Nani.Pair(item.Item1, item.Item2)) continue;
            lines.Add(XUnityCodec.Escape(item.Item1) + "\t" + XUnityCodec.Escape(item.Item2) + "\t" + (providerTag ?? "google") + "\t" + (item.Item3 ?? "").Replace("\t", " ") + "\t" + ts);
        }
        if (lines.Count > 0)
            File.AppendAllLines(path, lines, new UTF8Encoding(false));
    }

    public static void SaveCheckpoint(string root, bool isUnity, ResumeCheckpoint cp)
    {
        try
        {
            string path = CheckpointFile(root, isUnity);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            cp.UpdatedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            var ser = new JavaScriptSerializer();
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, ser.Serialize(cp), new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path);
        }
        catch { }
    }

    public static ResumeCheckpoint LoadCheckpoint(string root, bool isUnity)
    {
        try
        {
            string path = CheckpointFile(root, isUnity);
            if (!File.Exists(path)) return null;
            var ser = new JavaScriptSerializer();
            return ser.Deserialize<ResumeCheckpoint>(File.ReadAllText(path, Encoding.UTF8));
        }
        catch { return null; }
    }
}

static class Translator10
{
    static readonly Regex ReAnchor = new Regex(@"(?:⟦|\[|\(|【)\s*[Hh]\s*(\d{3})\s*(?:⟧|\]|\)|】)", RegexOptions.Compiled);
    static readonly Regex ReProofreadPrefix = new Regex(@"^(?:原文|终稿|修正|修正后|译文|中文)\s*[:：]\s*", RegexOptions.Compiled);
    static readonly object ActiveReqSync = new object();
    static readonly HashSet<HttpWebRequest> ActiveRequests = new HashSet<HttpWebRequest>();
    // Shared across batch translation, AI proofread, and live OCR so local Ollama GPU is never overloaded concurrently
    public static readonly object SharedLocalGpuLock = new object();

    // 云端接口失败并自动改用本地模型时，通过该回调显式告知用户（不再静默降级）
    public static Action<string> FallbackNotice = null;
    static readonly object NoticeSync = new object();
    static DateTime lastFallbackNoticeUtc = DateTime.MinValue;

    static void RaiseFallbackNotice(string msg)
    {
        var cb = FallbackNotice;
        if (cb == null || string.IsNullOrEmpty(msg)) return;
        lock (NoticeSync)
        {
            if ((DateTime.UtcNow - lastFallbackNoticeUtc).TotalSeconds < 20) return;
            lastFallbackNoticeUtc = DateTime.UtcNow;
        }
        try { cb(msg); } catch { }
    }

    // 把底层 WebException 包装成「哪个端点 + 哪个模型 + HTTP 状态码 + 响应体」，
    // 避免日志里只看到一句「远程服务器返回错误:(404) 未找到。」而无法定位
    static Exception DescribeHttpFailure(WebException wex, bool isLocal, string model)
    {
        string detail = wex.Message;
        try
        {
            var hresp = wex.Response as HttpWebResponse;
            if (hresp != null)
            {
                string errBody = "";
                using (var esr = new StreamReader(hresp.GetResponseStream(), Encoding.UTF8))
                    errBody = esr.ReadToEnd();
                if (errBody != null && errBody.Length > 240) errBody = errBody.Substring(0, 240) + "…";
                detail = "HTTP " + (int)hresp.StatusCode + " " + hresp.StatusCode
                    + (string.IsNullOrEmpty(errBody) ? "" : "：" + errBody);
            }
        }
        catch { }
        return new Exception("[" + (isLocal ? "本地端点" : "云端端点") + " · 模型 " + model + "] " + detail, wex);
    }

    static void RegisterActiveRequest(HttpWebRequest req)
    {
        if (req == null) return;
        lock (ActiveReqSync) ActiveRequests.Add(req);
    }

    static void UnregisterActiveRequest(HttpWebRequest req)
    {
        if (req == null) return;
        lock (ActiveReqSync) ActiveRequests.Remove(req);
    }

    public static void AbortActiveRequests()
    {
        List<HttpWebRequest> snapshot;
        lock (ActiveReqSync)
        {
            snapshot = ActiveRequests.ToList();
            ActiveRequests.Clear();
        }
        foreach (var req in snapshot)
        {
            try { req.Abort(); } catch { }
        }
    }

    public static string CleanPollutedTranslation(string val, bool fromProofread)
    {
        if (string.IsNullOrWhiteSpace(val)) return val ?? "";
        string s = val.Trim();
        int oldMtIdx = s.IndexOf("|| 旧机翻", StringComparison.Ordinal);
        if (oldMtIdx > 0) s = s.Substring(0, oldMtIdx).Trim();
        else if (fromProofread || ReProofreadPrefix.IsMatch(s))
        {
            int sepIdx = s.IndexOf("||", StringComparison.Ordinal);
            if (sepIdx > 0) s = s.Substring(0, sepIdx).Trim();
        }
        if (fromProofread || oldMtIdx > 0)
            s = ReProofreadPrefix.Replace(s, "").Trim();
        return s;
    }

    public static List<List<TranslationBatchItem>> BuildSceneBatches(List<TranslationBatchItem> items, int maxItems, int maxChars)
    {
        var batches = new List<List<TranslationBatchItem>>();
        var current = new List<TranslationBatchItem>();
        int chars = 0;
        string lastScene = null;

        foreach (var item in items)
        {
            bool sceneChanged = lastScene != null && !string.Equals(lastScene, item.Scene, StringComparison.Ordinal);
            int cost = (item.Original ?? "").Length + 16;
            if (current.Count > 0 && (current.Count >= maxItems || chars + cost > maxChars || (sceneChanged && current.Count >= Math.Max(6, maxItems / 2))))
            {
                batches.Add(current);
                current = new List<TranslationBatchItem>();
                chars = 0;
            }
            current.Add(item);
            chars += cost;
            lastScene = item.Scene;
        }
        if (current.Count > 0) batches.Add(current);
        return batches;
    }

    public static Dictionary<int, string> ParseAnchoredOutput(string raw, int expectedCount)
    {
        var parsed = new Dictionary<int, string>();
        if (string.IsNullOrWhiteSpace(raw)) return parsed;
        var matches = ReAnchor.Matches(raw);
        if (matches.Count == 0) return parsed;
        for (int i = 0; i < matches.Count; i++)
        {
            int idx;
            if (!int.TryParse(matches[i].Groups[1].Value, out idx) || idx < 0 || idx >= expectedCount) continue;
            int start = matches[i].Index + matches[i].Length;
            int end = i + 1 < matches.Count ? matches[i + 1].Index : raw.Length;
            string val = raw.Substring(start, end - start).Trim();
            if (val.Length > 0 && !parsed.ContainsKey(idx)) parsed[idx] = val;
        }
        return parsed;
    }

    // Recursive binary-split batch alignment: guarantees zero misalignment and never aborts entire job on one bad batch
    static readonly Regex ReSentencePunct = new Regex(@"[。！？?!…‥「」『』、，\n]", RegexOptions.Compiled);

    static bool IsSevereLengthOrTypeMismatch(string orig, string tr)
    {
        if (string.IsNullOrWhiteSpace(orig) || string.IsNullOrWhiteSpace(tr)) return false;
        string s = orig.Trim();
        string t = tr.Trim();
        bool origHasPunct = ReSentencePunct.IsMatch(s);
        bool trHasPunct = ReSentencePunct.IsMatch(t);
        if (s.Length <= 10 && !origHasPunct && t.Length >= Math.Max(14, s.Length * 3) && trHasPunct) return true;
        if (s.Length >= 18 && t.Length <= 3) return true;
        return false;
    }

    static bool DetectBatchShift(List<TranslationBatchItem> batch, Dictionary<int, string> parsed)
    {
        if (batch == null || batch.Count <= 1 || parsed == null || parsed.Count == 0) return false;
        int severeCount = 0;
        for (int i = 0; i < batch.Count; i++)
        {
            string val;
            if (!parsed.TryGetValue(i, out val) || string.IsNullOrWhiteSpace(val)) continue;
            string tr = val.Trim();
            string curOrig = (batch[i].Original ?? "").Trim();
            if (IsSevereLengthOrTypeMismatch(curOrig, tr)) severeCount++;
            // Direct off-by-one proof: translation of item i literally equals neighbor's original text
            if (tr.Length >= 2 && tr != curOrig)
            {
                if (i + 1 < batch.Count && string.Equals(tr, (batch[i + 1].Original ?? "").Trim(), StringComparison.Ordinal))
                    return true;
                if (i > 0 && string.Equals(tr, (batch[i - 1].Original ?? "").Trim(), StringComparison.Ordinal))
                    return true;
            }
        }
        // Even 1 severe short-term->long-dialogue shift in a batch of >=3 strongly indicates off-by-one misalignment
        return severeCount >= 2 || (batch.Count >= 3 && severeCount >= 1);
    }

    public static string TranslateSingleLineLive(
        string text,
        TranslatorConfig cfg,
        Dictionary<string, string> glossary,
        out string usedChannel,
        Func<List<string>, string, string> customProviderForTest = null)
    {
        usedChannel = "";
        if (string.IsNullOrWhiteSpace(text)) return "";
        var effectiveCfg = cfg ?? new TranslatorConfig();
        var item = new TranslationBatchItem { Original = text.Trim(), Scene = "OCR" };
        var batch = new List<TranslationBatchItem> { item };

        Func<List<string>, string, string> provider = customProviderForTest;
        string channel = "测试通道";
        if (provider == null)
        {
            var localCfg = effectiveCfg.CreateLocalCallConfig();
            if (effectiveCfg.UseLocalOnly)
            {
                channel = "本地 " + effectiveCfg.LocalModel;
                provider = (lines, scene) => { lock (SharedLocalGpuLock) { return CallOpenAiCompatible(lines, scene, localCfg, glossary, null, null); } };
            }
            else if (effectiveCfg.UseOpenAi || effectiveCfg.UseHybrid)
            {
                provider = (lines, scene) =>
                {
                    try
                    {
                        channel = "云端 " + effectiveCfg.OpenAiModel;
                        return CallOpenAiCompatible(lines, scene, effectiveCfg, glossary, null, null);
                    }
                    catch
                    {
                        if (effectiveCfg.HasLocalEndpoint)
                        {
                            try
                            {
                                channel = "本地 " + effectiveCfg.LocalModel + " (兜底)";
                                lock (SharedLocalGpuLock) { return CallOpenAiCompatible(lines, scene, localCfg, glossary, null, null); }
                            }
                            catch { }
                        }
                        if (effectiveCfg.UseHybrid)
                        {
                            channel = "Google 免费";
                            return CallGoogleWithRetry(lines, "auto", null);
                        }
                        throw;
                    }
                };
            }
            else
            {
                channel = "Google 免费";
                provider = (lines, scene) => CallGoogleWithRetry(lines, "auto", null);
            }
        }

        var res = TranslateBatchWithBisect(batch, glossary, provider, null);
        usedChannel = channel;
        Tuple<string, string> pair;
        if (res.TryGetValue(item.Original, out pair) && pair != null && !string.IsNullOrWhiteSpace(pair.Item1))
            return CleanPollutedTranslation(pair.Item1, false);
        return "";
    }

    public static Dictionary<string, Tuple<string, string>> TranslateBatchWithBisect(
        List<TranslationBatchItem> batch,
        Dictionary<string, string> glossary,
        Func<List<string>, string, string> rawTranslator,
        Func<bool> isCancelled)
    {
        var output = new Dictionary<string, Tuple<string, string>>(StringComparer.Ordinal);
        if (batch == null || batch.Count == 0 || (isCancelled != null && isCancelled())) return output;

        var protectedList = new List<ProtectedText>(batch.Count);
        var maskedLines = new List<string>(batch.Count);
        for (int i = 0; i < batch.Count; i++)
        {
            var pt = PlaceholderProtector.Protect(batch[i].Original);
            if (glossary != null && glossary.Count > 0)
                GlossaryStore.ApplyGlossaryMasks(pt.Masked, glossary, pt);
            protectedList.Add(pt);
            maskedLines.Add(pt.Masked);
        }

        string sceneHint = batch[0].Scene ?? "";
        var hints = batch.Select((x,i)=> i.ToString("D3")+" "+x.Speaker+" "+x.Context).Where(x=>x.Trim().Length>3);
        sceneHint += "\n角色和邻句（仅参考）"+string.Join(" / ", hints.Take(12));
        if (batch.Count == 1)
        {
            string rawSingle = rawTranslator(maskedLines, sceneHint);
            string cleaned = ReAnchor.Replace(rawSingle ?? "", "").Trim();
            if (!string.IsNullOrWhiteSpace(cleaned))
            {
                bool intact;
                string restored = PlaceholderProtector.Restore(cleaned, protectedList[0], out intact);
                string review = ReviewDetector.Check(batch[0].Original, restored, intact, glossary);
                if (intact && PlaceholderProtector.Valid(batch[0].Original, restored)) output[batch[0].Original] = Tuple.Create(restored, review);
            }
            return output;
        }

        var anchoredInputs = new List<string>(batch.Count);
        for (int i = 0; i < batch.Count; i++)
            anchoredInputs.Add("⟦H" + i.ToString("D3") + "⟧ " + maskedLines[i]);

        string raw = rawTranslator(anchoredInputs, sceneHint);
        var parsed = ParseAnchoredOutput(raw, batch.Count);

        // Shift sentinel: if batch output shows off-by-one misalignment (e.g., skill name got dialogue text), bisect & retranslate cleanly
        if (batch.Count > 1 && DetectBatchShift(batch, parsed))
            parsed.Clear();

        var missing = new List<TranslationBatchItem>();
        for (int i = 0; i < batch.Count; i++)
        {
            string val;
            if (parsed.TryGetValue(i, out val) && !string.IsNullOrWhiteSpace(val))
            {
                bool intact;
                string restored = PlaceholderProtector.Restore(val, protectedList[i], out intact);
                string review = ReviewDetector.Check(batch[i].Original, restored, intact, glossary);
                if (!intact || !PlaceholderProtector.Valid(batch[i].Original, restored)) { missing.Add(batch[i]); continue; }
                output[batch[i].Original] = Tuple.Create(restored, review);
            }
            else
            {
                missing.Add(batch[i]);
            }
        }

        if (missing.Count > 0 && (isCancelled == null || !isCancelled()))
        {
            if (missing.Count == batch.Count && batch.Count > 1)
            {
                int mid = batch.Count / 2;
                var left = TranslateBatchWithBisect(batch.Take(mid).ToList(), glossary, rawTranslator, isCancelled);
                var right = TranslateBatchWithBisect(batch.Skip(mid).ToList(), glossary, rawTranslator, isCancelled);
                foreach (var kv in left) output[kv.Key] = kv.Value;
                foreach (var kv in right) output[kv.Key] = kv.Value;
            }
            else
            {
                var retry = TranslateBatchWithBisect(missing, glossary, rawTranslator, isCancelled);
                foreach (var kv in retry) output[kv.Key] = kv.Value;
            }
        }

        return output;
    }

    public static string CallGoogleWithRetry(List<string> lines, string sourceLang, Func<bool> isCancelled)
    {
        string joined = string.Join("\n", lines.ToArray());
        int delayMs = 600;
        Exception lastEx = null;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            if (isCancelled != null && isCancelled()) return "";
            try
            {
                return MainForm.GoogleTranslate(joined, sourceLang);
            }
            catch (WebException wex)
            {
                lastEx = wex;
                int code = 0;
                var resp = wex.Response as HttpWebResponse;
                if (resp != null) code = (int)resp.StatusCode;
                if (code == 429 || code == 503 || code == 0)
                {
                    SleepCancelable(delayMs * (attempt + 1), isCancelled);
                    delayMs *= 2;
                    continue;
                }
                throw;
            }
            catch (Exception ex)
            {
                lastEx = ex;
                SleepCancelable(delayMs, isCancelled);
                delayMs *= 2;
            }
        }
        if (lastEx != null) throw lastEx;
        return "";
    }

    static readonly object OllamaStartSync = new object();
    static DateTime lastOllamaProbeOkUtc = DateTime.MinValue;
    static DateTime lastOllamaStartAttemptUtc = DateTime.MinValue;

    public static bool ProbeLocalOllama(string modelName, out bool hasModel, int timeoutMs = 1500)
    {
        hasModel = false;
        try
        {
            var req = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:11434/api/tags");
            req.Method = "GET";
            req.Proxy = null;
            req.Timeout = timeoutMs;
            req.ReadWriteTimeout = timeoutMs;
            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
            {
                int code = (int)resp.StatusCode;
                if (code < 200 || code >= 300) return false;
                string body = sr.ReadToEnd() ?? "";
                if (string.IsNullOrWhiteSpace(modelName)) hasModel = true;
                else
                {
                    string target = modelName.Trim();
                    hasModel = body.IndexOf("\"" + target + "\"", StringComparison.OrdinalIgnoreCase) >= 0
                        || (!target.Contains(":") && body.IndexOf("\"" + target + ":latest\"", StringComparison.OrdinalIgnoreCase) >= 0);
                }
                return true;
            }
        }
        catch { return false; }
    }

    public static bool IsLocalOllamaAlive(int timeoutMs = 1500)
    {
        bool dummy;
        return ProbeLocalOllama(null, out dummy, timeoutMs);
    }

    static string FindOllamaExe()
    {
        string[] candidates =
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Ollama", "ollama.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Ollama", "ollama.exe")
        };
        foreach (string c in candidates)
            if (!string.IsNullOrWhiteSpace(c) && File.Exists(c)) return c;
        string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (string dir in pathEnv.Split(Path.PathSeparator))
        {
            try
            {
                if (string.IsNullOrWhiteSpace(dir)) continue;
                string f = Path.Combine(dir.Trim(), "ollama.exe");
                if (File.Exists(f)) return f;
            }
            catch { }
        }
        return null;
    }

    public static bool EnsureLocalOllamaReady(TranslatorConfig cfg, Action<string> onLog = null)
    {
        if (cfg == null) return false;
        if (!cfg.UseLocalOnly && !cfg.HasLocalEndpoint) return false;
        string url = cfg.LocalBaseUrl ?? "";
        if (!IsLocalEndpoint(url) || !url.Contains("11434")) return false;

        if ((DateTime.UtcNow - lastOllamaProbeOkUtc).TotalSeconds < 12 && IsLocalOllamaAlive(800))
            return true;

        lock (OllamaStartSync)
        {
            if (IsLocalOllamaAlive(1200))
            {
                lastOllamaProbeOkUtc = DateTime.UtcNow;
                return true;
            }
            if ((DateTime.UtcNow - lastOllamaStartAttemptUtc).TotalSeconds < 15)
                return false;
            lastOllamaStartAttemptUtc = DateTime.UtcNow;

            string exe = FindOllamaExe();
            if (string.IsNullOrEmpty(exe)) return false;

            try
            {
                var psi = new System.Diagnostics.ProcessStartInfo
                {
                    FileName = exe,
                    Arguments = "serve",
                    WorkingDirectory = Path.GetDirectoryName(exe),
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden
                };
                psi.EnvironmentVariables["HTTP_PROXY"] = "";
                psi.EnvironmentVariables["HTTPS_PROXY"] = "";
                psi.EnvironmentVariables["ALL_PROXY"] = "";
                psi.EnvironmentVariables["NO_PROXY"] = "127.0.0.1,localhost";
                System.Diagnostics.Process.Start(psi);
            }
            catch { return false; }

            for (int i = 0; i < 15; i++)
            {
                Thread.Sleep(400);
                bool hasModel;
                if (ProbeLocalOllama(cfg.LocalModel, out hasModel, 1000))
                {
                    lastOllamaProbeOkUtc = DateTime.UtcNow;
                    if (onLog != null) onLog(hasModel
                        ? ("已自动在后台静默启动本地 Ollama 服务（模型 " + cfg.LocalModel + " 已就绪）。")
                        : ("已自动启动本地 Ollama 服务，但未检测到模型 " + cfg.LocalModel + "，请在设置中核对模型名。"));
                    return hasModel;
                }
            }
            return false;
        }
    }

    static bool IsLocalEndpoint(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        string u = url.ToLowerInvariant();
        return u.Contains("://127.0.0.1") || u.Contains("://localhost") || u.Contains("://[::1]");
    }

    static readonly Regex ReThinkBlock = new Regex(@"<think>[\s\S]*?</think>\s*", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    static readonly Regex ReNoThinkTail = new Regex(@"(?:\r?\n)?\s*/no_think\s*$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    static string StripThinkTags(string text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        string s = ReThinkBlock.Replace(text, "");
        return ReNoThinkTail.Replace(s, "").Trim();
    }

    public static string CallOpenAiCompatible(List<string> lines, string sceneHint, TranslatorConfig cfg, Dictionary<string, string> glossary, Func<bool> isCancelled, List<string> recentContext = null)
    {
        if (isCancelled != null && isCancelled()) return "";
        string endpoint = cfg.OpenAiBaseUrl.TrimEnd('/');
        if (!endpoint.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase))
            endpoint += "/chat/completions";

        var sys = new StringBuilder();
        sys.Append("你是资深视觉小说与日系游戏本地化译者。将以下带 ⟦Hxxx⟧ 编号的日语/外语对白精准、自然、符合中文口语习惯地翻译为简体中文。");
        sys.Append("严格规则：1) 逐条保留原 ⟦Hxxx⟧ 编号和行数，不得合并或漏译；2) 原样保留所有 ⟦Pn⟧ 占位符、富文本标签和符号；3) 结合同一场景前后文保持人称（你/我/她）、称呼、语气连贯，避免生硬机翻与前言不搭后语；4) 只输出译文，不要解释。");
        if (!string.IsNullOrWhiteSpace(sceneHint)) sys.Append(" 当前场景：").Append(sceneHint).Append("。");
        if (recentContext != null && recentContext.Count > 0)
        {
            sys.Append("\n紧邻前文参考（仅作语境连贯参考，不要重复翻译）：\n");
            foreach (string c in recentContext) sys.Append("- ").Append(c).Append("\n");
        }
        if (glossary != null && glossary.Count > 0)
        {
            sys.Append(" 术语参考：");
            int c = 0;
            foreach (var kv in glossary)
            {
                if (c++ >= 30) break;
                sys.Append(kv.Key).Append("=").Append(kv.Value).Append("；");
            }
        }

        string userBody = string.Join("\n", lines.ToArray());
        bool isLocal = IsLocalEndpoint(endpoint);
        if (isLocal && endpoint.Contains("11434")) EnsureLocalOllamaReady(cfg, null);
        if (isLocal && cfg.DisableLocalThinking) userBody += "\n/no_think";

        var payload = new Dictionary<string, object>
        {
            { "model", cfg.OpenAiModel },
            { "temperature", 0.15 },
            { "messages", new object[]
                {
                    new Dictionary<string, object> { { "role", "system" }, { "content", sys.ToString() } },
                    new Dictionary<string, object> { { "role", "user" }, { "content", userBody } }
                }
            }
        };
        if (isLocal && cfg.DisableLocalThinking) payload["think"] = false;
        // deepseek-v4 系列默认会额外输出 reasoning_content，白白多花一倍 token 与等待时间；
        // 实测该端点支持 enable_thinking=false（关闭后 reasoning_len=0，译文正常）。仅对 deepseek-v4* 生效，不影响其他云端模型。
        bool sendNoThink = !isLocal && cfg.OpenAiModel != null
            && cfg.OpenAiModel.TrimStart().StartsWith("deepseek-v4", StringComparison.OrdinalIgnoreCase);
        if (sendNoThink) payload["enable_thinking"] = false;

        var ser = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        byte[] body = Encoding.UTF8.GetBytes(ser.Serialize(payload));

        var req = (HttpWebRequest)WebRequest.Create(endpoint);
        req.Method = "POST";
        req.ContentType = "application/json; charset=utf-8";
        if (isLocal) req.Proxy = null;
        req.Timeout = isLocal ? 120000 : 45000;
        req.ReadWriteTimeout = isLocal ? 120000 : 45000;
        if (!string.IsNullOrWhiteSpace(cfg.OpenAiApiKey))
            req.Headers["Authorization"] = "Bearer " + cfg.OpenAiApiKey.Trim();

        RegisterActiveRequest(req);
        try
        {
            using (var st = req.GetRequestStream()) st.Write(body, 0, body.Length);
            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
            {
                string json = sr.ReadToEnd();
                var root = ser.DeserializeObject(json) as Dictionary<string, object>;
                object choicesObj;
                if (root != null && root.TryGetValue("choices", out choicesObj))
                {
                    var choices = choicesObj as object[];
                    if (choices != null && choices.Length > 0)
                    {
                        var c0 = choices[0] as Dictionary<string, object>;
                        object msgObj;
                        if (c0 != null && c0.TryGetValue("message", out msgObj))
                        {
                            var msg = msgObj as Dictionary<string, object>;
                            object content;
                            if (msg != null && msg.TryGetValue("content", out content) && content != null)
                                return StripThinkTags(content.ToString());
                        }
                    }
                }
            }
        }
        catch (WebException wex) { throw DescribeHttpFailure(wex, isLocal, cfg.OpenAiModel); }
        finally { UnregisterActiveRequest(req); }
        return "";
    }

    public static string CallOpenAiProofread(List<string> lines, string sceneHint, TranslatorConfig cfg, Dictionary<string, string> glossary, Func<bool> isCancelled)
    {
        if (isCancelled != null && isCancelled()) return "";
        string endpoint = cfg.OpenAiBaseUrl.TrimEnd('/');
        if (!endpoint.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase))
            endpoint += "/chat/completions";

        var sys = new StringBuilder();
        sys.Append("你是资深日系视觉小说与游戏本地化总校对。下面每行都带有 ⟦Hxxx⟧ 编号，以及【原文】【旧机翻】【上下文提示】。");
        sys.Append("请结合同一场景的前后文、语气、人称（你/我/他/她）与日文口语习惯，修正旧机翻中的错译、直译和前言不搭后语问题，输出自然、准确、贴合角色口吻的简体中文终稿。");
        sys.Append("严格规则：1) 逐条输出 `⟦Hxxx⟧ 修正后的中文`，严格保留原编号与行数，不要漏行也不要合并；2) 原样保留所有 ⟦Pn⟧ 占位符、富文本标签和符号；3) 不要输出任何解释、不要重复原文或上下文标记，每行只保留 `⟦Hxxx⟧ 最终中文译文`。");
        if (!string.IsNullOrWhiteSpace(sceneHint)) sys.Append(" 当前场景：").Append(sceneHint).Append("。");
        if (glossary != null && glossary.Count > 0)
        {
            sys.Append(" 术语参考：");
            int c = 0;
            foreach (var kv in glossary)
            {
                if (c++ >= 30) break;
                sys.Append(kv.Key).Append("=").Append(kv.Value).Append("；");
            }
        }

        string userBody = string.Join("\n", lines.ToArray());
        bool isLocal = IsLocalEndpoint(endpoint);
        if (isLocal && endpoint.Contains("11434")) EnsureLocalOllamaReady(cfg, null);
        if (isLocal && cfg.DisableLocalThinking) userBody += "\n/no_think";

        var payload = new Dictionary<string, object>
        {
            { "model", cfg.OpenAiModel },
            { "temperature", 0.15 },
            { "messages", new object[]
                {
                    new Dictionary<string, object> { { "role", "system" }, { "content", sys.ToString() } },
                    new Dictionary<string, object> { { "role", "user" }, { "content", userBody } }
                }
            }
        };
        if (isLocal && cfg.DisableLocalThinking) payload["think"] = false;
        // deepseek-v4 系列默认会额外输出 reasoning_content，白白多花一倍 token 与等待时间；
        // 实测该端点支持 enable_thinking=false（关闭后 reasoning_len=0，译文正常）。仅对 deepseek-v4* 生效，不影响其他云端模型。
        bool sendNoThink = !isLocal && cfg.OpenAiModel != null
            && cfg.OpenAiModel.TrimStart().StartsWith("deepseek-v4", StringComparison.OrdinalIgnoreCase);
        if (sendNoThink) payload["enable_thinking"] = false;

        var ser = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        byte[] body = Encoding.UTF8.GetBytes(ser.Serialize(payload));

        var req = (HttpWebRequest)WebRequest.Create(endpoint);
        req.Method = "POST";
        req.ContentType = "application/json; charset=utf-8";
        if (isLocal) req.Proxy = null;
        req.Timeout = isLocal ? 120000 : 45000;
        req.ReadWriteTimeout = isLocal ? 120000 : 45000;
        if (!string.IsNullOrWhiteSpace(cfg.OpenAiApiKey))
            req.Headers["Authorization"] = "Bearer " + cfg.OpenAiApiKey.Trim();

        RegisterActiveRequest(req);
        try
        {
            using (var st = req.GetRequestStream()) st.Write(body, 0, body.Length);
            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
            {
                string json = sr.ReadToEnd();
                var root = ser.DeserializeObject(json) as Dictionary<string, object>;
                object choicesObj;
                if (root != null && root.TryGetValue("choices", out choicesObj))
                {
                    var choices = choicesObj as object[];
                    if (choices != null && choices.Length > 0)
                    {
                        var c0 = choices[0] as Dictionary<string, object>;
                        object msgObj;
                        if (c0 != null && c0.TryGetValue("message", out msgObj))
                        {
                            var msg = msgObj as Dictionary<string, object>;
                            object content;
                            if (msg != null && msg.TryGetValue("content", out content) && content != null)
                                return StripThinkTags(content.ToString());
                        }
                    }
                }
            }
        }
        catch (WebException wex) { throw DescribeHttpFailure(wex, isLocal, cfg.OpenAiModel); }
        finally { UnregisterActiveRequest(req); }
        return "";
    }

    static Dictionary<string, string> ProofreadBatchWithBisect(
        List<TextEntry> batch,
        Dictionary<string, string> glossary,
        Func<List<string>, string, string> rawProofreader,
        Func<List<string>, string, string> localFallbackProofreader,
        Func<bool> isCancelled)
    {
        var output = new Dictionary<string, string>(StringComparer.Ordinal);
        if (batch == null || batch.Count == 0 || (isCancelled != null && isCancelled())) return output;

        var protectedList = new List<ProtectedText>(batch.Count);
        var promptLines = new List<string>(batch.Count);
        for (int i = 0; i < batch.Count; i++)
        {
            var e = batch[i];
            var pt = PlaceholderProtector.Protect(e.Original);
            if (glossary != null && glossary.Count > 0)
                GlossaryStore.ApplyGlossaryMasks(pt.Masked, glossary, pt);
            protectedList.Add(pt);

            string ctx = " | 角色:" + e.Speaker + " | 上下文:" + e.Context;
            string oldTr = (e.Translation ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
            string reason = string.IsNullOrWhiteSpace(e.ReviewNote) ? "" : (" | 问题:" + e.ReviewNote);
            promptLines.Add("⟦H" + i.ToString("D3") + "⟧ 原文:" + pt.Masked + " || 旧机翻:" + oldTr + ctx + reason);
        }

        string sceneHint = batch[0].File ?? "";
        string raw = "";
        try
        {
            raw = rawProofreader(promptLines, sceneHint);
        }
        catch
        {
            // HTTP 400 content filter or batch error: bisect first to rescue all clean lines via fast cloud API
            if (batch.Count > 1 && (isCancelled == null || !isCancelled()))
            {
                int mid = batch.Count / 2;
                var left = ProofreadBatchWithBisect(batch.Take(mid).ToList(), glossary, rawProofreader, localFallbackProofreader, isCancelled);
                var right = ProofreadBatchWithBisect(batch.Skip(mid).ToList(), glossary, rawProofreader, localFallbackProofreader, isCancelled);
                foreach (var kv in left) output[kv.Key] = kv.Value;
                foreach (var kv in right) output[kv.Key] = kv.Value;
                return output;
            }
            // Single line rejected by cloud moderation -> seamlessly hand off to local uncensored API (e.g. Sakura 8B)!
            if (localFallbackProofreader != null && (isCancelled == null || !isCancelled()))
            {
                try { raw = localFallbackProofreader(promptLines, sceneHint); }
                catch { return output; }
            }
            else return output;
        }
        var parsed = ParseAnchoredOutput(raw, batch.Count);

        var missing = new List<TextEntry>();
        for (int i = 0; i < batch.Count; i++)
        {
            string val;
            if (parsed.TryGetValue(i, out val) && !string.IsNullOrWhiteSpace(val))
            {
                val = CleanPollutedTranslation(val, true);
                bool intact;
                string restored = PlaceholderProtector.Restore(val, protectedList[i], out intact);
                if (!string.IsNullOrWhiteSpace(restored) && intact && PlaceholderProtector.Valid(batch[i].Original, restored))
                {
                    output[batch[i].Original] = restored;
                    continue;
                }
            }
            missing.Add(batch[i]);
        }

        if (missing.Count > 0 && batch.Count > 1 && (isCancelled == null || !isCancelled()))
        {
            if (missing.Count == batch.Count)
            {
                int mid = batch.Count / 2;
                var left = ProofreadBatchWithBisect(batch.Take(mid).ToList(), glossary, rawProofreader, localFallbackProofreader, isCancelled);
                var right = ProofreadBatchWithBisect(batch.Skip(mid).ToList(), glossary, rawProofreader, localFallbackProofreader, isCancelled);
                foreach (var kv in left) output[kv.Key] = kv.Value;
                foreach (var kv in right) output[kv.Key] = kv.Value;
            }
            else
            {
                var retry = ProofreadBatchWithBisect(missing, glossary, rawProofreader, localFallbackProofreader, isCancelled);
                foreach (var kv in retry) output[kv.Key] = kv.Value;
            }
        }
        return output;
    }

    public static BatchRunProgress RunAiProofread(
        string root,
        bool isUnity,
        List<TextEntry> flaggedEntries,
        Dictionary<string, string> dict,
        Dictionary<string, string> reviewMap,
        TranslatorConfig cfg,
        Func<bool> isCancelled,
        Action<BatchRunProgress> onProgress,
        Func<List<string>, string, string> customProofreaderForTest = null,
        Func<List<string>, string, string> customLocalFallbackForTest = null)
    {
        var glossary = cfg.AutoUseGlossary ? GlossaryStore.Load(root) : new Dictionary<string, string>();
        var work = flaggedEntries.Where(e => e != null && !string.IsNullOrWhiteSpace(e.Original)).GroupBy(e => e.Original).Select(g => g.First()).ToList();
        var progress = new BatchRunProgress { TotalUnique = work.Count, PreviouslyDone = 0, ReviewCount = work.Count };
        if (work.Count == 0) { if (onProgress != null) onProgress(progress); return progress; }

        int batchLimit = cfg.UseLocalOnly ? Math.Max(2, Math.Min(40, cfg.LocalBatchMaxItems)) : Math.Max(4, Math.Min(20, cfg.BatchMaxItems));
        var batches = new List<List<TextEntry>>();
        var cur = new List<TextEntry>();
        string lastScene = null;
        foreach (var item in work)
        {
            bool sceneChanged = lastScene != null && !string.Equals(lastScene, item.File, StringComparison.Ordinal);
            if (cur.Count > 0 && (cur.Count >= batchLimit || (sceneChanged && cur.Count >= 6)))
            {
                batches.Add(cur);
                cur = new List<TextEntry>();
            }
            cur.Add(item);
            lastScene = item.File;
        }
        if (cur.Count > 0) batches.Add(cur);

        var localCfg = cfg.CreateLocalCallConfig();
        Func<List<string>, string, string> localCall = customLocalFallbackForTest ?? (cfg.HasLocalEndpoint ? (Func<List<string>, string, string>)((lines, scene) =>
        {
            if (isCancelled != null && isCancelled()) return "";
            lock (SharedLocalGpuLock) { return CallOpenAiProofread(lines, scene, localCfg, glossary, isCancelled); }
        }) : null);

        Func<List<string>, string, string> primaryCall = customProofreaderForTest ?? (cfg.UseLocalOnly
            ? (Func<List<string>, string, string>)((lines, scene) => { lock (SharedLocalGpuLock) { return CallOpenAiProofread(lines, scene, localCfg, glossary, isCancelled); } })
            : (Func<List<string>, string, string>)((lines, scene) => CallOpenAiProofread(lines, scene, cfg, glossary, isCancelled)));

        Func<List<string>, string, string> fallbackCall = cfg.UseLocalOnly ? null : localCall;

        int workers = customProofreaderForTest != null ? 1 : (cfg.UseLocalOnly ? Math.Max(1, Math.Min(4, cfg.LocalMaxConcurrency)) : Math.Min(Math.Max(1, cfg.MaxConcurrency), batches.Count));
        object sync = dict;
        int nextBatch = 0;

        Action loop = delegate
        {
            while (true)
            {
                if (isCancelled != null && isCancelled()) break;
                List<TextEntry> batch;
                lock (sync)
                {
                    if (nextBatch >= batches.Count) break;
                    batch = batches[nextBatch++];
                }
                try
                {
                    var fixedMap = ProofreadBatchWithBisect(batch, glossary, primaryCall, fallbackCall, isCancelled);
                    var toJournal = new List<Tuple<string, string, string>>();
                    int okCnt = 0, failCnt = 0;
                    lock (sync)
                    {
                        foreach (var e in batch)
                        {
                            string improved;
                            if (fixedMap.TryGetValue(e.Original, out improved) && !string.IsNullOrWhiteSpace(improved) && (!isUnity || Nani.Pair(e.Original, improved)))
                            {
                                dict[e.Original] = improved;
                                reviewMap.Remove(e.Original);
                                toJournal.Add(Tuple.Create(e.Original, improved, ""));
                                okCnt++;
                            }
                            else
                            {
                                // Keep original translation intact if model rejected/filtered this single line
                                reviewMap[e.Original] = "审核拦截(保留原译)";
                                failCnt++;
                            }
                        }
                        if (toJournal.Count > 0)
                            ResumeJournal.AppendBatch(root, isUnity, toJournal, "ai-proofread");
                        progress.SessionDone += batch.Count;
                        progress.SessionOk += okCnt;
                        progress.SessionFail += failCnt;
                        progress.ReviewCount = reviewMap.Count;
                        progress.CurrentScene = batch[0].File ?? "";
                    }
                    if (onProgress != null) onProgress(progress);
                    int waitMs = cfg.UseLocalOnly ? cfg.LocalRequestDelayMs : cfg.RequestDelayMs;
                    if (waitMs > 0 && customProofreaderForTest == null) SleepCancelable(waitMs, isCancelled);
                }
                catch (Exception ex)
                {
                    if (isCancelled != null && isCancelled())
                    {
                        // 用户主动停止：在途批次被中止属于正常现象，不计失败、不覆盖错误提示
                        break;
                    }
                    lock (sync)
                    {
                        progress.SessionDone += batch.Count;
                        progress.SessionFail += batch.Count;
                        progress.LastError = ex.Message;
                    }
                    if (onProgress != null) onProgress(progress);
                }
            }
        };

        if (workers == 1) loop();
        else
        {
            var threads = new Thread[workers];
            for (int i = 0; i < workers; i++) { threads[i] = new Thread(new ThreadStart(loop)) { IsBackground = true }; threads[i].Start(); }
            for (int i = 0; i < workers; i++) threads[i].Join();
        }

        progress.Cancelled = isCancelled != null && isCancelled();
        if (isUnity) { try { Nani.Save(root, dict); } catch { } }
        if (onProgress != null) onProgress(progress);
        return progress;
    }

    public static void SleepCancelable(int totalMs, Func<bool> isCancelled)
    {
        int waited = 0;
        while (waited < totalMs)
        {
            if (isCancelled != null && isCancelled()) return;
            int step = Math.Min(100, totalMs - waited);
            Thread.Sleep(step);
            waited += step;
        }
    }

    public static bool NeedsLlmForQuality(string s)
    {
        if (string.IsNullOrWhiteSpace(s)) return false;
        string t = s.Trim();
        // Long story lines, quoted dialogues, multi-clause sentences, or ambiguous short phrases -> LLM
        if (t.Length >= 15) return true;
        if (t.Contains("「") || t.Contains("『") || t.Contains("…") || t.Contains("……") || t.Contains("、") || t.Contains("。") || t.Contains("？") || t.Contains("?")) return true;
        if (t.Contains("いまだ") || t.Contains("今だ") || t.Contains("そっち") || t.Contains("こっち") || t.Contains("やめて") || t.Contains("いいよ") || t.Contains("だめ") || t.Contains("もう")) return true;
        return false;
    }

    static bool IsContentModerationError(Exception ex)
    {
        if (ex == null || string.IsNullOrEmpty(ex.Message)) return false;
        string m = ex.Message;
        return m.IndexOf("data_inspection_failed", StringComparison.OrdinalIgnoreCase) >= 0
            || m.IndexOf("inappropriate", StringComparison.OrdinalIgnoreCase) >= 0
            || m.IndexOf("HTTP 400", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    // Cloud-400 bisect rescue: splits poisoned batches on cloud down to <=6 items so 80%+ clean lines stay on fast cloud,
    // and hands ONLY the small poisoned sub-batch to the async local GPU queue without blocking cloud workers!
    static Dictionary<string, Tuple<string, string>> TranslateCloudWithBisectAndHandoff(
        List<TranslationBatchItem> batch,
        Dictionary<string, string> glossary,
        Func<List<string>, string, string> cloudCall,
        Action<List<TranslationBatchItem>, Exception> onHandoffToLocal,
        Func<bool> isCancelled)
    {
        var output = new Dictionary<string, Tuple<string, string>>(StringComparer.Ordinal);
        if (batch == null || batch.Count == 0 || (isCancelled != null && isCancelled())) return output;

        try
        {
            return TranslateBatchWithBisect(batch, glossary, cloudCall, isCancelled);
        }
        catch (Exception cloudEx)
        {
            if (isCancelled != null && isCancelled()) return output;
            if (IsContentModerationError(cloudEx) && batch.Count > 6)
            {
                int mid = batch.Count / 2;
                var left = TranslateCloudWithBisectAndHandoff(batch.Take(mid).ToList(), glossary, cloudCall, onHandoffToLocal, isCancelled);
                var right = TranslateCloudWithBisectAndHandoff(batch.Skip(mid).ToList(), glossary, cloudCall, onHandoffToLocal, isCancelled);
                foreach (var kv in left) output[kv.Key] = kv.Value;
                foreach (var kv in right) output[kv.Key] = kv.Value;
                return output;
            }
            if (onHandoffToLocal != null)
            {
                onHandoffToLocal(batch, cloudEx);
                return output;
            }
            throw;
        }
    }

    public static BatchRunProgress RunResumableTranslation(
        string root,
        bool isUnity,
        List<TextEntry> allEntries,
        Dictionary<string, string> dict,
        Dictionary<string, string> reviewMap,
        TranslatorConfig cfg,
        Func<bool> isCancelled,
        Action<BatchRunProgress> onProgress,
        Func<List<string>, string, string> customProviderForTest = null, bool repairOnly = false, int testWorkers = 1,
        Func<List<string>, string, string> customLocalForTest = null)
    {
        var glossary = cfg.AutoUseGlossary ? GlossaryStore.Load(root) : new Dictionary<string, string>();
        var candidates = new List<TranslationBatchItem>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        int totalUnique = 0;
        int alreadyDone = 0;
        var voices=new Dictionary<string,string>(StringComparer.Ordinal);

        foreach (var e in allEntries)
        {
            if (e == null || string.IsNullOrWhiteSpace(e.Original)) continue;
            bool translatable = isUnity ? Nani.Safe(e.Original) : ProjectScanner.ShouldTranslateText(e.Original);
            if (!translatable) continue;
            if (!seen.Add(e.Original)) continue;
            totalUnique++;

            string existing;
            if (dict.TryGetValue(e.Original, out existing) && !string.IsNullOrWhiteSpace(existing) && PlaceholderProtector.Valid(e.Original, existing) && (!isUnity || Nani.Pair(e.Original, existing)))
            {
                if(!string.IsNullOrWhiteSpace(e.Speaker)&&existing.Length<=100)
                    voices[e.Speaker]=existing.Replace("\n"," ").Replace("\r"," ");
                alreadyDone++;
                continue;
            }
            candidates.Add(new TranslationBatchItem
            {
                Original = e.Original,
                Scene = e.File ?? "",
                Speaker = e.Speaker ?? "",
                Context = (e.Context ?? "") + (!string.IsNullOrWhiteSpace(e.Speaker)&&voices.ContainsKey(e.Speaker)?" 同角色旧译："+voices[e.Speaker]:"")
            });
        }

        var progress = new BatchRunProgress
        {
            TotalUnique = totalUnique,
            PreviouslyDone = alreadyDone
        };

        if (candidates.Count == 0)
        {
            if (onProgress != null) onProgress(progress);
            return progress;
        }

        var batches = BuildSceneBatches(candidates, cfg.UseLocalOnly ? Math.Max(2, cfg.LocalBatchMaxItems) : cfg.BatchMaxItems, cfg.BatchMaxChars);
        string providerTag = customProviderForTest != null ? "test" : (cfg.UseLocalOnly ? "local" : (cfg.UseHybrid ? "hybrid" : (cfg.UseOpenAi ? "openai" : "google")));
        var recentByScene = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        object ctxSync = new object();
        var localCfg = cfg.CreateLocalCallConfig();
        Func<List<string>, string, string> rawTranslator = customProviderForTest ?? ((lines, scene) =>
        {
            if (isCancelled != null && isCancelled()) return "";
            bool hasKana = lines.Any(l => Regex.IsMatch(l, "[\u3040-\u30ff]"));
            string googleLang = hasKana ? "ja" : "auto";

            List<string> ctxSnap = null;
            lock (ctxSync)
            {
                List<string> prev;
                if (!string.IsNullOrEmpty(scene) && recentByScene.TryGetValue(scene.Split('\n')[0], out prev))
                    ctxSnap = new List<string>(prev);
            }

            if (cfg.UseLocalOnly)
            {
                lock (SharedLocalGpuLock) { return CallOpenAiCompatible(lines, scene, localCfg, glossary, isCancelled, ctxSnap); }
            }

            bool routeToLlm = cfg.UseOpenAi || (cfg.UseHybrid && lines.Any(l => NeedsLlmForQuality(ReAnchor.Replace(l ?? "", "").Trim())));
            if (routeToLlm)
            {
                try
                {
                    string llmOut = CallOpenAiCompatible(lines, scene, cfg, glossary, isCancelled, ctxSnap);
                    if (!string.IsNullOrWhiteSpace(llmOut)) return llmOut;
                }
                catch (Exception cloudEx)
                {
                    if (isCancelled != null && isCancelled()) return "";
                    // Cloud API rejected (e.g. 400 moderation) -> first try uncensored Local API (Sakura 8B) if enabled!
                    if (cfg.HasLocalEndpoint)
                    {
                        // 本地模型必须按 LocalBatchMaxItems 分块调用：整批丢过去会直接超时（实测 14 条 120 秒超时）。
                        // 输入已带 ⟦Hxxx⟧ 锚点，分块后把各块输出拼接即可，ParseAnchoredOutput 按锚点解析，跨块不受影响。
                        int chunk = Math.Max(1, cfg.LocalBatchMaxItems);
                        var sb = new StringBuilder();
                        string chunkErr = null;
                        for (int off = 0; off < lines.Count; off += chunk)
                        {
                            if (isCancelled != null && isCancelled()) return "";
                            var part = lines.GetRange(off, Math.Min(chunk, lines.Count - off));
                            try
                            {
                                string partOut;
                                lock (SharedLocalGpuLock) { partOut = CallOpenAiCompatible(part, scene, localCfg, glossary, isCancelled, ctxSnap); }
                                if (!string.IsNullOrWhiteSpace(partOut)) sb.Append(partOut).Append("\n");
                            }
                            catch (Exception pex) { if (chunkErr == null) chunkErr = pex.Message; }
                        }
                        string locOut = sb.ToString();
                        if (!string.IsNullOrWhiteSpace(locOut))
                        {
                            bool isContentModeration = cloudEx.Message != null && (
                                cloudEx.Message.IndexOf("data_inspection_failed", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                cloudEx.Message.IndexOf("inappropriate", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                cloudEx.Message.IndexOf("HTTP 400", StringComparison.OrdinalIgnoreCase) >= 0);
                            if (isContentModeration)
                                RaiseFallbackNotice("云端审核拦截敏感句，已自动转交本地无审查模型 " + cfg.LocalModel + " 处理（后续正常对白继续走高速云端）。");
                            else
                                RaiseFallbackNotice("云端接口失败（" + cloudEx.Message + "），已自动改用本地模型 " + cfg.LocalModel + " 兜底；本地每批只有 " + cfg.LocalBatchMaxItems + " 条且单并发，速度会明显变慢。请到「翻译引擎设置」检查云端模型名。");
                            return locOut;
                        }
                        RaiseFallbackNotice("云端被拒（" + cloudEx.Message + "），本地模型 " + cfg.LocalModel + " 兜底未产出译文"
                            + (chunkErr != null ? "（" + chunkErr + "）" : "（返回空）") + "。");
                    }
                    else
                    {
                        RaiseFallbackNotice("云端接口失败（" + cloudEx.Message + "），但未配置本地兜底端点。请到「翻译引擎设置」检查。");
                    }
                    if (!cfg.UseHybrid) throw;
                }
                if (cfg.UseHybrid)
                    return CallGoogleWithRetry(lines, googleLang, isCancelled);
            }
            return CallGoogleWithRetry(lines, googleLang, isCancelled);
        });

        int workers = customProviderForTest != null
            ? Math.Min(Math.Max(1, testWorkers), Math.Max(1, batches.Count))
            : (cfg.UseLocalOnly ? Math.Max(1, Math.Min(4, cfg.LocalMaxConcurrency)) : Math.Min(Math.Max(1, cfg.MaxConcurrency), batches.Count));

        object sync = dict;
        int nextBatch = 0;
        int consecutiveFailures = 0;
        bool abortedByLimit = false;
        var failedKeys = new List<string>();
        DateTime lastPeriodicFlush = DateTime.UtcNow;

        bool useDecoupledLocal = customLocalForTest != null
            || (customProviderForTest == null && !cfg.UseLocalOnly && cfg.HasLocalEndpoint && (cfg.UseOpenAi || cfg.UseHybrid));

        // Dedicated async local GPU queue so cloud workers NEVER stall waiting on SharedLocalGpuLock!
        var localQueue = new Queue<List<TranslationBatchItem>>();
        object localQueueLock = new object();
        var localSignal = new ManualResetEventSlim(false);
        bool cloudFinished = false;

        Action<List<TranslationBatchItem>, Exception> enqueueLocal = (subBatch, cloudEx) =>
        {
            if (subBatch == null || subBatch.Count == 0 || (isCancelled != null && isCancelled())) return;
            if (cloudEx != null)
            {
                if (IsContentModerationError(cloudEx))
                    RaiseFallbackNotice("云端审核拦截敏感句（已二分抢救正常句，仅 " + subBatch.Count + " 条敏感句异步交由本地 " + cfg.LocalModel + " 并行处理，云端不等待）。");
                else
                    RaiseFallbackNotice("云端接口异常（" + cloudEx.Message + "），已异步转交本地模型 " + cfg.LocalModel + " 兜底。");
            }
            lock (localQueueLock)
            {
                int chunk = Math.Max(1, cfg.LocalBatchMaxItems);
                for (int off = 0; off < subBatch.Count; off += chunk)
                    localQueue.Enqueue(subBatch.GetRange(off, Math.Min(chunk, subBatch.Count - off)));
                localSignal.Set();
            }
        };

        Action<List<TranslationBatchItem>, Dictionary<string, Tuple<string, string>>, string, int, bool> commitBatch = (batchItems, result, tag, bIdx, recordMisses) =>
        {
            var toJournal = new List<Tuple<string, string, string>>();
            int okInBatch = 0, failInBatch = 0;

            lock (sync)
            {
                foreach (var item in batchItems)
                {
                    Tuple<string, string> pair;
                    if (result.TryGetValue(item.Original, out pair) && !string.IsNullOrWhiteSpace(pair.Item1) && (!isUnity || Nani.Pair(item.Original, pair.Item1)))
                    {
                        dict[item.Original] = pair.Item1;
                        if (!string.IsNullOrWhiteSpace(pair.Item2)) reviewMap[item.Original] = pair.Item2;
                        else reviewMap.Remove(item.Original);
                        toJournal.Add(Tuple.Create(item.Original, pair.Item1, pair.Item2 ?? ""));
                        okInBatch++;
                    }
                    else if (recordMisses)
                    {
                        failInBatch++;
                        failedKeys.Add(item.Original);
                    }
                }

                if (toJournal.Count > 0 && batchItems.Count > 0 && !string.IsNullOrEmpty(batchItems[0].Scene))
                {
                    lock (ctxSync)
                    {
                        List<string> hist;
                        if (!recentByScene.TryGetValue(batchItems[0].Scene, out hist))
                        {
                            hist = new List<string>();
                            recentByScene[batchItems[0].Scene] = hist;
                        }
                        foreach (var tj in toJournal)
                        {
                            hist.Add(tj.Item1.Replace("\n", " ") + " => " + tj.Item2.Replace("\n", " "));
                            if (hist.Count > 4) hist.RemoveAt(0);
                        }
                    }
                }

                if (toJournal.Count > 0)
                {
                    ResumeJournal.AppendBatch(root, isUnity, toJournal, tag);
                    consecutiveFailures = 0;
                }
                else if (failInBatch > 0)
                {
                    consecutiveFailures++;
                    if (consecutiveFailures >= 5) abortedByLimit = true;
                }

                progress.SessionDone += okInBatch + failInBatch;
                progress.SessionOk += okInBatch;
                progress.SessionFail += failInBatch;
                progress.ReviewCount = reviewMap.Count;
                if (batchItems.Count > 0) progress.CurrentScene = batchItems[0].Scene;

                if (!repairOnly && isUnity && toJournal.Count > 0 && (DateTime.UtcNow - lastPeriodicFlush).TotalSeconds >= 8)
                {
                    lastPeriodicFlush = DateTime.UtcNow;
                    Nani.Save(root, dict);
                }

                if (!repairOnly) ResumeJournal.SaveCheckpoint(root, isUnity, new ResumeCheckpoint
                {
                    Engine = isUnity ? "unity-nani" : "generic",
                    TotalUnique = totalUnique,
                    TranslatedCount = alreadyDone + progress.SessionOk,
                    LastBatchIndex = bIdx + 1,
                    FailedCount = progress.SessionFail,
                    ReviewFlagCount = reviewMap.Count,
                    FailedKeys = failedKeys.Take(200).ToList()
                });
            }

            if (onProgress != null) onProgress(progress);
        };

        Func<List<string>, string, string> cloudOnlyTranslator = customProviderForTest ?? ((lines, scene) =>
        {
            if (isCancelled != null && isCancelled()) return "";
            bool hasKana = lines.Any(l => Regex.IsMatch(l, "[\u3040-\u30ff]"));
            string googleLang = hasKana ? "ja" : "auto";
            List<string> ctxSnap = null;
            lock (ctxSync)
            {
                List<string> prev;
                if (!string.IsNullOrEmpty(scene) && recentByScene.TryGetValue(scene.Split('\n')[0], out prev))
                    ctxSnap = new List<string>(prev);
            }
            bool routeToLlm = cfg.UseOpenAi || (cfg.UseHybrid && lines.Any(l => NeedsLlmForQuality(ReAnchor.Replace(l ?? "", "").Trim())));
            if (routeToLlm) return CallOpenAiCompatible(lines, scene, cfg, glossary, isCancelled, ctxSnap);
            return CallGoogleWithRetry(lines, googleLang, isCancelled);
        });

        Func<List<string>, string, string> localOnlyTranslator = customLocalForTest ?? ((lines, scene) =>
        {
            if (isCancelled != null && isCancelled()) return "";
            List<string> ctxSnap = null;
            lock (ctxSync)
            {
                List<string> prev;
                if (!string.IsNullOrEmpty(scene) && recentByScene.TryGetValue(scene.Split('\n')[0], out prev))
                    ctxSnap = new List<string>(prev);
            }
            lock (SharedLocalGpuLock) { return CallOpenAiCompatible(lines, scene, localCfg, glossary, isCancelled, ctxSnap); }
        });

        Thread localConsumer = null;
        if (useDecoupledLocal)
        {
            localConsumer = new Thread((ThreadStart)delegate
            {
                while (true)
                {
                    if (isCancelled != null && isCancelled()) break;
                    List<TranslationBatchItem> sub = null;
                    lock (localQueueLock)
                    {
                        if (localQueue.Count > 0) sub = localQueue.Dequeue();
                        else if (cloudFinished) break;
                        else localSignal.Reset();
                    }
                    if (sub == null)
                    {
                        localSignal.Wait(250);
                        continue;
                    }
                    try
                    {
                        var locRes = TranslateBatchWithBisect(sub, glossary, localOnlyTranslator, isCancelled);
                        commitBatch(sub, locRes, "local", nextBatch, true);
                    }
                    catch (Exception lex)
                    {
                        if (isCancelled != null && isCancelled()) break;
                        if (cfg.UseHybrid && customLocalForTest == null)
                        {
                            try
                            {
                                var gRes = TranslateBatchWithBisect(sub, glossary, (ls, sc) => CallGoogleWithRetry(ls, ls.Any(l => Regex.IsMatch(l, "[\u3040-\u30ff]")) ? "ja" : "auto", isCancelled), isCancelled);
                                commitBatch(sub, gRes, "google", nextBatch, true);
                                continue;
                            }
                            catch { }
                        }
                        lock (sync)
                        {
                            progress.SessionDone += sub.Count;
                            progress.SessionFail += sub.Count;
                            progress.LastError = lex.Message;
                            foreach (var item in sub) failedKeys.Add(item.Original);
                        }
                        if (onProgress != null) onProgress(progress);
                    }
                    if (cfg.LocalRequestDelayMs > 0) SleepCancelable(cfg.LocalRequestDelayMs, isCancelled);
                }
            }) { IsBackground = true };
            localConsumer.Start();
        }

        Action workerLoop = delegate
        {
            while (true)
            {
                if (isCancelled != null && isCancelled()) break;
                int batchIdx;
                List<TranslationBatchItem> batch;
                lock (sync)
                {
                    if (abortedByLimit || nextBatch >= batches.Count) break;
                    batchIdx = nextBatch++;
                    batch = batches[batchIdx];
                }

                try
                {
                    if (useDecoupledLocal)
                    {
                        var handedOff = new HashSet<string>(StringComparer.Ordinal);
                        var result = TranslateCloudWithBisectAndHandoff(batch, glossary, cloudOnlyTranslator, (sub, ex) =>
                        {
                            foreach (var si in sub) handedOff.Add(si.Original);
                            enqueueLocal(sub, ex);
                        }, isCancelled);
                        var cloudResolved = batch.Where(it => !handedOff.Contains(it.Original)).ToList();
                        if (cloudResolved.Count > 0) commitBatch(cloudResolved, result, providerTag, batchIdx, true);
                    }
                    else
                    {
                        var result = TranslateBatchWithBisect(batch, glossary, rawTranslator, isCancelled);
                        commitBatch(batch, result, providerTag, batchIdx, true);
                    }
                    int delay = cfg.UseLocalOnly ? cfg.LocalRequestDelayMs : cfg.RequestDelayMs;
                    if (delay > 0) SleepCancelable(delay, isCancelled);
                }
                catch (Exception ex)
                {
                    if (isCancelled != null && isCancelled()) break;
                    lock (sync)
                    {
                        progress.SessionDone += batch.Count;
                        progress.SessionFail += batch.Count;
                        progress.LastError = ex.Message;
                        foreach (var item in batch) failedKeys.Add(item.Original);
                        consecutiveFailures++;
                        if (consecutiveFailures >= 4) abortedByLimit = true;
                        if(!repairOnly) ResumeJournal.SaveCheckpoint(root, isUnity, new ResumeCheckpoint
                        {
                            Engine = isUnity ? "unity-nani" : "generic",
                            TotalUnique = totalUnique,
                            TranslatedCount = alreadyDone + progress.SessionOk,
                            LastBatchIndex = batchIdx,
                            FailedCount = progress.SessionFail,
                            ReviewFlagCount = reviewMap.Count,
                            FailedKeys = failedKeys.Take(200).ToList()
                        });
                    }
                    if (onProgress != null) onProgress(progress);
                }
            }
        };

        if (workers == 1)
        {
            workerLoop();
        }
        else
        {
            var threads = new Thread[workers];
            for (int i = 0; i < workers; i++)
            {
                threads[i] = new Thread(new ThreadStart(workerLoop)) { IsBackground = true };
                threads[i].Start();
            }
            for (int i = 0; i < workers; i++) threads[i].Join();
        }

        if (localConsumer != null)
        {
            lock (localQueueLock) { cloudFinished = true; localSignal.Set(); }
            localConsumer.Join();
        }
        try { localSignal.Dispose(); } catch { }

        progress.Cancelled = isCancelled != null && isCancelled();
        if (isUnity && !repairOnly)
        {
            try { Nani.Save(root, dict); } catch { }
        }
        if (onProgress != null) onProgress(progress);
        return progress;
    }
}
