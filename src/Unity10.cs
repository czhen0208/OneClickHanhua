using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

static class XUnityCodec
{
    public static string Escape(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var sb = new StringBuilder(s.Length + 8);
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c == '\\') sb.Append("\\\\");
            else if (c == '=') sb.Append("\\=");
            else if (c == '\r')
            {
                if (i + 1 < s.Length && s[i + 1] == '\n') i++;
                sb.Append("\\n");
            }
            else if (c == '\n') sb.Append("\\n");
            else sb.Append(c);
        }
        return sb.ToString();
    }

    public static string Unescape(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var sb = new StringBuilder(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c == '\\' && i + 1 < s.Length)
            {
                char n = s[i + 1];
                if (n == 'n') { sb.Append('\n'); i++; continue; }
                if (n == 'r') { sb.Append('\r'); i++; continue; }
                if (n == '=') { sb.Append('='); i++; continue; }
                if (n == '\\') { sb.Append('\\'); i++; continue; }
            }
            sb.Append(c);
        }
        return sb.ToString();
    }

    public static bool TrySplitPair(string line, out string key, out string value)
    {
        key = "";
        value = "";
        if (string.IsNullOrWhiteSpace(line)) return false;
        string trimmed = line.TrimStart();
        if (trimmed.StartsWith("//", StringComparison.Ordinal) || trimmed.StartsWith("#", StringComparison.Ordinal))
            return false;
        if (trimmed.StartsWith("sr:", StringComparison.OrdinalIgnoreCase) || trimmed.StartsWith("r:", StringComparison.OrdinalIgnoreCase))
            return false;

        int split = -1;
        bool escaped = false;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (escaped) { escaped = false; continue; }
            if (c == '\\') { escaped = true; continue; }
            if (c == '=') { split = i; break; }
        }
        if (split < 1) return false;
        key = Unescape(line.Substring(0, split));
        value = Unescape(line.Substring(split + 1));
        return !string.IsNullOrWhiteSpace(key);
    }
}

sealed class UnityLaunchPlan
{
    public string ExePath { get; set; }
    public string WorkingDirectory { get; set; }
    public bool UsedAsciiProxy { get; set; }
    public string ProxyDir { get; set; }
    public string Note { get; set; }
    public string Warning { get; set; }
}

sealed class UnityDiagnosticReport
{
    public bool IsUnity { get; set; }
    public bool IsMonoX64 { get; set; }
    public bool IsNaninovel { get; set; }
    public bool HasNonAsciiPath { get; set; }
    public bool HasNonAsciiExe { get; set; }
    public string InstallMode { get; set; }
    public string ExeName { get; set; }
    public string RecommendedTmpFont { get; set; }
    public int StoryEntryCount { get; set; }
    public int AutoGenEntryCount { get; set; }
    public bool HasLogFile { get; set; }
    public bool PluginLoadedInLog { get; set; }
    public int CodeBaseErrorCount { get; set; }
    public int TmpHookFailureCount { get; set; }
    public int FontErrorCount { get; set; }
    public bool HideManagerReady { get; set; }
    public bool TmpFallbackFontReady { get; set; }
    public bool VirtualSetterRuleReady { get; set; }
    public List<string> Issues { get; set; }
    public List<string> Suggestions { get; set; }
    public List<string> LogHighlights { get; set; }

    public UnityDiagnosticReport()
    {
        InstallMode = "none";
        Issues = new List<string>();
        Suggestions = new List<string>();
        LogHighlights = new List<string>();
    }

    public string FormatText()
    {
        var sb = new StringBuilder();
        sb.AppendLine("=== Unity / XUnity 后台诊断报告 ===");
        sb.AppendLine("引擎状态: " + (IsUnity ? (IsMonoX64 ? "Unity Mono x64" : "非 Mono x64 Unity") : "非 Unity 目录") + (IsNaninovel ? " (检测到 Naninovel)" : ""));
        if (!string.IsNullOrEmpty(ExeName)) sb.AppendLine("游戏程序: " + ExeName);
        sb.AppendLine("插件模式: " + (InstallMode == "owned" ? "本工具安装 (10.0+)" : InstallMode == "coexist" ? "无损共存模式" : InstallMode == "external" ? "已检测到外部 BepInEx/XUnity" : InstallMode == "conflict" ? "存在未知 winhttp.dll 冲突" : "未安装"));
        sb.AppendLine("路径检查: " + (HasNonAsciiPath || HasNonAsciiExe ? "含非ASCII或特殊符号（易触发 get_code_base 反射异常）" : "纯 ASCII 安全路径"));
        sb.AppendLine("配置检查: HideManager=" + (HideManagerReady ? "是" : "否") + " | TMP回退字体=" + (TmpFallbackFontReady ? "是" : "否") + " | 虚方法兼容=" + (VirtualSetterRuleReady ? "是" : "否") + " | 推荐TMP字体=" + RecommendedTmpFont);
        sb.AppendLine("词典条目: Hanhua10-Story=" + StoryEntryCount + " 条 | _AutoGenerated=" + AutoGenEntryCount + " 条");
        if (HasLogFile)
        {
            sb.AppendLine("日志状态: 已读取 BepInEx/LogOutput.log | 插件加载=" + (PluginLoadedInLog ? "是" : "未确认") + " | get_code_base异常=" + CodeBaseErrorCount + " | TMP钩子告警=" + TmpHookFailureCount + " | 字体告警=" + FontErrorCount);
        }
        else
        {
            sb.AppendLine("日志状态: 尚未生成 BepInEx/LogOutput.log（启动一次游戏后会自动生成）");
        }
        if (Issues.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("【发现的问题】");
            foreach (string s in Issues) sb.AppendLine(" - " + s);
        }
        if (Suggestions.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("【建议处理】");
            foreach (string s in Suggestions) sb.AppendLine(" - " + s);
        }
        if (LogHighlights.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("【关键日志摘录】");
            foreach (string s in LogHighlights.Take(12)) sb.AppendLine(" > " + s);
        }
        return sb.ToString().TrimEnd();
    }
}

static class Unity10
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CreateHardLinkW(string lpFileName, string lpExistingFileName, IntPtr lpSecurityAttributes);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr CreateFileW(string lpFileName, uint dwDesiredAccess, uint dwShareMode, IntPtr lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool DeviceIoControl(IntPtr hDevice, uint dwIoControlCode, byte[] lpInBuffer, int nInBufferSize, IntPtr lpOutBuffer, int nOutBufferSize, out uint lpBytesReturned, IntPtr lpOverlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool CloseHandle(IntPtr hObject);

    public static bool Is(string root)
    {
        return !string.IsNullOrWhiteSpace(root) && Directory.Exists(root) && File.Exists(Path.Combine(root, "UnityPlayer.dll"));
    }

    public static string DataDir(string root)
    {
        if (!Directory.Exists(root)) return null;
        try
        {
            var dirs = Directory.GetDirectories(root, "*_Data", SearchOption.TopDirectoryOnly);
            string mono = dirs.FirstOrDefault(d => Directory.Exists(Path.Combine(d, "Managed")));
            if (mono != null) return mono;
            return dirs.FirstOrDefault();
        }
        catch { return null; }
    }

    public static string Exe(string root)
    {
        if (!Directory.Exists(root)) return null;
        try
        {
            var exes = Directory.GetFiles(root, "*.exe", SearchOption.TopDirectoryOnly);
            string monoExe = exes.FirstOrDefault(f => Directory.Exists(Path.Combine(root, Path.GetFileNameWithoutExtension(f) + "_Data", "Managed")));
            if (monoExe != null) return monoExe;
            string paired = exes.FirstOrDefault(f => Directory.Exists(Path.Combine(root, Path.GetFileNameWithoutExtension(f) + "_Data")));
            if (paired != null) return paired;
            // Fallback for renamed launchers (e.g. "点我开始游戏.exe" paired with "<GameName>_Data")
            if (DataDir(root) != null)
            {
                return exes.FirstOrDefault(f =>
                {
                    string n = Path.GetFileName(f).ToLowerInvariant();
                    return !n.Contains("crashhandler") && !n.StartsWith("unins") && !n.StartsWith("setup");
                });
            }
            return null;
        }
        catch { return null; }
    }

    public static bool IsMonoX64(string root, out string reason)
    {
        reason = "";
        string exe = Exe(root);
        string dataDir = DataDir(root);
        if (exe == null || dataDir == null) { reason = "未找到对应的 Unity 主程序与 _Data 目录。"; return false; }
        if (File.Exists(Path.Combine(root, "GameAssembly.dll"))) { reason = "检测到 IL2CPP (GameAssembly.dll)，当前内嵌组件仅支持 Unity Mono x64。"; return false; }
        if (!Directory.Exists(Path.Combine(root, "MonoBleedingEdge")) && !Directory.Exists(Path.Combine(dataDir, "Managed")))
        {
            reason = "未检测到 MonoBleedingEdge/Managed，仅支持 Unity Mono x64。";
            return false;
        }
        try
        {
            using (var br = new BinaryReader(File.OpenRead(exe)))
            {
                if (br.BaseStream.Length < 128) { reason = "主程序文件异常。"; return false; }
                br.BaseStream.Position = 60;
                int peOffset = br.ReadInt32();
                if (peOffset < 0 || peOffset + 8 > br.BaseStream.Length) { reason = "无效 PE 文件头。"; return false; }
                br.BaseStream.Position = peOffset;
                if (br.ReadUInt32() != 0x00004550) { reason = "无效 PE 签名。"; return false; }
                ushort machine = br.ReadUInt16();
                if (machine != 0x8664) { reason = "检测到 32 位 (x86) 程序，需要 x64 Unity Mono 游戏。"; return false; }
            }
            return true;
        }
        catch (Exception ex) { reason = "读取 EXE 架构失败：" + ex.Message; return false; }
    }

    public static bool IsNaninovel(string root)
    {
        string exe = Exe(root);
        if (exe == null) return false;
        string managed = Path.Combine(root, Path.GetFileNameWithoutExtension(exe) + "_Data", "Managed");
        try { return Directory.Exists(managed) && Directory.GetFiles(managed, "*Naninovel*.dll").Any(); }
        catch { return false; }
    }

    public static bool HasProblematicChars(string text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c > 127) return true;
            if (c == '&' || c == '#' || c == '%' || c == ';' || c == '?') return true;
        }
        return false;
    }

    public static bool NeedsAsciiLaunch(string root, string exePath)
    {
        return HasProblematicChars(root) || HasProblematicChars(Path.GetFileName(exePath ?? ""));
    }

    public static string DetectRecommendedTmpFont(string root)
    {
        try
        {
            var candidates = new List<string>();
            if (Directory.Exists(root)) candidates.AddRange(Directory.GetFiles(root, "*sdf*", SearchOption.TopDirectoryOnly));
            string plugins = Path.Combine(root, "BepInEx", "plugins");
            if (Directory.Exists(plugins)) candidates.AddRange(Directory.GetFiles(plugins, "*sdf*", SearchOption.TopDirectoryOnly));
            string asset = candidates.FirstOrDefault(f =>
            {
                string n = Path.GetFileName(f).ToLowerInvariant();
                return !n.EndsWith(".dll") && !n.EndsWith(".txt") && !n.EndsWith(".meta") && !n.EndsWith(".zip");
            });
            if (!string.IsNullOrEmpty(asset)) return Path.GetFileName(asset);
        }
        catch { }

        string fontsDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Fonts");
        if (File.Exists(Path.Combine(fontsDir, "msyh.ttc")) || File.Exists(Path.Combine(fontsDir, "msyh.ttf"))) return "Microsoft YaHei";
        if (File.Exists(Path.Combine(fontsDir, "simhei.ttf"))) return "SimHei";
        if (File.Exists(Path.Combine(fontsDir, "simsun.ttc"))) return "SimSun";
        return "Microsoft YaHei";
    }

    static void CheckPath(string root,string path)
    {
        string basePath=Path.GetFullPath(root).TrimEnd('\\')+"\\";
        string full=Path.GetFullPath(path);
        if(!full.StartsWith(basePath,StringComparison.OrdinalIgnoreCase)) throw new IOException("路径超出游戏目录");
        string current=basePath;
        foreach(string part in full.Substring(basePath.Length).Split('\\')){
            current=Path.Combine(current,part);
            if((Directory.Exists(current)||File.Exists(current)) && (File.GetAttributes(current)&FileAttributes.ReparsePoint)!=0)
                throw new IOException("跳过链接，已停止修改："+current);
        }
    }

    static string Digest(string file){
        using(var h=System.Security.Cryptography.SHA256.Create())
        using(var f=File.OpenRead(file)) return Convert.ToBase64String(h.ComputeHash(f));
    }

    public static void Commit(string root,string temp,string path){
        CheckPath(root,path);
        string mode=DetectInstallMode(root);
        if(mode!="coexist" && mode!="external"){
            if(File.Exists(path)) File.Replace(temp,path,null); else File.Move(temp,path);
            return;
        }
        string dir=Path.Combine(root,".hanhua102",Path.GetFileName(path));
        CheckPath(root,dir);
        Directory.CreateDirectory(dir);
        string original=Path.Combine(dir,"original"), absent=Path.Combine(dir,"absent"), last=Path.Combine(dir,"last");
        if(!File.Exists(original)&&!File.Exists(absent)){
            if(File.Exists(path)) File.Copy(path,original); else File.WriteAllText(absent,"");
        }
        string hash=Digest(temp);
        if(File.Exists(path)){
            bool changed=File.Exists(last)&&Digest(path)!=File.ReadAllText(last);
            File.Replace(temp,path,changed?Path.Combine(dir,Guid.NewGuid().ToString("N")+".bak"):null);
        }
        else File.Move(temp,path);
        File.WriteAllText(last,hash);
    }

    static void RestoreTracked(string root,string archive){
        string dir=Path.Combine(root,".hanhua102");
        CheckPath(root,dir);
        if(!Directory.Exists(dir)) return;
        foreach(string name in new[]{"AutoTranslatorConfig.ini","BepInEx.cfg","Hanhua10-Story.txt","Hanhua10-UI.txt","HanhuaCache.txt","_AutoGeneratedTranslations.txt"}){
            string sub=Path.Combine(dir,name),last=Path.Combine(sub,"last"),original=Path.Combine(sub,"original");
            string file=Path.Combine(root,"BepInEx",name.EndsWith(".txt")?@"Translation\zh-CN\Text":"config",name);
            CheckPath(root,file); CheckPath(root,last); CheckPath(root,original);
            if(!File.Exists(last)||!File.Exists(file)||Digest(file)!=File.ReadAllText(last)) continue;
            string dest=Path.Combine(archive,name);
            if(File.Exists(original)){
                string tmp=file+"."+Guid.NewGuid().ToString("N");
                File.Copy(original,tmp);
                File.Replace(tmp,file,dest);
            }else if(File.Exists(Path.Combine(sub,"absent"))) File.Move(file,dest);
        }
        Directory.Move(dir,Path.Combine(archive,"history"));
    }

    public static void CheckPlugins(string root){
        if(DetectInstallMode(root)=="conflict") throw new IOException("检测到未知加载器，已停止。");
        string plugins=Path.Combine(root,"BepInEx","plugins");
        CheckPath(root,plugins);
        if(!Directory.Exists(plugins)) return;
        var dirs=new Stack<string>();dirs.Push(plugins);
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while(dirs.Count>0){
            string d=dirs.Pop();
            foreach(string sub in Directory.GetDirectories(d)){CheckPath(root,sub);dirs.Push(sub);}
            foreach(string file in Directory.GetFiles(d,"XUnity.AutoTranslator.Plugin.Core.dll"))
                if(!seen.Add(Path.GetFileName(file))) throw new IOException("发现重复翻译插件："+file);
        }
    }

    static string StampPath(string root) { return Path.Combine(root, "BepInEx", "Hanhua10.txt"); }

    static Dictionary<string, string> ReadStamp(string root)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string p = StampPath(root);
        if (!File.Exists(p)) return map;
        try
        {
            string[] lines = File.ReadAllLines(p, Encoding.UTF8);
            if (lines.Length == 1 && !lines[0].Contains("="))
            {
                map["exe"] = lines[0].Trim();
                map["mode"] = "owned";
                return map;
            }
            foreach (string line in lines)
            {
                int idx = line.IndexOf('=');
                if (idx <= 0) continue;
                map[line.Substring(0, idx).Trim()] = line.Substring(idx + 1).Trim();
            }
        }
        catch { }
        return map;
    }

    static void WriteStamp(string root, Dictionary<string, string> meta)
    {
        string p = StampPath(root);
        Directory.CreateDirectory(Path.GetDirectoryName(p));
        string tmp=p+"."+Guid.NewGuid().ToString("N");
        File.WriteAllLines(tmp, meta.Select(kv => kv.Key + "=" + kv.Value), new UTF8Encoding(false));
        if(File.Exists(p)) File.Replace(tmp,p,null); else File.Move(tmp,p);
    }

    static string DetectInstallMode(string root)
    {
        var stamp = ReadStamp(root);
        if (stamp.ContainsKey("mode")) return stamp["mode"];
        bool hasBep = Directory.Exists(Path.Combine(root, "BepInEx"));
        bool hasWinhttp = File.Exists(Path.Combine(root, "winhttp.dll"));
        bool hasDoorstop = File.Exists(Path.Combine(root, "doorstop_config.ini"));
        if (hasBep) return "external";
        if (hasWinhttp || hasDoorstop) return "conflict";
        return "none";
    }

    public static string Change(string root, bool remove, Dictionary<string, string> dict)
    {
        return Change(root, remove, dict, false);
    }

    public static string Change(string root, bool remove, Dictionary<string, string> dict, bool forceMonoModHooks)
    {
        string reason;
        if (!IsMonoX64(root, out reason)) throw new Exception(reason);
        string exe = Exe(root);
        string exeName = Path.GetFileName(exe);
        string mode = DetectInstallMode(root);
        var stamp = ReadStamp(root);
        string[] names = { "BepInEx", ".doorstop_version", "doorstop_config.ini", "winhttp.dll" };

        CheckPath(root,StampPath(root));
        if (remove)
        {
            if (mode == "none") throw new Exception("未检测到本工具安装的 XUnity。");
            if (mode == "external" || mode == "conflict")
                throw new Exception("当前 BepInEx/加载器非本工具安装，已阻止卸载，避免影响其他插件。");

            CleanupAsciiProxy(root, null);

            if (string.Equals(mode, "coexist", StringComparison.OrdinalIgnoreCase))
            {
                int removed = 0;
                string archive=Path.Combine(root,"汉化备份-"+Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(archive);
                RestoreTracked(root,archive);
                string addedList;
                if (stamp.TryGetValue("added_files", out addedList) && !string.IsNullOrWhiteSpace(addedList))
                {
                    foreach (string rel in addedList.Split('|'))
                    {
                        if (string.IsNullOrWhiteSpace(rel)) continue;
                        string full = Path.GetFullPath(Path.Combine(root, rel));
                        if (!full.StartsWith(Path.GetFullPath(root) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) continue;
                        CheckPath(root,full);
                        if (!rel.StartsWith(@"BepInEx\plugins\",StringComparison.OrdinalIgnoreCase) || rel.Contains("..")) continue;
                        if(File.Exists(full)){
                            string dest=Path.Combine(archive,rel);
                            Directory.CreateDirectory(Path.GetDirectoryName(dest));
                            File.Move(full,dest);removed++;
                        }
                    }
                }
                if (File.Exists(StampPath(root))) File.Delete(StampPath(root));
                return "已退出共存模式：清理本工具词典与新增项（" + removed + " 个），保留后续修改。备份："+archive;
            }

            string bepDir = Path.Combine(root, "BepInEx");
            if (Directory.Exists(bepDir) && new DirectoryInfo(bepDir).Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new Exception("检测到 BepInEx 为目录链接，已停止卸载。");

            string backup = Path.Combine(root, "汉化备份-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N").Substring(0, 6));
            Directory.CreateDirectory(backup);
            var moved = new Stack<string>();
            try
            {
                foreach (var n in names)
                {
                    string src = Path.Combine(root, n);
                    if (!File.Exists(src) && !Directory.Exists(src)) continue;
                    MoveEntry(root, backup, n);
                    moved.Push(n);
                }
            }
            catch
            {
                while (moved.Count > 0) MoveEntry(backup, root, moved.Pop());
                throw;
            }
            return "插件已移至备份目录：" + backup;
        }

        CheckPlugins(root);
        // Install or update
        if (mode == "conflict")
            throw new Exception("检测到目录存在非 BepInEx 的 winhttp.dll/doorstop_config.ini，已停止安装，避免覆盖其他补丁。");

        string tmpFont = DetectRecommendedTmpFont(root);
        bool isNani = IsNaninovel(root);

        if (mode == "owned")
        {
            ApplyRecommendedConfigs(root, tmpFont, isNani, forceMonoModHooks, false);
            int written = WriteCacheDictionary(root, dict);
            stamp["exe"] = exeName;
            stamp["mode"] = "owned";
            stamp["version"] = "10.2.4";
            stamp["tmp_font"] = tmpFont;
            WriteStamp(root, stamp);
            string asciiTip = NeedsAsciiLaunch(root, exe) ? "（路径含非ASCII字符，请点「启动游戏」自动走纯ASCII代理）" : "";
            return "XUnity 配置已刷新（TMP字体=" + tmpFont + "），词典已就绪" + (written > 0 ? "（缓存 " + written + " 条）" : "") + "。" + asciiTip;
        }

        if (mode == "external" || mode == "coexist")
        {
            var addedFiles = new List<string>();
            var snapshots=new Dictionary<string,byte[]>();
            foreach(string rel in new[]{@"config\AutoTranslatorConfig.ini",@"config\BepInEx.cfg",@"Translation\zh-CN\Text\HanhuaCache.txt","Hanhua10.txt"}){
                string f=Path.Combine(root,"BepInEx",rel);
                CheckPath(root,f);
                snapshots[f]=File.Exists(f)?File.ReadAllBytes(f):null;
                string last=Path.Combine(root,".hanhua102",Path.GetFileName(f),"last");
                CheckPath(root,last);
                snapshots[last]=File.Exists(last)?File.ReadAllBytes(last):null;
            }
            int written;
            try{
            string xtCore = Path.Combine(root, "BepInEx", "plugins", "XUnity.AutoTranslator", "XUnity.AutoTranslator.Plugin.Core.dll");
            if (!File.Exists(xtCore))
            {
                ExtractZipIncremental("xt", root, addedFiles);
                CheckPlugins(root);
            }
            ApplyRecommendedConfigs(root, tmpFont, isNani, forceMonoModHooks, true);
            written = WriteCacheDictionary(root, dict);

            var meta = ReadStamp(root);
            meta["exe"] = exeName;
            meta["mode"] = "coexist";
            meta["version"] = "10.2.4";
            meta["tmp_font"] = tmpFont;
            if (addedFiles.Count > 0)
            {
                string prev = meta.ContainsKey("added_files") ? meta["added_files"] : "";
                var allAdded = new HashSet<string>(prev.Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries), StringComparer.OrdinalIgnoreCase);
                foreach (string f in addedFiles) allAdded.Add(f);
                meta["added_files"] = string.Join("|", allAdded.ToArray());
            }
            WriteStamp(root, meta);
            }
            catch(Exception failure){
                string archive=Path.Combine(root,"安装中断备份-"+Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(archive);
                foreach(var kv in snapshots){
                    if(File.Exists(kv.Key)){
                        if(kv.Value!=null&&File.ReadAllBytes(kv.Key).SequenceEqual(kv.Value))continue;
                        File.Move(kv.Key,Path.Combine(archive,Path.GetFileName(Path.GetDirectoryName(kv.Key))+"-"+Path.GetFileName(kv.Key)));
                    }
                    if(kv.Value!=null)File.WriteAllBytes(kv.Key,kv.Value);
                }
                foreach(string rel in addedFiles){
                    string dest=Path.Combine(archive,rel);
                    Directory.CreateDirectory(Path.GetDirectoryName(dest));
                    File.Move(Path.Combine(root,rel),dest);
                }
                throw new IOException("共存安装中断，已回滚。"+failure.Message+" 备份："+archive,failure);
            }
            string asciiTip = NeedsAsciiLaunch(root, exe) ? " 路径含非ASCII字符，请点「启动游戏」走纯ASCII代理。" : "";
            return "已以无损共存模式接入已有 BepInEx（TMP字体=" + tmpFont + (addedFiles.Count > 0 ? "，已补充 XUnity 组件" : "") + (written > 0 ? "，缓存 " + written + " 条" : "") + "）。" + asciiTip;
        }

        // Fresh install
        string stage = Path.Combine(root, ".hanhua-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        int count = 0;
        try
        {
            foreach (string zip in new[] { "bp", "xt" })
            {
                using (var stream = typeof(Unity10).Assembly.GetManifestResourceStream(zip))
                {
                    if (stream == null) throw new InvalidOperationException("缺少内嵌组件：" + zip);
                    using (var z = new ZipArchive(stream))
                    {
                        foreach (var e in z.Entries)
                        {
                            if (string.IsNullOrEmpty(e.Name) || e.FullName.Equals("changelog.txt", StringComparison.OrdinalIgnoreCase)) continue;
                            string path = Path.GetFullPath(Path.Combine(stage, e.FullName));
                            if (!path.StartsWith(Path.GetFullPath(stage) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                                throw new IOException("非法压缩路径：" + e.FullName);
                            Directory.CreateDirectory(Path.GetDirectoryName(path));
                            e.ExtractToFile(path, true);
                        }
                    }
                }
            }

            ApplyRecommendedConfigs(stage, tmpFont, isNani, forceMonoModHooks, false);
            count = WriteCacheDictionary(stage, dict);
            WriteStamp(stage, new Dictionary<string, string>
            {
                { "exe", exeName },
                { "mode", "owned" },
                { "version", "10.2.4" },
                { "tmp_font", tmpFont }
            });

            var done = new Stack<string>();
            try
            {
                foreach (string n in names) { MoveEntry(stage, root, n); done.Push(n); }
            }
            catch
            {
                while (done.Count > 0) MoveEntry(root, stage, done.Pop());
                throw;
            }
        }
        finally
        {
            try { if (Directory.Exists(stage)) Directory.Delete(stage, true); } catch { }
        }

        string tip = NeedsAsciiLaunch(root, exe) ? " 检测到非ASCII路径，请使用本工具「启动游戏」自动启用纯ASCII代理。" : " 请点击「启动游戏」验证。";
        return "XUnity 5.6.4 + BepInEx 已安装（TMP字体=" + tmpFont + (count > 0 ? "，载入缓存 " + count + " 条" : "") + "）。" + tip;
    }

    static void ExtractZipIncremental(string resourceName, string targetRoot, List<string> addedFiles)
    {
        using (var stream = typeof(Unity10).Assembly.GetManifestResourceStream(resourceName))
        {
            if (stream == null) throw new InvalidOperationException("缺少内嵌组件：" + resourceName);
            using (var z = new ZipArchive(stream))
            {
                string rootFull = Path.GetFullPath(targetRoot) + Path.DirectorySeparatorChar;
                foreach (var e in z.Entries)
                {
                    if (string.IsNullOrEmpty(e.Name) || e.FullName.Equals("changelog.txt", StringComparison.OrdinalIgnoreCase)) continue;
                    string dst = Path.GetFullPath(Path.Combine(targetRoot, e.FullName));
                    if (!dst.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase)) throw new IOException();
                    if (File.Exists(dst)) continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(dst));
                    CheckPath(targetRoot,dst);
                    e.ExtractToFile(dst, false);
                    addedFiles.Add(e.FullName.Replace('/', '\\'));
                }
            }
        }
    }

    static int WriteCacheDictionary(string baseDir, Dictionary<string, string> dict)
    {
        string textDir = Path.Combine(baseDir, "BepInEx", "Translation", "zh-CN", "Text");
        Directory.CreateDirectory(textDir);
        if (dict == null || dict.Count == 0) return 0;

        int count = 0;
        string path = Path.Combine(textDir, "HanhuaCache.txt");
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        using (var w = new StreamWriter(temp, false, new UTF8Encoding(false)))
        {
            foreach (var kv in dict)
            {
                if (string.IsNullOrWhiteSpace(kv.Key) || string.IsNullOrWhiteSpace(kv.Value)) continue;
                if (!PlaceholderProtector.Valid(kv.Key,kv.Value)) continue;
                if (kv.Key.Length < 2 || kv.Key == kv.Value) continue;
                if (!Regex.IsMatch(kv.Key, "[ぁ-ヿ一-龥]") || !Regex.IsMatch(kv.Value, "[一-龥]")) continue;
                if (kv.Key.Contains("://") || kv.Key.IndexOf('/') >= 0 && kv.Key.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) continue;
                w.WriteLine(XUnityCodec.Escape(kv.Key) + "=" + XUnityCodec.Escape(kv.Value));
                count++;
            }
        }
        if (count > 0)
        {
            Commit(baseDir,temp,path);
        }
        else
        {
            try { File.Delete(temp); } catch { }
        }
        return count;
    }

    public static void ApplyRecommendedConfigs(string baseDir, string tmpFont, bool isNaninovel, bool forceMonoModHooks, bool preserveExisting)
    {
        string configDir = Path.Combine(baseDir, "BepInEx", "config");
        Directory.CreateDirectory(configDir);

        string autoIni = Path.Combine(configDir, "AutoTranslatorConfig.ini");
        CheckPath(baseDir,autoIni);
        var autoUpdates = new List<KeyValuePair<string, Dictionary<string, string>>>
        {
            new KeyValuePair<string, Dictionary<string, string>>("Service", new Dictionary<string, string>
            {
                { "Endpoint", "GoogleTranslateV2" },
                { "FallbackEndpoint", "GoogleTranslate" }
            }),
            new KeyValuePair<string, Dictionary<string, string>>("General", new Dictionary<string, string>
            {
                { "Language", "zh-CN" },
                { "FromLanguage", "ja" }
            }),
            new KeyValuePair<string, Dictionary<string, string>>("Files", new Dictionary<string, string>
            {
                { "Directory", @"Translation\{Lang}\Text" },
                { "OutputFile", @"Translation\{Lang}\Text\_AutoGeneratedTranslations.txt" }
            }),
            new KeyValuePair<string, Dictionary<string, string>>("TextFrameworks", new Dictionary<string, string>
            {
                { "EnableUGUI", "True" },
                { "EnableTextMeshPro", "True" },
                { "EnableUIElements", "True" },
                { "EnableNGUI", "True" }
            }),
            new KeyValuePair<string, Dictionary<string, string>>("Behaviour", new Dictionary<string, string>
            {
                { "MaxCharactersPerTranslation", "400" },
                { "IgnoreWhitespaceInDialogue", "True" },
                { "MinDialogueChars", "20" },
                { "EnableBatching", "True" },
                { "EnableUIResizing", "True" },
                { "ForceUIResizing", "False" },
                { "OverrideFont", "Microsoft YaHei" },
                { "FallbackFontTextMeshPro", tmpFont },
                { "HandleRichText", "True" },
                { "PersistRichTextMode", "Final" },
                { "CacheRegexLookups", "True" },
                { "CacheRegexPatternResults", "True" },
                { "IgnoreVirtualTextSetterCallingRules", isNaninovel ? "True" : "True" },
                { "ForceMonoModHooks", forceMonoModHooks ? "True" : "False" }
            })
        };
        MergeIniFile(baseDir,autoIni, autoUpdates, preserveExisting);

        string bepCfg = Path.Combine(configDir, "BepInEx.cfg");
        CheckPath(baseDir,bepCfg);
        var bepUpdates = new List<KeyValuePair<string, Dictionary<string, string>>>
        {
            new KeyValuePair<string, Dictionary<string, string>>("Chainloader", new Dictionary<string, string>
            {
                { "HideManagerGameObject", "true" }
            }),
            new KeyValuePair<string, Dictionary<string, string>>("Logging.Disk", new Dictionary<string, string>
            {
                { "Enabled", "true" },
                { "LogLevels", "Fatal, Error, Warning, Message, Info" }
            }),
            new KeyValuePair<string, Dictionary<string, string>>("Logging.Console", new Dictionary<string, string>
            {
                { "Enabled", "false" }
            })
        };
        MergeIniFile(baseDir,bepCfg, bepUpdates, preserveExisting);
    }

    static void MergeIniFile(string baseDir,string path, List<KeyValuePair<string, Dictionary<string, string>>> updates, bool preserveNonEmptyExisting)
    {
        var lines = File.Exists(path) ? File.ReadAllLines(path, Encoding.UTF8).ToList() : new List<string>();

        foreach (var secPair in updates)
        {
            string section = secPair.Key;
            int secStart = -1, secEnd = lines.Count;
            for (int i = 0; i < lines.Count; i++)
            {
                string t = lines[i].Trim();
                if (t.StartsWith("[") && t.EndsWith("]"))
                {
                    if (secStart >= 0) { secEnd = i; break; }
                    if (t.Substring(1, t.Length - 2).Trim().Equals(section, StringComparison.OrdinalIgnoreCase)) secStart = i;
                }
            }
            if (secStart < 0)
            {
                if (lines.Count > 0 && !string.IsNullOrWhiteSpace(lines[lines.Count - 1])) lines.Add("");
                lines.Add("[" + section + "]");
                foreach (var kv in secPair.Value) lines.Add(kv.Key + "=" + kv.Value);
                continue;
            }

            foreach (var kv in secPair.Value)
            {
                int found = -1;
                for (int i = secStart + 1; i < secEnd; i++)
                {
                    string raw = lines[i].Trim();
                    if (raw.StartsWith("#") || raw.StartsWith(";")) continue;
                    int eq = raw.IndexOf('=');
                    if (eq <= 0) continue;
                    string key = raw.Substring(0, eq).Trim();
                    if (key.Equals(kv.Key, StringComparison.OrdinalIgnoreCase)) { found = i; break; }
                }

                if (found >= 0)
                {
                    int eq = lines[found].IndexOf('=');
                    string curVal = eq >= 0 ? lines[found].Substring(eq + 1).Trim() : "";
                    bool mustFix = kv.Key.Equals("FallbackFontTextMeshPro", StringComparison.OrdinalIgnoreCase) && string.IsNullOrWhiteSpace(curVal)
                        || kv.Key.Equals("HideManagerGameObject", StringComparison.OrdinalIgnoreCase) && curVal.Equals("false", StringComparison.OrdinalIgnoreCase)
                        || kv.Key.Equals("IgnoreVirtualTextSetterCallingRules", StringComparison.OrdinalIgnoreCase) && curVal.Equals("false", StringComparison.OrdinalIgnoreCase)
                        || kv.Key.Equals("MaxCharactersPerTranslation", StringComparison.OrdinalIgnoreCase) && (curVal == "" || curVal == "200")
                        || kv.Key.Equals("ForceMonoModHooks", StringComparison.OrdinalIgnoreCase) && kv.Value.Equals("True", StringComparison.OrdinalIgnoreCase);

                    if (!preserveNonEmptyExisting || string.IsNullOrWhiteSpace(curVal) || mustFix)
                    {
                        lines[found] = kv.Key + "=" + kv.Value;
                    }
                }
                else
                {
                    lines.Insert(secEnd, kv.Key + "=" + kv.Value);
                    secEnd++;
                }
            }
        }

        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllLines(temp, lines, new UTF8Encoding(false));
        Commit(baseDir,temp,path);
    }

    static string Hash8(string input)
    {
        using (var sha = SHA256.Create())
        {
            byte[] h = sha.ComputeHash(Encoding.UTF8.GetBytes((input ?? "").ToLowerInvariant()));
            var sb = new StringBuilder(8);
            for (int i = 0; i < 4; i++) sb.Append(h[i].ToString("x2"));
            return sb.ToString();
        }
    }

    static string DefaultProxyParent(string root)
    {
        string driveRoot = Path.GetPathRoot(Path.GetFullPath(root));
        if (!string.IsNullOrEmpty(driveRoot))
        {
            string candidate = Path.Combine(driveRoot, "HanhuaRun");
            try { Directory.CreateDirectory(candidate); return candidate; } catch { }
        }
        return null;
    }

    public static UnityLaunchPlan PrepareLaunchPlan(string root, string proxyParentOverride = null)
    {
        string exe = Exe(root);
        if (exe == null) throw new Exception("未找到可启动的 Unity 主程序。");
        var plan = new UnityLaunchPlan
        {
            ExePath = exe,
            WorkingDirectory = root,
            UsedAsciiProxy = false,
            ProxyDir = "",
            Note = "路径为纯 ASCII，直接启动。"
        };
        if (!NeedsAsciiLaunch(root, exe)) return plan;

        string parent = !string.IsNullOrWhiteSpace(proxyParentOverride) ? proxyParentOverride : DefaultProxyParent(root);
        if (string.IsNullOrWhiteSpace(parent) || HasProblematicChars(parent))
        {
            plan.Warning = "无法在同盘创建纯 ASCII 代理目录，建议将游戏文件夹移至纯英文路径（如 F:\\Games\\Game01）以根除 get_code_base 反射异常。";
            return plan;
        }

        Directory.CreateDirectory(parent);
        string proxyDir = Path.Combine(parent, "G_" + Hash8(Path.GetFullPath(root)));
        bool exeNonAscii = HasProblematicChars(Path.GetFileName(exe));

        try
        {
            string fullRoot = Path.GetFullPath(root);
            // P0-01: Never reuse or overwrite a pre-existing directory that is not owned by this game
            if (Directory.Exists(proxyDir))
            {
                var existInfo = new DirectoryInfo(proxyDir);
                bool owned = existInfo.Attributes.HasFlag(FileAttributes.ReparsePoint)
                    ? IsOwnedProxyJunction(proxyDir, fullRoot)
                    : IsOwnedProxyDir(proxyDir, fullRoot);
                if (owned)
                    CleanupProxyDir(proxyDir, fullRoot);
                else
                    throw new IOException("代理目录已存在且不属于当前游戏，已拒绝复用：" + proxyDir);
            }
            if (Directory.Exists(proxyDir))
                throw new IOException("代理目录中存在未清理的外部文件，已拒绝复用：" + proxyDir);

            if (!exeNonAscii)
            {
                if (!CreateJunction(proxyDir, fullRoot))
                    throw new IOException("创建 NTFS 目录联接失败（可能分区为 FAT32/exFAT）。");
                plan.ExePath = Path.Combine(proxyDir, Path.GetFileName(exe));
                plan.WorkingDirectory = proxyDir;
                plan.UsedAsciiProxy = true;
                plan.ProxyDir = proxyDir;
                plan.Note = "已启用纯 ASCII 零占用目录联接启动：" + proxyDir;
                RecordProxyInStamp(root, proxyDir);
                return plan;
            }

            // Both path and EXE name contain non-ASCII chars: pre-check all target names for collisions first (P0-02)
            string origBase = Path.GetFileNameWithoutExtension(exe);
            string actualDataDir = DataDir(root);
            string origData = !string.IsNullOrEmpty(actualDataDir) ? Path.GetFileName(actualDataDir) : (origBase + "_Data");
            string asciiExeName = "Game.exe";
            string asciiDataName = "Game_Data";
            const string ProxyMarkerName = ".hanhua_proxy.txt";

            var plannedFiles = new List<Tuple<string, string>>();
            var seenFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ProxyMarkerName };
            foreach (string file in Directory.GetFiles(root, "*", SearchOption.TopDirectoryOnly))
            {
                string name = Path.GetFileName(file);
                if (name.StartsWith(".hanhua-", StringComparison.OrdinalIgnoreCase) || name.Equals(ProxyMarkerName, StringComparison.OrdinalIgnoreCase)) continue;
                string dstName = name.Equals(Path.GetFileName(exe), StringComparison.OrdinalIgnoreCase) ? asciiExeName : name;
                if (HasProblematicChars(dstName)) continue;
                if (!seenFiles.Add(dstName))
                    throw new IOException("代理文件名冲突（目录中已存在同名文件：" + dstName + "），已中止代理避免覆盖原文件");
                plannedFiles.Add(Tuple.Create(file, dstName));
            }

            var plannedDirs = new List<Tuple<string, string>>();
            var seenDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string dir in Directory.GetDirectories(root, "*", SearchOption.TopDirectoryOnly))
            {
                string name = Path.GetFileName(dir);
                if (name.StartsWith(".hanhua-", StringComparison.OrdinalIgnoreCase) || name.StartsWith("汉化备份-", StringComparison.OrdinalIgnoreCase)) continue;
                string dstName = name.Equals(origData, StringComparison.OrdinalIgnoreCase) ? asciiDataName : name;
                if (HasProblematicChars(dstName)) continue;
                if (!seenDirs.Add(dstName))
                    throw new IOException("代理目录名冲突（目录中已存在同名目录：" + dstName + "），已中止代理");
                plannedDirs.Add(Tuple.Create(dir, dstName));
            }

            Directory.CreateDirectory(proxyDir);
            string markerPath = Path.Combine(proxyDir, ProxyMarkerName);
            File.WriteAllLines(markerPath, new[] { "root=" + fullRoot }, new UTF8Encoding(false));

            // Link top-level files (record each created file in manifest immediately so partial failure cleans ONLY what we created)
            foreach (var pf in plannedFiles)
            {
                string file = pf.Item1, dstName = pf.Item2;
                string dstPath = Path.Combine(proxyDir, dstName);
                if (File.Exists(dstPath)) throw new IOException("代理目标文件已存在：" + dstName);
                if (!CreateHardLinkW(dstPath, file, IntPtr.Zero))
                {
                    long len = new FileInfo(file).Length;
                    if (len <= 32L * 1024 * 1024) File.Copy(file, dstPath, false);
                    else throw new IOException("无法为大文件建立硬链接：" + Path.GetFileName(file));
                }
                File.AppendAllLines(markerPath, new[] { "file=" + dstName }, new UTF8Encoding(false));
            }

            // Junction top-level directories
            foreach (var pd in plannedDirs)
            {
                string dir = pd.Item1, dstName = pd.Item2;
                string dstDir = Path.Combine(proxyDir, dstName);
                if (!CreateJunction(dstDir, dir))
                    throw new IOException("无法创建目录联接：" + dstName + " (" + lastJunctionError + ")");
                File.AppendAllLines(markerPath, new[] { "dir=" + dstName }, new UTF8Encoding(false));
            }

            string targetExe = Path.Combine(proxyDir, asciiExeName);
            string targetData = Path.Combine(proxyDir, asciiDataName);
            if (!File.Exists(targetExe) || !Directory.Exists(targetData))
                throw new IOException("ASCII 代理目录缺少 Game.exe 或 Game_Data。");

            plan.ExePath = targetExe;
            plan.WorkingDirectory = proxyDir;
            plan.UsedAsciiProxy = true;
            plan.ProxyDir = proxyDir;
            plan.Note = "已启用纯 ASCII 零占用代理启动（Game.exe + Game_Data 联接，零复制）：" + proxyDir;
            RecordProxyInStamp(root, proxyDir);
            return plan;
        }
        catch (Exception ex)
        {
            try { CleanupProxyDir(proxyDir, Path.GetFullPath(root)); } catch { }
            plan.Warning = "纯 ASCII 代理创建失败（" + ex.Message + "），将回退原路径启动；建议手动将游戏移至纯英文路径。";
            return plan;
        }
    }

    static void RecordProxyInStamp(string root, string proxyDir)
    {
        try
        {
            if (!File.Exists(StampPath(root))) return;
            var meta = ReadStamp(root);
            meta["proxy"] = proxyDir;
            WriteStamp(root, meta);
        }
        catch { }
    }

    public static void CleanupAsciiProxy(string root, string proxyParentOverride)
    {
        string fullRoot = Path.GetFullPath(root);
        string parent = !string.IsNullOrWhiteSpace(proxyParentOverride) ? proxyParentOverride : DefaultProxyParent(root);
        string expected = !string.IsNullOrWhiteSpace(parent)
            ? Path.GetFullPath(Path.Combine(parent, "G_" + Hash8(fullRoot)))
            : "";
        var stamp = ReadStamp(root);
        string p;
        if (stamp.TryGetValue("proxy", out p) && !string.IsNullOrWhiteSpace(p))
        {
            try
            {
                string fullP = Path.GetFullPath(p);
                // P0-01: only clean stamped path if it equals expected proxy dir or is explicitly owned by fullRoot
                if (string.Equals(fullP, expected, StringComparison.OrdinalIgnoreCase) || IsOwnedProxyDir(fullP, fullRoot))
                    CleanupProxyDir(fullP, fullRoot);
            }
            catch { }
        }
        if (!string.IsNullOrWhiteSpace(expected))
            CleanupProxyDir(expected, fullRoot);
    }

    static bool IsOwnedProxyDir(string proxyDir, string expectedRoot)
    {
        if (string.IsNullOrWhiteSpace(proxyDir) || !Directory.Exists(proxyDir)) return false;
        string marker = Path.Combine(proxyDir, ".hanhua_proxy.txt");
        if (!File.Exists(marker)) return false;
        try
        {
            string first = (File.ReadLines(marker, Encoding.UTF8).FirstOrDefault() ?? "").Trim();
            if (first.StartsWith("root=", StringComparison.OrdinalIgnoreCase)) first = first.Substring(5).Trim();
            if (string.IsNullOrWhiteSpace(expectedRoot)) return first.Length > 0;
            return string.Equals(Path.GetFullPath(first), Path.GetFullPath(expectedRoot), StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    static bool IsOwnedProxyJunction(string proxyDir, string expectedRoot)
    {
        if (string.IsNullOrWhiteSpace(proxyDir) || string.IsNullOrWhiteSpace(expectedRoot)) return false;
        try
        {
            string fullP = Path.GetFullPath(proxyDir).TrimEnd('\\');
            string expectedName = "G_" + Hash8(Path.GetFullPath(expectedRoot));
            return string.Equals(Path.GetFileName(fullP), expectedName, StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    public static void CleanupProxyDir(string proxyDir, string expectedRoot = null)
    {
        if (string.IsNullOrWhiteSpace(proxyDir) || !Directory.Exists(proxyDir)) return;
        var info = new DirectoryInfo(proxyDir);
        if (info.Attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            if (!string.IsNullOrWhiteSpace(expectedRoot) && !IsOwnedProxyJunction(proxyDir, expectedRoot)) return;
            Directory.Delete(proxyDir, false);
            return;
        }
        // P0-01: refuse to delete files inside any non-reparse directory lacking a valid ownership marker
        string marker = Path.Combine(proxyDir, ".hanhua_proxy.txt");
        if (!IsOwnedProxyDir(proxyDir, expectedRoot)) return;

        var ownedFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ownedDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool hasManifest = false;
        try
        {
            foreach (string raw in File.ReadLines(marker, Encoding.UTF8))
            {
                string line = raw.Trim();
                if (line.StartsWith("file=", StringComparison.OrdinalIgnoreCase)) { ownedFiles.Add(line.Substring(5).Trim()); hasManifest = true; }
                else if (line.StartsWith("dir=", StringComparison.OrdinalIgnoreCase)) { ownedDirs.Add(line.Substring(4).Trim()); hasManifest = true; }
            }
        }
        catch { return; }

        // P0-01: Strict manifest-only deletion — NEVER delete unlisted files or dirs when manifest is empty/missing
        foreach (string sub in Directory.GetDirectories(proxyDir, "*", SearchOption.TopDirectoryOnly))
        {
            var di = new DirectoryInfo(sub);
            if (!di.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
            if (hasManifest && ownedDirs.Contains(di.Name))
                try { Directory.Delete(sub, false); } catch { }
        }
        foreach (string file in Directory.GetFiles(proxyDir, "*", SearchOption.TopDirectoryOnly))
        {
            string fn = Path.GetFileName(file);
            if (fn.Equals(".hanhua_proxy.txt", StringComparison.OrdinalIgnoreCase)) continue;
            if (!hasManifest || !ownedFiles.Contains(fn)) continue; // preserve ALL unlisted/unknown/user files
            try { File.Delete(file); } catch { }
        }
        try { File.Delete(marker); } catch { }
        try { Directory.Delete(proxyDir, false); } catch { }
    }

    static string lastJunctionError = "";
    static bool CreateJunction(string junctionPath, string targetDir)
    {
        lastJunctionError = "";
        const uint GENERIC_WRITE = 0x40000000;
        const uint FILE_SHARE_ALL = 0x00000007;
        const uint OPEN_EXISTING = 3;
        const uint FILE_FLAG_OPEN_REPARSE_POINT = 0x00200000;
        const uint FILE_FLAG_BACKUP_SEMANTICS = 0x02000000;
        const uint FSCTL_SET_REPARSE_POINT = 0x000900A4;
        const uint IO_REPARSE_TAG_MOUNT_POINT = 0xA0000003;

        string fullTarget = Path.GetFullPath(targetDir).TrimEnd('\\');
        if (fullTarget.Length == 2 && fullTarget[1] == ':') fullTarget += "\\";
        Directory.CreateDirectory(junctionPath);
        IntPtr handle = CreateFileW(junctionPath, GENERIC_WRITE, FILE_SHARE_ALL, IntPtr.Zero, OPEN_EXISTING, FILE_FLAG_BACKUP_SEMANTICS | FILE_FLAG_OPEN_REPARSE_POINT, IntPtr.Zero);
        if (handle == IntPtr.Zero || handle == new IntPtr(-1))
        {
            int err = Marshal.GetLastWin32Error();
            lastJunctionError = "CreateFileW Win32=" + err;
            try { Directory.Delete(junctionPath, false); } catch { }
            return false;
        }
        try
        {
            byte[] subBytes = Encoding.Unicode.GetBytes(@"\??\" + fullTarget);
            byte[] printBytes = Encoding.Unicode.GetBytes(fullTarget);
            int dataLen = 8 + subBytes.Length + 2 + printBytes.Length + 2;
            byte[] buf = new byte[8 + dataLen];
            Buffer.BlockCopy(BitConverter.GetBytes(IO_REPARSE_TAG_MOUNT_POINT), 0, buf, 0, 4);
            Buffer.BlockCopy(BitConverter.GetBytes((ushort)dataLen), 0, buf, 4, 2);
            Buffer.BlockCopy(BitConverter.GetBytes((ushort)0), 0, buf, 6, 2);
            Buffer.BlockCopy(BitConverter.GetBytes((ushort)0), 0, buf, 8, 2);
            Buffer.BlockCopy(BitConverter.GetBytes((ushort)subBytes.Length), 0, buf, 10, 2);
            Buffer.BlockCopy(BitConverter.GetBytes((ushort)(subBytes.Length + 2)), 0, buf, 12, 2);
            Buffer.BlockCopy(BitConverter.GetBytes((ushort)printBytes.Length), 0, buf, 14, 2);
            Buffer.BlockCopy(subBytes, 0, buf, 16, subBytes.Length);
            Buffer.BlockCopy(printBytes, 0, buf, 16 + subBytes.Length + 2, printBytes.Length);

            uint returned;
            bool ok = DeviceIoControl(handle, FSCTL_SET_REPARSE_POINT, buf, buf.Length, IntPtr.Zero, 0, out returned, IntPtr.Zero);
            if (!ok)
            {
                int err = Marshal.GetLastWin32Error();
                try { Directory.Delete(junctionPath, false); } catch { }
                lastJunctionError = "DeviceIoControl Win32=" + err;
            }
            return ok;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    public static UnityDiagnosticReport Diagnose(string root)
    {
        var r = new UnityDiagnosticReport();
        r.IsUnity = Is(root);
        if (!r.IsUnity)
        {
            r.Issues.Add("当前目录不含 UnityPlayer.dll，不是标准 Unity 游戏根目录。");
            return r;
        }

        string exe = Exe(root);
        r.ExeName = exe != null ? Path.GetFileName(exe) : "";
        string archReason;
        r.IsMonoX64 = IsMonoX64(root, out archReason);
        if (!r.IsMonoX64) r.Issues.Add(archReason);

        r.IsNaninovel = IsNaninovel(root);
        r.HasNonAsciiPath = HasProblematicChars(root);
        r.HasNonAsciiExe = HasProblematicChars(r.ExeName);
        r.InstallMode = DetectInstallMode(root);
        r.RecommendedTmpFont = DetectRecommendedTmpFont(root);

        if (r.HasNonAsciiPath || r.HasNonAsciiExe)
        {
            r.Issues.Add("游戏路径或 EXE 名称含中文/日文/特殊符号，Mono 反射查询 get_code_base 时易抛异常并导致 TMP 钩子失败。");
            r.Suggestions.Add("点击本工具「启动游戏」，将自动通过同盘纯 ASCII 零占用代理（Game.exe + Game_Data 联接）启动游戏。");
        }

        if (r.InstallMode == "none")
        {
            r.Issues.Add("尚未安装 BepInEx + XUnity.AutoTranslator。");
            r.Suggestions.Add("点击「一键汉化」或「写回游戏」安装插件与词典。");
        }
        else if (r.InstallMode == "conflict")
        {
            r.Issues.Add("目录中存在非 BepInEx 的 winhttp.dll 或 doorstop_config.ini，存在加载器冲突。");
        }

        string bepCfg = Path.Combine(root, "BepInEx", "config", "BepInEx.cfg");
        if (File.Exists(bepCfg))
        {
            string txt = File.ReadAllText(bepCfg, Encoding.UTF8);
            r.HideManagerReady = Regex.IsMatch(txt, @"(?mi)^\s*HideManagerGameObject\s*=\s*true\b");
        }
        if (!r.HideManagerReady && r.InstallMode != "none")
        {
            r.Issues.Add("BepInEx.cfg 未开启 HideManagerGameObject=true，Unity 6/Naninovel 切场景时可能销毁翻译管理器。");
            r.Suggestions.Add("点击「写回游戏」自动补全 BepInEx.cfg 与 AutoTranslatorConfig.ini。");
        }

        string autoIni = Path.Combine(root, "BepInEx", "config", "AutoTranslatorConfig.ini");
        if (File.Exists(autoIni))
        {
            string txt = File.ReadAllText(autoIni, Encoding.UTF8);
            r.TmpFallbackFontReady = Regex.IsMatch(txt, @"(?mi)^\s*(FallbackFontTextMeshPro|OverrideFontTextMeshPro)\s*=\s*\S+");
            r.VirtualSetterRuleReady = Regex.IsMatch(txt, @"(?mi)^\s*IgnoreVirtualTextSetterCallingRules\s*=\s*True\b");
        }
        if (!r.TmpFallbackFontReady && r.InstallMode != "none")
        {
            r.Issues.Add("AutoTranslatorConfig.ini 缺少 FallbackFontTextMeshPro（仅 OverrideFont 对 TextMeshPro 无效，对白易显示方块或失败）。");
            r.Suggestions.Add("点击「写回游戏」自动写入 FallbackFontTextMeshPro=" + r.RecommendedTmpFont + "。");
        }
        if (r.IsNaninovel && !r.VirtualSetterRuleReady && r.InstallMode != "none")
        {
            r.Issues.Add("检测到 Naninovel，建议开启 IgnoreVirtualTextSetterCallingRules=True 以兼容 RevealableText 子类组件。");
        }

        string textDir = Path.Combine(root, "BepInEx", "Translation", "zh-CN", "Text");
        r.StoryEntryCount = CountDictEntries(Path.Combine(textDir, "Hanhua10-Story.txt"));
        r.AutoGenEntryCount = CountDictEntries(Path.Combine(textDir, "_AutoGeneratedTranslations.txt"));

        string logFile = Path.Combine(root, "BepInEx", "LogOutput.log");
        if (File.Exists(logFile))
        {
            r.HasLogFile = true;
            try
            {
                foreach (string line in File.ReadLines(logFile, Encoding.UTF8))
                {
                    if (line.IndexOf("XUnity.AutoTranslator", StringComparison.OrdinalIgnoreCase) >= 0 &&
                        (line.IndexOf("Loading [XUnity", StringComparison.OrdinalIgnoreCase) >= 0 || line.IndexOf("Loaded", StringComparison.OrdinalIgnoreCase) >= 0))
                        r.PluginLoadedInLog = true;

                    if (line.IndexOf("get_code_base", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        line.IndexOf("String conversion error", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        r.CodeBaseErrorCount++;
                        if (r.LogHighlights.Count < 12) r.LogHighlights.Add(line.Trim());
                    }
                    else if (line.IndexOf("Could not hook", StringComparison.OrdinalIgnoreCase) >= 0 ||
                             (line.IndexOf("TMP", StringComparison.OrdinalIgnoreCase) >= 0 && line.IndexOf("Error", StringComparison.OrdinalIgnoreCase) >= 0))
                    {
                        r.TmpHookFailureCount++;
                        if (r.LogHighlights.Count < 12) r.LogHighlights.Add(line.Trim());
                    }
                    else if (line.IndexOf("font", StringComparison.OrdinalIgnoreCase) >= 0 &&
                             (line.IndexOf("Could not", StringComparison.OrdinalIgnoreCase) >= 0 || line.IndexOf("Error", StringComparison.OrdinalIgnoreCase) >= 0 || line.IndexOf("Failed", StringComparison.OrdinalIgnoreCase) >= 0))
                    {
                        r.FontErrorCount++;
                        if (r.LogHighlights.Count < 12) r.LogHighlights.Add(line.Trim());
                    }
                }
            }
            catch (Exception ex) { r.Issues.Add("读取 LogOutput.log 失败：" + ex.Message); }

            if (r.CodeBaseErrorCount > 0)
            {
                r.Issues.Add("LogOutput.log 中捕获到 " + r.CodeBaseErrorCount + " 次 get_code_base/字符转换异常，这是 HarmonyX 挂钩失败的直接主因！");
                r.Suggestions.Add("务必使用本工具「启动游戏」（自动纯 ASCII 代理），或把游戏文件夹改为纯英文路径后重测。");
            }
            if (r.TmpHookFailureCount > 0)
            {
                r.Issues.Add("LogOutput.log 中存在 " + r.TmpHookFailureCount + " 条 TMP 钩子告警。");
                r.Suggestions.Add("先通过纯 ASCII 代理启动排除反射异常；若仍无中文对白，可在诊断面板一键开启 ForceMonoModHooks=True 重试。");
            }
            if (r.FontErrorCount > 0)
            {
                r.Issues.Add("LogOutput.log 中存在 " + r.FontErrorCount + " 条字体加载告警，请检查 TMP 字体资产（如 Unity 6 专用 arialuni_sdf_u6000）。");
                r.Suggestions.Add("将适配当前 Unity 版本的 TMP 字体包（如 arialuni_sdf_u6000）放入游戏根目录或 BepInEx\\plugins 后重新点「写回游戏」。");
            }
        }

        if (r.Issues.Count == 0)
            r.Suggestions.Add("当前配置与日志未见致命问题；游戏中按 Alt+R 可热重载词典，按 Alt+T 可切换原/译文对比。");

        return r;
    }

    static int CountDictEntries(string file)
    {
        if (!File.Exists(file)) return 0;
        int n = 0;
        try
        {
            foreach (string line in File.ReadLines(file, Encoding.UTF8))
            {
                string k, v;
                if (XUnityCodec.TrySplitPair(line, out k, out v) && !string.IsNullOrWhiteSpace(v)) n++;
            }
        }
        catch { }
        return n;
    }

    static void MoveEntry(string fromDir, string toDir, string name)
    {
        string x = Path.Combine(fromDir, name), y = Path.Combine(toDir, name);
        if (Directory.Exists(x)) Directory.Move(x, y);
        else if (File.Exists(x)) File.Move(x, y);
    }
}


