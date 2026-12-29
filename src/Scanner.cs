using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

static class Nani
{
    static readonly Encoding UtfStrict = new UTF8Encoding(false, true);
    static readonly Regex ReCjkOrKana = new Regex("[ぁ-ヿ一-龥]", RegexOptions.Compiled);
    static readonly Regex ReKana = new Regex("[ぁ-んァ-ヶ]", RegexOptions.Compiled);
    static readonly Regex ReHan = new Regex("[一-龥]", RegexOptions.Compiled);
    static readonly Regex ReHexHash = new Regex("^[a-fA-F0-9]{5,12}$", RegexOptions.Compiled);
    static readonly Regex ReInlineMarkup = new Regex(@"<[^>]{1,80}>|\{[^{}]{1,80}\}|\[[^\[\]]{1,80}\]", RegexOptions.Compiled);
    static readonly Regex ReResourceExt = new Regex(@"\.(png|jpg|jpeg|webp|ogg|wav|mp3|mp4|webm|prefab|asset|shader|ttf|otf|dll|json|csv|txt|nani)\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    static int BE(BinaryReader r, int n = 4)
    {
        int x = 0;
        while (n-- > 0) x = checked(x * 256 + r.ReadByte());
        return x;
    }

    static string Z(BinaryReader r)
    {
        var s = new StringBuilder();
        while (s.Length < 512)
        {
            byte c = r.ReadByte();
            if (c == 0) return s.ToString();
            s.Append((char)c);
        }
        throw new InvalidDataException("UnityFS 字符串超长");
    }

    static int Len(byte[] a, ref int p, int n)
    {
        if (n == 15)
        {
            int x;
            do
            {
                x = a[p++];
                n = checked(n + x);
            } while (x == 255);
        }
        return n;
    }

    static byte[] Decode(byte[] a, int size, int mode)
    {
        if (mode == 0 && size == a.Length) return a;
        if (mode != 2 && mode != 3) throw new InvalidDataException("仅支持未压缩或 LZ4 UnityFS 块");
        var b = new byte[size];
        int p = 0, q = 0;
        while (p < a.Length)
        {
            int token = a[p++];
            int n = Len(a, ref p, token >> 4);
            if (n > 0)
            {
                Buffer.BlockCopy(a, p, b, q, n);
                q += n;
                p += n;
            }
            if (p == a.Length) break;
            int d = a[p++] | (a[p++] << 8);
            if (d < 1 || d > q) throw new InvalidDataException("LZ4 偏移非法");
            n = checked(4 + Len(a, ref p, token & 15));
            while (n-- > 0)
            {
                b[q] = b[q - d];
                q++;
            }
        }
        if (q != size) throw new InvalidDataException("LZ4 解压长度不符");
        return b;
    }

    static void Align(BinaryReader r)
    {
        r.BaseStream.Position = (r.BaseStream.Position + 15) & ~15L;
    }

    // Single-pass streaming extractor: each LZ4 block is decoded at most once, and each inner serialized file
    // is handed to the callback as soon as it is complete (so memory stays bounded even for 1GB bundles).
    static int ForEachFileInBundle(string path, Func<string, bool> nameFilter, Action<string, byte[]> onFile, Func<bool> isCancelled)
    {
        int delivered = 0;
        using (var r = new BinaryReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 20)))
        {
            if (r.BaseStream.Length < 32) return 0;
            if (Z(r) != "UnityFS") return 0;
            int fmt = BE(r);
            if (fmt < 6) return 0;
            Z(r); Z(r);
            r.ReadInt64();
            int c = BE(r), u = BE(r), flags = BE(r);
            if (fmt >= 7) Align(r);
            if (c <= 0 || u <= 0 || c > 33554432 || u > 67108864) return 0;

            long start = r.BaseStream.Position;
            if ((flags & 128) != 0) r.BaseStream.Position = r.BaseStream.Length - c;
            byte[] blockInfoBytes = Decode(r.ReadBytes(c), u, flags & 63);
            if ((flags & 128) != 0) r.BaseStream.Position = start;
            if ((flags & 512) != 0) Align(r);
            long dataStart = r.BaseStream.Position;

            int blockCount;
            long[] rawSizes, packedSizes; int[] modes;
            var targets = new List<Tuple<long, int, string>>();
            using (var m = new BinaryReader(new MemoryStream(blockInfoBytes)))
            {
                m.ReadBytes(16);
                blockCount = BE(m);
                rawSizes = new long[blockCount]; packedSizes = new long[blockCount]; modes = new int[blockCount];
                for (int i = 0; i < blockCount; i++)
                {
                    rawSizes[i] = (uint)System.Net.IPAddress.NetworkToHostOrder(m.ReadInt32());
                    packedSizes[i] = (uint)System.Net.IPAddress.NetworkToHostOrder(m.ReadInt32());
                    modes[i] = BE(m, 2) & 63;
                }
                int fileCount = BE(m);
                for (int i = 0; i < fileCount; i++)
                {
                    long off = ((long)BE(m) << 32) + (uint)System.Net.IPAddress.NetworkToHostOrder(m.ReadInt32());
                    long len = ((long)BE(m) << 32) + (uint)System.Net.IPAddress.NetworkToHostOrder(m.ReadInt32());
                    BE(m);
                    string entryName = Z(m);
                    if (len > 0 && len <= 536870912 && nameFilter(entryName))
                        targets.Add(Tuple.Create(off, (int)len, entryName));
                }
            }
            if (targets.Count == 0) return 0;
            targets.Sort((a, b) => a.Item1.CompareTo(b.Item1));

            int ti = 0;
            var active = new Dictionary<int, byte[]>();
            var filled = new Dictionary<int, int>();
            long pos = 0;
            r.BaseStream.Position = dataStart;
            for (int bi = 0; bi < blockCount && ti < targets.Count; bi++)
            {
                if (isCancelled != null && isCancelled()) break;
                long raw = rawSizes[bi], packed = packedSizes[bi];
                long blockEnd = pos + raw;
                // does this block overlap any target not yet finished?
                bool needed = false;
                for (int k = ti; k < targets.Count; k++)
                {
                    long ts = targets[k].Item1, te = ts + targets[k].Item2;
                    if (ts >= blockEnd) break;
                    if (te > pos) { needed = true; break; }
                }
                if (!needed)
                {
                    r.BaseStream.Position += packed;
                    pos = blockEnd;
                    while (ti < targets.Count && targets[ti].Item1 + targets[ti].Item2 <= pos) ti++;
                    continue;
                }
                if (packed > 134217728 || raw > 134217728) throw new InvalidDataException("UnityFS 块体积过大");
                byte[] blk = Decode(r.ReadBytes((int)packed), (int)raw, modes[bi]);
                for (int k = ti; k < targets.Count; k++)
                {
                    long ts = targets[k].Item1; int tl = targets[k].Item2; long te = ts + tl;
                    if (ts >= blockEnd) break;
                    if (te <= pos) continue;
                    byte[] buf;
                    if (!active.TryGetValue(k, out buf)) { buf = new byte[tl]; active[k] = buf; filled[k] = 0; }
                    long copyFrom = Math.Max(ts, pos), copyTo = Math.Min(te, blockEnd);
                    int n = (int)(copyTo - copyFrom);
                    Buffer.BlockCopy(blk, (int)(copyFrom - pos), buf, (int)(copyFrom - ts), n);
                    filled[k] += n;
                    if (filled[k] >= tl)
                    {
                        active.Remove(k); filled.Remove(k);
                        try { onFile(targets[k].Item3, buf); delivered++; } catch { }
                    }
                }
                pos = blockEnd;
                while (ti < targets.Count && targets[ti].Item1 + targets[ti].Item2 <= pos) ti++;
            }
        }
        return delivered;
    }

    static List<byte[]> ExtractCandidateAssetsFromBundle(string path, Func<string, bool> nameFilter, Func<bool> isCancelled)
    {
        var results = new List<byte[]>();
        using (var r = new BinaryReader(File.OpenRead(path)))
        {
            if (r.BaseStream.Length < 32) return results;
            if (Z(r) != "UnityFS") return results;
            int fmt = BE(r);
            if (fmt < 6) return results;
            Z(r); // player version
            Z(r); // engine version
            r.ReadInt64(); // total size
            int c = BE(r), u = BE(r), flags = BE(r);
            if (fmt >= 7) Align(r);
            if (c <= 0 || u <= 0 || c > 33554432 || u > 67108864) return results;

            long start = r.BaseStream.Position;
            if ((flags & 128) != 0) r.BaseStream.Position = r.BaseStream.Length - c;
            byte[] blockInfoBytes = Decode(r.ReadBytes(c), u, flags & 63);
            if ((flags & 128) != 0) r.BaseStream.Position = start;
            if ((flags & 512) != 0) Align(r);
            long dataStart = r.BaseStream.Position;

            using (var m = new BinaryReader(new MemoryStream(blockInfoBytes)))
            {
                m.ReadBytes(16); // hash
                int blockCount = BE(m);
                var rawSizes = new int[blockCount];
                var packedSizes = new int[blockCount];
                var modes = new int[blockCount];
                for (int i = 0; i < blockCount; i++)
                {
                    rawSizes[i] = BE(m);
                    packedSizes[i] = BE(m);
                    modes[i] = BE(m, 2) & 63;
                }

                int fileCount = BE(m);
                var targets = new List<Tuple<long, int, string>>();
                for (int i = 0; i < fileCount; i++)
                {
                    long off = ((long)BE(m) << 32) + (uint)System.Net.IPAddress.NetworkToHostOrder(m.ReadInt32());
                    long len = ((long)BE(m) << 32) + (uint)System.Net.IPAddress.NetworkToHostOrder(m.ReadInt32());
                    BE(m); // flags
                    string entryName = Z(m);
                    if (len > 0 && len <= 536870912 && nameFilter(entryName))
                        targets.Add(Tuple.Create(off, checked((int)len), entryName));
                }

                foreach (var t in targets)
                {
                    if (isCancelled != null && isCancelled()) break;
                    long offset = t.Item1;
                    int size = t.Item2;
                    byte[] data = new byte[size];
                    r.BaseStream.Position = dataStart;
                    long pos = 0;
                    int copied = 0;
                    for (int i = 0; i < blockCount && copied < size; i++)
                    {
                        if (isCancelled != null && isCancelled()) break;
                        int raw = rawSizes[i], packed = packedSizes[i], type = modes[i];
                        if (pos + raw <= offset)
                        {
                            r.BaseStream.Position += packed;
                        }
                        else
                        {
                            if (packed > 67108864 || raw > 67108864) throw new InvalidDataException("UnityFS 块体积过大");
                            byte[] b = Decode(r.ReadBytes(packed), raw, type);
                            int skip = (int)Math.Max(0, offset - pos);
                            int n = Math.Min(size - copied, raw - skip);
                            Buffer.BlockCopy(b, skip, data, copied, n);
                            copied += n;
                        }
                        pos += raw;
                    }
                    if (copied == size) results.Add(data);
                }
            }
        }
        return results;
    }

    static string ReadAlignedUtf8(byte[] b, ref int p)
    {
        if (p < 0 || p + 4 > b.Length) throw new InvalidDataException();
        int n = BitConverter.ToInt32(b, p);
        if (n < 0 || n > 65536 || p + 4 + n > b.Length) throw new InvalidDataException();
        string s = UtfStrict.GetString(b, p + 4, n);
        p += 4 + ((n + 3) & ~3);
        return s;
    }

    public static List<TextEntry> Scan(string root)
    {
        return Scan(root, null);
    }

    public static List<TextEntry> Scan(string root, Func<bool> isCancelled)
    {
        var list = new List<TextEntry>();
        var byOriginal = new Dictionary<string, TextEntry>(StringComparer.Ordinal);
        string dataDir = Unity10.DataDir(root);
        if (string.IsNullOrEmpty(dataDir) || !Directory.Exists(dataDir)) return list;

        Func<string, bool> serializedFilter = n =>
            !n.EndsWith(".resS", StringComparison.OrdinalIgnoreCase) &&
            !n.EndsWith(".resource", StringComparison.OrdinalIgnoreCase);
        Action<string, byte[]> process = (name, b) =>
        {
            int before = list.Count;
            ScanSerializedNaninovelBuffer(b, list, byOriginal, isCancelled);
            HarvestAssetStrings(name, b, list, byOriginal, isCancelled);
            // Stream-harvest natural English directly without buffering 1GB in RAM if CJK harvest yielded nothing in this asset
            if (list.Count == before && list.Count < 30 && b != null && b.Length <= 64 * 1024 * 1024)
                HarvestEnglishAssetStrings(name, b, list, byOriginal, isCancelled);
        };
        int deliveredFiles = 0;

        // 1. data.unity3d: stream EVERY serialized file (resources.assets, sharedassets*, level*) in one pass:
        //    Naninovel scripts + UI prefabs + ScriptableObjects (skills/items/enemies/gallery/tutorial)
        string unity3d = Path.Combine(dataDir, "data.unity3d");
        if (File.Exists(unity3d))
        {
            try { deliveredFiles += ForEachFileInBundle(unity3d, serializedFilter, process, isCancelled); }
            catch { }
        }

        // 2. Loose serialized files in *_Data (non-bundled builds)
        if (deliveredFiles == 0 && (isCancelled == null || !isCancelled()))
        {
            try
            {
                foreach (string f in Directory.GetFiles(dataDir))
                {
                    if (isCancelled != null && isCancelled()) break;
                    string fn = Path.GetFileName(f);
                    bool isSerialized = fn.Equals("resources.assets", StringComparison.OrdinalIgnoreCase)
                        || (fn.StartsWith("sharedassets", StringComparison.OrdinalIgnoreCase) && fn.EndsWith(".assets", StringComparison.OrdinalIgnoreCase))
                        || Regex.IsMatch(fn, @"^level\d+$", RegexOptions.IgnoreCase);
                    if (!isSerialized) continue;
                    var fi = new FileInfo(f);
                    if (fi.Length <= 0 || fi.Length > 536870912) continue;
                    try { process(fn, File.ReadAllBytes(f)); deliveredFiles++; } catch { }
                }
            }
            catch { }
        }

        // 3. StreamingAssets / Addressables bundles
        if (isCancelled == null || !isCancelled())
        {
            string streaming = Path.Combine(dataDir, "StreamingAssets");
            if (Directory.Exists(streaming))
            {
                try
                {
                    var bundles = Directory.GetFiles(streaming, "*.bundle", SearchOption.AllDirectories).Take(400);
                    foreach (string bundle in bundles)
                    {
                        if (isCancelled != null && isCancelled()) break;
                        var fi = new FileInfo(bundle);
                        if (fi.Length <= 0 || fi.Length > 256L * 1024 * 1024) continue;
                        try { ForEachFileInBundle(bundle, serializedFilter, process, isCancelled); } catch { }
                    }
                }
                catch { }
            }
        }

        // 4. Hard-coded UI / battle / system strings compiled into the game DLLs
        if (isCancelled == null || !isCancelled())
        {
            foreach (string dll in new[] { "Assembly-CSharp.dll", "Assembly-CSharp-firstpass.dll" })
            {
                string p = Path.Combine(dataDir, "Managed", dll);
                if (File.Exists(p)) { try { HarvestManagedLiterals(p, list, byOriginal); } catch { } }
            }
        }

        // 5. Pure-English Unity managed literals fallback (when CJK/Naninovel harvest found <30 entries)
        if (list.Count < 30 && (isCancelled == null || !isCancelled()))
        {
            foreach (string dll in new[] { "Assembly-CSharp.dll", "Assembly-CSharp-firstpass.dll" })
            {
                string p = Path.Combine(dataDir, "Managed", dll);
                if (File.Exists(p)) { try { HarvestEnglishManagedLiterals(p, list, byOriginal); } catch { } }
            }
        }

        // 6. Texts XUnity actually saw on screen at runtime but nothing above extracted (true "missed" lines)
        if (isCancelled == null || !isCancelled())
        {
            try { HarvestRuntimeCaptured(root, list, byOriginal); } catch { }
        }

        return list;
    }

    static readonly Regex ReEnglishSentence = new Regex(@"[A-Za-z]{2,}\s+[A-Za-z]{2,}", RegexOptions.Compiled);
    static readonly Regex ReCodeNoise = new Regex(@"(?:UnityEngine\.|System\.|TMPro\.|Shader|Material|Texture|Prefab|Transform|GameObject|Collider|Animator|Rigidbody|AudioClip|Canvas|RectTransform|http://|https://|^\s*m_[A-Z]|^[A-Z][a-z]+[A-Z][a-z]+[A-Z]|_|\.(?:cs|dll|png|jpg|ogg|wav|mp3|ttf|otf|shader|asset|json|xml)\b)", RegexOptions.Compiled);

    static bool LooksLikeNaturalEnglish(string s)
    {
        if (string.IsNullOrWhiteSpace(s)) return false;
        string t = s.Trim();
        if (t.Length < 6 || t.Length > 600) return false;
        foreach (char ch in t) if (ch < 0x20 && ch != '\n' && ch != '\r' && ch != '\t') return false;
        if (!ReEnglishSentence.IsMatch(t)) return false;
        if (ReCodeNoise.IsMatch(t)) return false;
        if (t.Contains("{") && t.Contains("}") && t.Contains(";")) return false;
        if (t.Contains("==") || t.Contains("!=") || t.Contains("->") || t.Contains("::") || t.Contains("\\u")) return false;
        int letters = 0, spaces = 0;
        foreach (char ch in t)
        {
            if ((ch >= 'A' && ch <= 'Z') || (ch >= 'a' && ch <= 'z')) letters++;
            else if (ch == ' ') spaces++;
        }
        return letters >= 5 && spaces >= 1 && (double)letters / t.Length >= 0.50;
    }

    static void HarvestEnglishAssetStrings(string fileName, byte[] b, List<TextEntry> list, Dictionary<string, TextEntry> byOriginal, Func<bool> isCancelled)
    {
        if (b == null || b.Length < 16) return;
        string label = string.IsNullOrEmpty(fileName) ? "assets" : fileName;
        int limit = b.Length - 8;
        for (int i = 0; i < limit; i += 4)
        {
            if ((i & 0x3FFFFF) == 0 && isCancelled != null && isCancelled()) return;
            int n = BitConverter.ToInt32(b, i);
            if (n < 6 || n > 600) continue;
            int s0 = i + 4, end = s0 + n;
            if (end > b.Length) continue;
            byte f0 = b[s0];
            if (f0 < 0x20 || f0 > 0x7E) continue;
            int padEnd = (end + 3) & ~3;
            bool ok = true;
            for (int z = end; z < padEnd && z < b.Length; z++) if (b[z] != 0) { ok = false; break; }
            if (!ok) continue;
            bool hasSpace = false;
            for (int z = s0; z < end; z++)
            {
                byte ch = b[z];
                if (ch == 0 || (ch < 0x20 && ch != 0x0A && ch != 0x0D && ch != 0x09)) { ok = false; break; }
                if (ch == 0x20) hasSpace = true;
            }
            if (!ok || !hasSpace) continue;
            string s;
            try { s = UtfStrict.GetString(b, s0, n); } catch { continue; }
            if (!LooksLikeNaturalEnglish(s)) continue;
            AddHarvested(s, label, i.ToString("X"), "asset-en", list, byOriginal);
            i = padEnd - 4;
        }
    }

    static void HarvestEnglishManagedLiterals(string dllPath, List<TextEntry> list, Dictionary<string, TextEntry> byOriginal)
    {
        byte[] pe = File.ReadAllBytes(dllPath);
        int md = -1;
        for (int i = 0; i + 4 < pe.Length; i++)
            if (pe[i] == 0x42 && pe[i + 1] == 0x53 && pe[i + 2] == 0x4A && pe[i + 3] == 0x42) { md = i; break; }
        if (md < 0) return;
        int verLen = BitConverter.ToInt32(pe, md + 12);
        int p = md + 16 + verLen + 2;
        int streams = BitConverter.ToUInt16(pe, p); p += 2;
        int usStart = -1, usSize = 0;
        for (int s = 0; s < streams && p + 8 < pe.Length; s++)
        {
            int off = BitConverter.ToInt32(pe, p), size = BitConverter.ToInt32(pe, p + 4);
            int nameStart = p + 8, q = nameStart;
            while (q < pe.Length && pe[q] != 0) q++;
            string name = Encoding.ASCII.GetString(pe, nameStart, q - nameStart);
            p = nameStart + (((q - nameStart) + 1 + 3) & ~3);
            if (name == "#US") { usStart = md + off; usSize = size; }
        }
        if (usStart < 0 || usStart + usSize > pe.Length) return;
        string fileLabel = Path.GetFileName(dllPath);
        int x = usStart + 1, usEnd = usStart + usSize;
        while (x < usEnd)
        {
            int b0 = pe[x], len;
            if ((b0 & 0x80) == 0) { len = b0; x += 1; }
            else if ((b0 & 0xC0) == 0x80) { if (x + 1 >= usEnd) break; len = ((b0 & 0x3F) << 8) | pe[x + 1]; x += 2; }
            else { if (x + 3 >= usEnd) break; len = ((b0 & 0x1F) << 24) | (pe[x + 1] << 16) | (pe[x + 2] << 8) | pe[x + 3]; x += 4; }
            if (len <= 0) continue;
            if (x + len > usEnd) break;
            int charBytes = (len - 1) & ~1;
            if (charBytes >= 12)
            {
                string s = Encoding.Unicode.GetString(pe, x, charBytes);
                if (LooksLikeNaturalEnglish(s))
                    AddHarvested(s, fileLabel, (x - usStart).ToString("X"), "code-en", list, byOriginal);
            }
            x += len;
        }
    }

    static readonly Regex ReFormatToken = new Regex(@"\{(\d+)(?::[^{}]*)?\}", RegexOptions.Compiled);

    static bool LooksLikeHumanText(string s)
    {
        if (!Safe(s)) return false;
        if (s.IndexOf('\uFEFF') >= 0 || s.Contains("ぁぃぅぇぉ") || s.Contains("ァィゥェォ")) return false; // TMP line-breaking tables
        foreach (char ch in s)
            if (ch < 0x20 && ch != '\n' && ch != '\r' && ch != '\t') return false;
        if (s.Contains("\n@") || s.Contains("\n#") || s.Contains("\n;")) return false; // raw .nani script source
        string stripped = ReInlineMarkup.Replace(s, "").Trim();
        if ((stripped.Contains("/") || stripped.Contains("\\")) && !stripped.Contains(" ") && !stripped.Contains("。")) return false; // asset paths
        if (stripped.Length > 60 && !ReKana.IsMatch(stripped) && stripped.IndexOfAny("、。！？…「」 \n".ToCharArray()) < 0) return false; // font glyph tables
        if (Regex.IsMatch(stripped, @"^[A-Za-z0-9_\.\-]+$")) return false;
        if (Regex.IsMatch(stripped, @"^[A-Za-z_][A-Za-z0-9_.]*\s*\(")) return false; // script calls like hideSkin('...')
        return true;
    }

    static void AddHarvested(string s, string file, string loc, string kind, List<TextEntry> list, Dictionary<string, TextEntry> byOriginal)
    {
        if (byOriginal.ContainsKey(s)) return;
        var entry = new TextEntry
        {
            File = file,
            Path = loc,
            Kind = kind,
            Original = s,
            Status = "待译",
            Speaker = "",
            Context = "",
            OccurrenceCount = 1,
            AllLocations = file + "#" + loc
        };
        byOriginal[s] = entry;
        list.Add(entry);
    }

    // Generic Unity serialized string harvest: aligned [int32 len][utf8 bytes][zero pad] containing Japanese/CJK
    static void HarvestAssetStrings(string fileName, byte[] b, List<TextEntry> list, Dictionary<string, TextEntry> byOriginal, Func<bool> isCancelled)
    {
        if (b == null || b.Length < 16) return;
        string label = string.IsNullOrEmpty(fileName) ? "assets" : fileName;
        int limit = b.Length - 8;
        for (int i = 0; i < limit; i += 4)
        {
            if ((i & 0x3FFFFF) == 0 && isCancelled != null && isCancelled()) return;
            int n = BitConverter.ToInt32(b, i);
            if (n < 3 || n > 1800) continue;
            int s0 = i + 4, end = s0 + n;
            if (end > b.Length) continue;
            byte f0 = b[s0];
            if ((f0 < 0x20 && f0 != 0x0A) || (f0 >= 0x80 && f0 < 0xC2) || f0 > 0xF4) continue;
            int padEnd = (end + 3) & ~3;
            bool ok = true;
            for (int z = end; z < padEnd && z < b.Length; z++) if (b[z] != 0) { ok = false; break; }
            if (!ok) continue;
            bool cjk = false;
            for (int z = s0; z < end; z++)
            {
                byte ch = b[z];
                if (ch == 0) { ok = false; break; }
                if (ch >= 0xE3 && ch <= 0xE9) cjk = true;
            }
            if (!ok || !cjk) continue;
            string s;
            try { s = UtfStrict.GetString(b, s0, n); } catch { continue; }
            if (!LooksLikeHumanText(s)) continue;
            AddHarvested(s, label, i.ToString("X"), "asset", list, byOriginal);
            i = padEnd - 4;
        }
    }

    // ECMA-335 #US heap: every C# string literal compiled into Assembly-CSharp.dll
    static void HarvestManagedLiterals(string dllPath, List<TextEntry> list, Dictionary<string, TextEntry> byOriginal)
    {
        byte[] pe = File.ReadAllBytes(dllPath);
        int md = -1;
        for (int i = 0; i + 4 < pe.Length; i++)
            if (pe[i] == 0x42 && pe[i + 1] == 0x53 && pe[i + 2] == 0x4A && pe[i + 3] == 0x42) { md = i; break; }
        if (md < 0) return;
        int verLen = BitConverter.ToInt32(pe, md + 12);
        int p = md + 16 + verLen + 2;
        int streams = BitConverter.ToUInt16(pe, p); p += 2;
        int usStart = -1, usSize = 0;
        for (int s = 0; s < streams && p + 8 < pe.Length; s++)
        {
            int off = BitConverter.ToInt32(pe, p), size = BitConverter.ToInt32(pe, p + 4);
            int nameStart = p + 8, q = nameStart;
            while (q < pe.Length && pe[q] != 0) q++;
            string name = Encoding.ASCII.GetString(pe, nameStart, q - nameStart);
            p = nameStart + (((q - nameStart) + 1 + 3) & ~3);
            if (name == "#US") { usStart = md + off; usSize = size; }
        }
        if (usStart < 0 || usStart + usSize > pe.Length) return;
        string fileLabel = Path.GetFileName(dllPath);
        int x = usStart + 1, usEnd = usStart + usSize;
        while (x < usEnd)
        {
            int b0 = pe[x], len;
            if ((b0 & 0x80) == 0) { len = b0; x += 1; }
            else if ((b0 & 0xC0) == 0x80) { if (x + 1 >= usEnd) break; len = ((b0 & 0x3F) << 8) | pe[x + 1]; x += 2; }
            else { if (x + 3 >= usEnd) break; len = ((b0 & 0x1F) << 24) | (pe[x + 1] << 16) | (pe[x + 2] << 8) | pe[x + 3]; x += 4; }
            if (len <= 0) continue;
            if (x + len > usEnd) break;
            int charBytes = (len - 1) & ~1;
            if (charBytes >= 2)
            {
                string s = Encoding.Unicode.GetString(pe, x, charBytes);
                if (ReCjkOrKana.IsMatch(s) && LooksLikeHumanText(s))
                    AddHarvested(s, fileLabel, (x - usStart).ToString("X"), ReFormatToken.IsMatch(s) ? "code-format" : "code", list, byOriginal);
            }
            x += len;
        }
    }

    static void HarvestRuntimeCaptured(string root, List<TextEntry> list, Dictionary<string, TextEntry> byOriginal)
    {
        string autoGen = Path.Combine(Path.GetDirectoryName(Target(root)), "_AutoGeneratedTranslations.txt");
        if (!File.Exists(autoGen)) return;
        int n = 0;
        foreach (string line in File.ReadLines(autoGen, Encoding.UTF8))
        {
            string k, v;
            if (!XUnityCodec.TrySplitPair(line, out k, out v)) continue;
            if (!Safe(k)) continue;
            if (Regex.Matches(k, @"\d+").Count >= 3) continue; // live stat panels (HP/SP numbers) change every frame
            n++;
            AddHarvested(k, "游戏运行时抓取", n.ToString(), "runtime", list, byOriginal);
        }
    }

    public static List<TextEntry> ScanBufferForTest(byte[] b)
    {
        var list = new List<TextEntry>();
        var byOriginal = new Dictionary<string, TextEntry>(StringComparer.Ordinal);
        ScanSerializedNaninovelBuffer(b, list, byOriginal, null);
        return list;
    }

    static void ScanSerializedNaninovelBuffer(byte[] b, List<TextEntry> list, Dictionary<string, TextEntry> byOriginal, Func<bool> isCancelled)
    {
        if (b == null || b.Length < 32) return;
        for (int i = 8; i < b.Length - 12; i += 4)
        {
            if ((i & 0xFFFF) == 0 && isCancelled != null && isCancelled()) return;
            if (b[i] != 126 || b[i - 4] < 2 || b[i - 4] > 12 || b[i - 3] != 0) continue;
            int count = BitConverter.ToInt32(b, i - 8);
            if (count < 1 || count > 30000) continue;
            int p = i - 4;
            try
            {
                if (i < 20) continue;
                int hashLen = BitConverter.ToInt32(b, i - 20);
                if (hashLen < 5 || hashLen > 12) continue;
                int q = i - 20;
                if (!ReHexHash.IsMatch(ReadAlignedUtf8(b, ref q))) continue;

                string name = null;
                for (int j = i - 24; j >= Math.Max(0, i - 540); j -= 4)
                {
                    int n = BitConverter.ToInt32(b, j);
                    if (n > 0 && n <= 512 && j + 4 + ((n + 3) & ~3) == i - 20)
                    {
                        q = j;
                        name = ReadAlignedUtf8(b, ref q);
                        break;
                    }
                }
                if (string.IsNullOrEmpty(name)) continue;

                int k = 0;
                while (k < count && ReadAlignedUtf8(b, ref p).StartsWith("~", StringComparison.Ordinal)) k++;
                if (k != count || p + 4 > b.Length || BitConverter.ToInt32(b, p) != count) continue;
                p += 4;

                var vals = new List<string>(count);
                for (k = 0; k < count; k++) vals.Add(ReadAlignedUtf8(b, ref p));

                for (k = 0; k < count; k++)
                {
                    string s = vals[k];
                    if (string.IsNullOrEmpty(s)) continue;
                    string loc = name + "#" + (k + 1);
                    TextEntry existing;
                    if (byOriginal.TryGetValue(s, out existing))
                    {
                        existing.OccurrenceCount++;
                        if (existing.OccurrenceCount <= 8)
                            existing.AllLocations = string.IsNullOrEmpty(existing.AllLocations) ? loc : existing.AllLocations + "; " + loc;
                        else if (existing.OccurrenceCount == 9)
                            existing.AllLocations += " (+更多)";
                        continue;
                    }

                    string prev = k > 0 ? CompactSnippet(vals[k - 1]) : "";
                    string next = k + 1 < count ? CompactSnippet(vals[k + 1]) : "";
                    string ctx = BuildContextSummary(prev, next);
                    string speaker = GuessSpeaker(s, prev);
                    bool safe = Safe(s);

                    var entry = new TextEntry
                    {
                        File = name,
                        Path = (k + 1).ToString(),
                        Kind = "nani",
                        Original = s,
                        Status = safe ? "待译" : "跳过",
                        Speaker = speaker,
                        Context = ctx,
                        OccurrenceCount = 1,
                        AllLocations = loc
                    };
                    byOriginal[s] = entry;
                    list.Add(entry);
                }
                AddJoinedFragments(name, vals, list, byOriginal);
                i = p - 4;
            }
            catch (InvalidDataException) { }
            catch (ArgumentException) { }
            catch (IndexOutOfRangeException) { }
        }
    }

    static string CompactSnippet(string s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";
        string clean = ReInlineMarkup.Replace(s, "").Replace("\r", " ").Replace("\n", " ").Trim();
        return clean.Length > 45 ? clean.Substring(0, 45) + "…" : clean;
    }

    const string ContinuationStarts = "、，。．！？!?…‥）)」』】～〜ー♥♡";

    // Naninovel splits one printed line at inline [i]/[br]/wait commands into several managed-text fragments;
    // the game then shows them concatenated ("私は…" + "、私の故郷は…" + "<br>でも…"). Rebuild those full lines.
    static bool ShouldJoin(string cur, string next)
    {
        if (string.IsNullOrEmpty(cur) || string.IsNullOrEmpty(next)) return false;
        if (next.StartsWith("<br>", StringComparison.OrdinalIgnoreCase)) return true;
        if (ContinuationStarts.IndexOf(next[0]) >= 0) return true;
        string c = ReInlineMarkup.Replace(cur, "").Trim();
        if (c.Length == 0) return true;
        char last = c[c.Length - 1];
        if (last == '、' || last == '，') return true;
        if (c.Length <= 4 && (last == '…' || last == '‥')) return true;
        if (!ReCjkOrKana.IsMatch(c)) return true; // pure punctuation fragment like "……"
        return false;
    }

    static void AddJoinedFragments(string scriptName, List<string> vals, List<TextEntry> list, Dictionary<string, TextEntry> byOriginal)
    {
        if (vals == null || vals.Count < 2) return;
        for (int k = 0; k < vals.Count - 1; k++)
        {
            if (!ShouldJoin(vals[k], vals[k + 1])) continue;
            var sb = new StringBuilder(vals[k]);
            for (int m = k + 1; m < vals.Count && m <= k + 4; m++)
            {
                if (!ShouldJoin(vals[m - 1], vals[m])) break;
                sb.Append(vals[m]);
                string joined = sb.ToString();
                if (joined.Length > 600 || !Safe(joined) || byOriginal.ContainsKey(joined)) continue;
                var entry = new TextEntry
                {
                    File = scriptName,
                    Path = (k + 1) + "-" + (m + 1),
                    Kind = "nani-joined",
                    Original = joined,
                    Status = "待译",
                    Speaker = "",
                    Context = BuildContextSummary(k > 0 ? CompactSnippet(vals[k - 1]) : "", m + 1 < vals.Count ? CompactSnippet(vals[m + 1]) : ""),
                    OccurrenceCount = 1,
                    AllLocations = scriptName + "#" + (k + 1) + "-" + (m + 1)
                };
                byOriginal[joined] = entry;
                list.Add(entry);
            }
        }
    }

    static string BuildContextSummary(string prev, string next)
    {
        if (string.IsNullOrEmpty(prev) && string.IsNullOrEmpty(next)) return "";
        if (!string.IsNullOrEmpty(prev) && !string.IsNullOrEmpty(next)) return "上:" + prev + " | 下:" + next;
        return !string.IsNullOrEmpty(prev) ? "上:" + prev : "下:" + next;
    }

    static string GuessSpeaker(string current, string prev)
    {
        if (string.IsNullOrWhiteSpace(current)) return "";
        var m = Regex.Match(current, @"^([ぁ-ヿ一-龥A-Za-z0-9_・]{1,14})[：:](.+)$");
        if (m.Success) return m.Groups[1].Value.Trim();
        var m2 = Regex.Match(current, @"^【([ぁ-ヿ一-龥A-Za-z0-9_・]{1,14})】");
        if (m2.Success) return m2.Groups[1].Value.Trim();
        if ((current.StartsWith("「") || current.StartsWith("『")) && !string.IsNullOrEmpty(prev) && prev.Length <= 12 && !prev.Contains("。") && !prev.Contains("、") && !prev.Contains("「"))
            return prev;
        return "";
    }

    public static bool Safe(string s)
    {
        if (string.IsNullOrWhiteSpace(s)) return false;
        string trimmed = s.Trim();
        if (trimmed.Length < 1 || trimmed.Length > 1200) return false;
        if (trimmed.StartsWith("@") || trimmed.StartsWith("#") || trimmed.StartsWith(";")) return false;
        if (trimmed.Contains("://") || ReResourceExt.IsMatch(trimmed)) return false;

        // Strip inline rich-text/variables/commands to check if real natural Japanese/CJK or English sentence remains
        string stripped = ReInlineMarkup.Replace(trimmed, "").Trim();
        if (string.IsNullOrWhiteSpace(stripped)) return false;
        if (!ReCjkOrKana.IsMatch(stripped) && !LooksLikeNaturalEnglish(stripped)) return false;
        // Reject raw key=value lines (e.g., broken dictionary lines)
        if (stripped.Contains("=") && Regex.IsMatch(stripped, @"^[A-Za-z0-9_.-]+\s*=")) return false;
        return true;
    }

    public static bool Pair(string s, string t)
    {
        if (!Safe(s) || !PlaceholderProtector.Valid(s,t)) return false;
        string tr = t.Trim();
        if (tr == s.Trim()) return false;
        string trStripped = ReInlineMarkup.Replace(tr, "").Trim();
        if (string.IsNullOrWhiteSpace(trStripped)) return false;
        // Must contain at least one Chinese character if source contained Japanese kana/CJK
        if (!ReHan.IsMatch(trStripped)) return false;

        // Reject completely untranslated Japanese lines where kana dominates
        int kanaCount = ReKana.Matches(trStripped).Count;
        int hanCount = ReHan.Matches(trStripped).Count;
        if (kanaCount >= 4 && kanaCount > hanCount) return false;
        return true;
    }

    public static string Target(string root)
    {
        return Path.Combine(root, "BepInEx", "Translation", "zh-CN", "Text", "Hanhua10-Story.txt");
    }

    public static string ProgressLogPath(string root)
    {
        return Path.Combine(root, "BepInEx", "Translation", "zh-CN", "Text", "Hanhua10-Progress.log");
    }

    public static string CheckpointPath(string root)
    {
        return Path.Combine(root, "BepInEx", "Translation", "zh-CN", "Text", "Hanhua10-Checkpoint.json");
    }

    public static string GlossaryPath(string root)
    {
        return Path.Combine(root, "Hanhua10-Glossary.tsv");
    }

    public static void Load(string root, Dictionary<string, string> map, HashSet<string> allowedKeys = null)
    {
        string target = Target(root);
        string dir = Path.GetDirectoryName(target);
        string autoGenFile = Path.Combine(dir, "_AutoGeneratedTranslations.txt");
        string[] dictFiles =
        {
            autoGenFile,
            Path.Combine(dir, "HanhuaCache.txt"),
            target
        };
        foreach (string f in dictFiles)
        {
            if (!File.Exists(f)) continue;
            bool filterByAllowed = allowedKeys != null && !string.Equals(f, autoGenFile, StringComparison.OrdinalIgnoreCase);
            try
            {
                foreach (string line in File.ReadLines(f, Encoding.UTF8))
                {
                    if (line.StartsWith("r:\"", StringComparison.Ordinal) || line.StartsWith("sr:\"", StringComparison.Ordinal)) continue;
                    string k, v;
                    if (XUnityCodec.TrySplitPair(line, out k, out v))
                    {
                        if (filterByAllowed && !allowedKeys.Contains(k)) continue;
                        v = Translator10.CleanPollutedTranslation(v, false);
                        if (Pair(k, v)) map[k] = v;
                    }
                }
            }
            catch { }
        }

        // Replay append-only crash-safe progress journal on top (recovers batches translated right before a hard exit)
        string journal = ProgressLogPath(root);
        if (File.Exists(journal))
        {
            try
            {
                foreach (string line in File.ReadLines(journal, Encoding.UTF8))
                {
                    string[] parts = line.Split('\t');
                    if (parts.Length < 2) continue;
                    string k = XUnityCodec.Unescape(parts[0]);
                    string v = XUnityCodec.Unescape(parts[1]);
                    string prov = parts.Length >= 3 ? parts[2].Trim() : "";
                    v = Translator10.CleanPollutedTranslation(v, prov.IndexOf("proofread", StringComparison.OrdinalIgnoreCase) >= 0);
                    if (Pair(k, v)) map[k] = v;
                }
            }
            catch { }
        }

        // 10.6：内置 UI 术语永远压过同一键上的老版机翻值（ロード=路 / オート=汽车 / 非表示=隐 之类）。
        // 只覆盖已存在的键，不往词典里注入游戏里没有的条目。
        foreach (var kv in BuiltinUiTerms)
            if (map.ContainsKey(kv.Key)) map[kv.Key] = kv.Value;
    }

    public static void AppendProgress(string root, IEnumerable<KeyValuePair<string, string>> batchPairs, string providerTag)
    {
        string journal = ProgressLogPath(root);
        Directory.CreateDirectory(Path.GetDirectoryName(journal));
        string ts = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
        var lines = new List<string>();
        foreach (var kv in batchPairs)
        {
            if (!Pair(kv.Key, kv.Value)) continue;
            lines.Add(XUnityCodec.Escape(kv.Key) + "\t" + XUnityCodec.Escape(kv.Value) + "\t" + (providerTag ?? "google") + "\t" + ts);
        }
        if (lines.Count > 0)
            File.AppendAllLines(journal, lines, new UTF8Encoding(false));
    }

    public static string UiDictTarget(string root)
    {
        return Path.Combine(root, "BepInEx", "Translation", "zh-CN", "Text", "Hanhua10-UI.txt");
    }

    static readonly KeyValuePair<string, string>[] BuiltinUiTerms =
    {
        new KeyValuePair<string, string>("Auto", "自动"),
        new KeyValuePair<string, string>("AUTO", "自动"),
        new KeyValuePair<string, string>("オート", "自动"),
        new KeyValuePair<string, string>("Skip", "跳过"),
        new KeyValuePair<string, string>("SKIP", "跳过"),
        new KeyValuePair<string, string>("スキップ", "跳过"),
        new KeyValuePair<string, string>("Hide", "隐藏"),
        new KeyValuePair<string, string>("HIDE", "隐藏"),
        new KeyValuePair<string, string>("非表示", "隐藏"),
        new KeyValuePair<string, string>("ウィンドウ消去", "隐藏"),
        new KeyValuePair<string, string>("Log", "日志"),
        new KeyValuePair<string, string>("LOG", "日志"),
        new KeyValuePair<string, string>("Backlog", "记录"),
        new KeyValuePair<string, string>("BACKLOG", "记录"),
        new KeyValuePair<string, string>("バックログ", "记录"),
        new KeyValuePair<string, string>("ログ", "日志"),
        new KeyValuePair<string, string>("Save", "保存"),
        new KeyValuePair<string, string>("SAVE", "保存"),
        new KeyValuePair<string, string>("セーブ", "保存"),
        new KeyValuePair<string, string>("Load", "读取"),
        new KeyValuePair<string, string>("LOAD", "读取"),
        new KeyValuePair<string, string>("ロード", "读取"),
        new KeyValuePair<string, string>("Q.Save", "快存"),
        new KeyValuePair<string, string>("Q.SAVE", "快存"),
        new KeyValuePair<string, string>("Quick Save", "快速保存"),
        new KeyValuePair<string, string>("クイックセーブ", "快存"),
        new KeyValuePair<string, string>("Q.Load", "快读"),
        new KeyValuePair<string, string>("Q.LOAD", "快读"),
        new KeyValuePair<string, string>("Quick Load", "快速读取"),
        new KeyValuePair<string, string>("クイックロード", "快读"),
        new KeyValuePair<string, string>("Config", "设置"),
        new KeyValuePair<string, string>("CONFIG", "设置"),
        new KeyValuePair<string, string>("Settings", "设置"),
        new KeyValuePair<string, string>("SETTINGS", "设置"),
        new KeyValuePair<string, string>("Option", "选项"),
        new KeyValuePair<string, string>("Options", "选项"),
        new KeyValuePair<string, string>("コンフィグ", "设置"),
        new KeyValuePair<string, string>("設定", "设置"),
        new KeyValuePair<string, string>("Title", "标题"),
        new KeyValuePair<string, string>("TITLE", "标题"),
        new KeyValuePair<string, string>("タイトル", "标题"),
        new KeyValuePair<string, string>("タイトルへ", "返回标题"),
        new KeyValuePair<string, string>("Tips", "提示"),
        new KeyValuePair<string, string>("TIPS", "提示"),
        new KeyValuePair<string, string>("Voice", "语音"),
        new KeyValuePair<string, string>("VOICE", "语音"),
        new KeyValuePair<string, string>("ボイス", "语音"),
        new KeyValuePair<string, string>("SE", "音效"),
        new KeyValuePair<string, string>("BGM", "音乐"),
        new KeyValuePair<string, string>("SFX", "音效"),
        new KeyValuePair<string, string>("Volume", "音量"),
        new KeyValuePair<string, string>("Gallery", "画廊"),
        new KeyValuePair<string, string>("CG", "CG"),
        new KeyValuePair<string, string>("Scene", "回想"),
        new KeyValuePair<string, string>("回想", "回想"),
        new KeyValuePair<string, string>("Start", "开始"),
        new KeyValuePair<string, string>("New Game", "开始游戏"),
        new KeyValuePair<string, string>("Continue", "继续游戏"),
        new KeyValuePair<string, string>("Exit", "退出"),
        new KeyValuePair<string, string>("Quit", "退出"),
        new KeyValuePair<string, string>("Close", "关闭"),
        new KeyValuePair<string, string>("Back", "返回"),
        new KeyValuePair<string, string>("Return", "返回"),
        new KeyValuePair<string, string>("Yes", "是"),
        new KeyValuePair<string, string>("No", "否"),
        new KeyValuePair<string, string>("OK", "确定"),
        new KeyValuePair<string, string>("Cancel", "取消"),
        new KeyValuePair<string, string>("はい", "是"),
        new KeyValuePair<string, string>("いいえ", "否"),
        new KeyValuePair<string, string>("戻る", "返回"),
        new KeyValuePair<string, string>("閉じる", "关闭"),
        new KeyValuePair<string, string>("決定", "确定"),
        new KeyValuePair<string, string>("キャンセル", "取消"),
        new KeyValuePair<string, string>("はじめから", "从头开始"),
        new KeyValuePair<string, string>("つづきから", "继续游戏"),
        new KeyValuePair<string, string>("おわる", "退出游戏"),
        new KeyValuePair<string, string>("終了", "退出"),
        new KeyValuePair<string, string>("文字速度", "文字速度"),
        new KeyValuePair<string, string>("オート速度", "自动速度"),
        new KeyValuePair<string, string>("フルスクリーン", "全屏"),
        new KeyValuePair<string, string>("ウィンドウ", "窗口模式"),
        new KeyValuePair<string, string>("既読スキップ", "跳过已读"),
        new KeyValuePair<string, string>("未読スキップ", "强制快进"),
        // —— 10.6 追加：老版机翻高频错译（日文菜单/设置/战斗标签） ——
        new KeyValuePair<string, string>("効果音演出", "音效演出"),
        new KeyValuePair<string, string>("SE音量", "音效音量"),
        new KeyValuePair<string, string>("ボイス音量", "语音音量"),
        new KeyValuePair<string, string>("マスター音量", "主音量"),
        new KeyValuePair<string, string>("全解放", "全部解锁"),
        new KeyValuePair<string, string>("郷長", "乡长"),
        new KeyValuePair<string, string>("基本", "基本"),
        new KeyValuePair<string, string>("テキスト", "文本"),
        new KeyValuePair<string, string>("アイテム", "道具"),
        new KeyValuePair<string, string>("あと", "还剩"),
        new KeyValuePair<string, string>("既読のみ", "仅已读"),
        new KeyValuePair<string, string>("文字表示速度", "文字显示速度"),
        new KeyValuePair<string, string>("オート待機時間", "自动等待时间"),
        new KeyValuePair<string, string>("スキップ設定", "跳过设置"),
        new KeyValuePair<string, string>("画面モード", "画面模式"),
        new KeyValuePair<string, string>("画質", "画质"),
        new KeyValuePair<string, string>("解像度", "分辨率"),
        new KeyValuePair<string, string>("ノーマル", "普通"),
        new KeyValuePair<string, string>("イージー", "简单"),
        new KeyValuePair<string, string>("ランダム", "随机"),
        new KeyValuePair<string, string>("乱れ撃ち", "乱射"),
        new KeyValuePair<string, string>("二連射", "二连射"),
        new KeyValuePair<string, string>("貫通矢", "穿透箭"),
        new KeyValuePair<string, string>("獲得したアイテム", "获得的道具"),
        new KeyValuePair<string, string>("背に腹は代えられない", "这也是没办法的事。")
    };

    public static void WriteUiGlossaryAndSanitizeAutoGen(string root)
    {
        string uiFile = UiDictTarget(root);
        Directory.CreateDirectory(Path.GetDirectoryName(uiFile));
        var uiMap = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var kv in BuiltinUiTerms) uiMap[kv.Key] = kv.Value;

        string tmp = uiFile + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllLines(tmp, uiMap.Select(kv => XUnityCodec.Escape(kv.Key) + "=" + XUnityCodec.Escape(kv.Value)), new UTF8Encoding(false));
        Unity10.Commit(root,tmp,uiFile);

        // Clean known bad MT entries (like Auto=汽车, ロード=路, Hide=隐) from every dictionary file so our UI glossary wins.
        // 10.6：原先只清 _AutoGeneratedTranslations.txt，但 HanhuaCache.txt / Hanhua10-Story.txt 里的同名坏值优先级更高，
        //       会把术语表盖掉（游戏里实测菜单仍显示「路 / 汽车 / 隐」就是这个原因），所以三个文件都要清。
        string textDir = Path.GetDirectoryName(uiFile);
        string[] dictFiles =
        {
            Path.Combine(textDir, "_AutoGeneratedTranslations.txt"),
            Path.Combine(textDir, "HanhuaCache.txt"),
            Path.Combine(textDir, "Hanhua10-Story.txt")
        };
        foreach (string dictFile in dictFiles)
        {
            if (!File.Exists(dictFile)) continue;
            try
            {
                var lines = File.ReadAllLines(dictFile, Encoding.UTF8);
                var cleaned = new List<string>(lines.Length);
                bool modified = false;
                foreach (string line in lines)
                {
                    string k, v;
                    if (XUnityCodec.TrySplitPair(line, out k, out v))
                    {
                        string better;
                        if (uiMap.TryGetValue(k.Trim(), out better) && !string.Equals(v.Trim(), better, StringComparison.Ordinal))
                        {
                            cleaned.Add(XUnityCodec.Escape(k) + "=" + XUnityCodec.Escape(better));
                            modified = true;
                            continue;
                        }
                    }
                    cleaned.Add(line);
                }
                if (modified)
                {
                    string tmpDict = dictFile + "." + Guid.NewGuid().ToString("N") + ".tmp";
                    File.WriteAllLines(tmpDict, cleaned, new UTF8Encoding(false));
                    Unity10.Commit(root,tmpDict,dictFile);
                }
            }
            catch { }
        }
    }

    static string BuildXUnityRegexRule(string srcTemplate, string dstTemplate)
    {
        try
        {
            var matches = ReFormatToken.Matches(srcTemplate);
            if (matches.Count == 0 || matches.Count > 6) return "";
            var groupMap = new Dictionary<string, int>(StringComparer.Ordinal);
            var rx = new StringBuilder("^");
            int last = 0, grp = 0;
            foreach (Match m in matches)
            {
                if (m.Index > last) rx.Append(Regex.Escape(srcTemplate.Substring(last, m.Index - last)));
                grp++;
                string idx = m.Groups[1].Value;
                if (!groupMap.ContainsKey(idx)) groupMap[idx] = grp;
                rx.Append("(.+?)");
                last = m.Index + m.Length;
            }
            if (last < srcTemplate.Length) rx.Append(Regex.Escape(srcTemplate.Substring(last)));
            rx.Append("$");

            bool allMapped = true;
            string repl = ReFormatToken.Replace(dstTemplate, m =>
            {
                int g;
                if (groupMap.TryGetValue(m.Groups[1].Value, out g)) return "$" + g;
                allMapped = false;
                return m.Value;
            });
            if (!allMapped) return "";
            string patEsc = rx.ToString().Replace("\r", "").Replace("\n", "\\n").Replace("\"", "\\\"");
            string valEsc = XUnityCodec.Escape(repl);
            return "r:\"" + patEsc + "\"=" + valEsc;
        }
        catch { return ""; }
    }

    static string CleanTranslationDisplay(string v)
    {
        if (string.IsNullOrEmpty(v)) return "";
        string s = v.Replace("\\n", "\n");
        s = Regex.Replace(s, @"(?:\r?\n)?\s*/no_think\s*$", "", RegexOptions.IgnoreCase).Trim();
        return s;
    }

    public static void Save(string root, Dictionary<string, string> map)
    {
        string f = Target(root);
        Directory.CreateDirectory(Path.GetDirectoryName(f));
        WriteUiGlossaryAndSanitizeAutoGen(root);

        var writtenKeys = new HashSet<string>(StringComparer.Ordinal);
        var validLines = new List<string>(map.Count * 2);

        Action<string, string> addEntry = (rawKey, rawVal) =>
        {
            if (string.IsNullOrWhiteSpace(rawKey) || string.IsNullOrWhiteSpace(rawVal)) return;
            if (!writtenKeys.Add(rawKey)) return;
            validLines.Add(XUnityCodec.Escape(rawKey) + "=" + XUnityCodec.Escape(rawVal));
        };

        foreach (var kv in map)
        {
            if (kv.Key.StartsWith("r:\"", StringComparison.Ordinal) || kv.Key.StartsWith("sr:\"", StringComparison.Ordinal)) continue;
            if (!Pair(kv.Key, kv.Value)) continue;
            string cleanVal = CleanTranslationDisplay(kv.Value);

            // 1. Exact original key
            addEntry(kv.Key, kv.Value);

            // 2. Normalized key matching XUnity IgnoreWhitespaceInDialogue=True (strips literal \n, real newlines, edge spaces)
            string noLitNewline = kv.Key.Replace("\\n", "\n").Trim();
            if (noLitNewline != kv.Key) addEntry(noLitNewline, cleanVal);

            string compact = Regex.Replace(noLitNewline, @"\s+", "");
            if (compact.Length >= 2 && compact != noLitNewline) addEntry(compact, cleanVal.Replace("\n", ""));

            // 3. Markup-stripped key (if Naninovel stripped <color>/<ruby> tags before XUnity intercepted)
            string stripped = ReInlineMarkup.Replace(noLitNewline, "").Trim();
            if (stripped.Length >= 2 && stripped != noLitNewline && ReCjkOrKana.IsMatch(stripped))
            {
                string strippedVal = ReInlineMarkup.Replace(cleanVal, "").Trim();
                if (!string.IsNullOrWhiteSpace(strippedVal)) addEntry(stripped, strippedVal);
            }

            // 4. Dynamic C# format templates ({0}, {1:00}, etc.) -> XUnity regex rule r:"^...$"=...$1...
            if (ReFormatToken.IsMatch(noLitNewline) && ReFormatToken.IsMatch(cleanVal))
            {
                string rxRule = BuildXUnityRegexRule(noLitNewline, cleanVal);
                if (!string.IsNullOrEmpty(rxRule) && writtenKeys.Add(rxRule))
                    validLines.Add(rxRule);
            }
        }

        // P0-03: Merge existing on-disk dictionary BEFORE writing temp, then perform ONE atomic Commit (never overwrite-then-append)
        var oldLines = new List<string>();
        if (File.Exists(f))
        {
            oldLines.AddRange(File.ReadAllLines(f, Encoding.UTF8));
        }

        var writtenPatterns = new HashSet<string>(StringComparer.Ordinal);
        Func<string, string> extractRulePattern = ruleLine =>
        {
            string tl = (ruleLine ?? "").TrimStart();
            if (!tl.StartsWith("r:\"", StringComparison.Ordinal) && !tl.StartsWith("sr:\"", StringComparison.Ordinal)) return null;
            int eqIdx = tl.IndexOf("\"=", StringComparison.Ordinal);
            return eqIdx > 0 ? tl.Substring(0, eqIdx + 1) : tl.Trim();
        };
        foreach (string line in validLines)
        {
            string pat = extractRulePattern(line);
            if (pat != null) writtenPatterns.Add(pat);
        }

        int restoredCount = 0;
        if (oldLines.Count > 0)
        {
            foreach (string line in oldLines)
            {
                string pat = extractRulePattern(line);
                if (pat != null)
                {
                    if (writtenPatterns.Add(pat)) { validLines.Add(line); restoredCount++; }
                    continue;
                }
                string k, v;
                if (!XUnityCodec.TrySplitPair(line, out k, out v) || string.IsNullOrWhiteSpace(k)) continue;
                if (writtenKeys.Add(k)) { validLines.Add(line); restoredCount++; }
            }
        }

        string temp = f + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllLines(temp, validLines, new UTF8Encoding(false));
        Unity10.Commit(root, temp, f);

        try
        {
            string diag = Path.Combine(Path.GetDirectoryName(f), "Hanhua10-SaveDiag.log");
            File.AppendAllText(diag, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")
                + " map=" + map.Count + " totalWritten=" + validLines.Count
                + " oldLines=" + oldLines.Count + " restored=" + restoredCount + Environment.NewLine, new UTF8Encoding(false));
        }
        catch { }
    }
}
