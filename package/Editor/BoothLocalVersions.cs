using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace Uragirimono.BoothLibrary
{
    [Serializable]
    public class BoothVersionEvidence
    {
        public string version, path, kind, excerpt, identity;
        public int line;
        public float confidence;
    }

    public static class BoothLocalVersions
    {
        static readonly Regex Token = new Regex(@"(?i)(?:(?:^|[^a-z0-9])v(?:er(?:sion)?)?[\s._:-]*|バージョン\s*[:：]?\s*|버전\s*[:：]?\s*)(\d+(?:[._]\d+){0,3}(?:-(?:alpha|beta|rc|pre|preview|dev)(?:[.-]?\d+)*)?[a-z]?)(?![a-z0-9])");
        static readonly Regex Dependency = new Regex(@"(?i)\b(?:Unity|VRChat|VRCFT|SDK|NDMF|VRCFury|Poiyomi|lilToon|Final\s*IK|Modular\s*Avatar)\b|以上|以下|以降|以前|必要|動作環境|推奨|required|requires|minimum|or later|compatible|schema|preset version");
        static readonly Regex Declaration = new Regex(@"(?i)\b(?<mods>(?:(?:public|private|protected|internal|static|const|readonly)\s+)*)string\s+(?<id>[a-z_]\w*)\s*(?:=|=>)\s*""(?<value>[^""\r\n]{1,60})""");
        static readonly HashSet<string> Excluded = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "lib", "libs", "thirdparty", "third party", "third-party", "dependencies", "node_modules", ".git", "backup", "backups", "old", "obsolete", "deprecated", "_hdiff", "hdiff", "poiyomi", "liltoon", "vrcfury", "ndmf", "modularavatar"
        };
        static readonly Regex Archive = new Regex(@"(?i)\.(zip|unitypackage|7z|rar)$");
        static readonly Regex Supplemental = new Regex(@"(?i)(?:^|[ _-])(dlc\d*|psd|manual|support|readme|texture|materials?|omake)(?:$|[ _-])");

        public sealed class Report
        {
            public int checkedItems, detected, conflicts;
            public override string ToString() { return L.F("폴더 {0}개 확인 · 버전 후보 {1}개 · 충돌 {2}개", checkedItems, detected, conflicts); }
        }

        public static Report ScanAll(bool force = false, bool progress = false)
        {
            var report = new Report();
            var entries = BoothLibraryDB.Data.entries.Where(e => BoothLibraryDB.ExistingFolders(e).Count > 0).ToList();
            try
            {
                foreach (var entry in entries)
                {
                    if (progress) EditorUtility.DisplayProgressBar(L.T("기존 폴더 버전 찾기"), entry.name, report.checkedItems / (float)Math.Max(1, entries.Count));
                    Scan(entry, force, false);
                    report.checkedItems++;
                    if (!string.IsNullOrEmpty(entry.detectedVersion)) report.detected++;
                    if (entry.localVersionConflict) report.conflicts++;
                }
                if (entries.Count > 0) BoothLibraryDB.Save();
            }
            finally { if (progress) EditorUtility.ClearProgressBar(); }
            return report;
        }

        static System.Diagnostics.Stopwatch progressClock;
        static double progressShown;
        static bool progressVisible;

        // 잠깐 걸리는 폴더는 그냥 지나가고, 오래 걸릴 때만 진행 막대를 띄운다.
        static void Tick(string info, float fraction)
        {
            if (progressClock == null) return;
            double now = progressClock.Elapsed.TotalSeconds;
            if (now < 0.25 || now - progressShown < 0.05) return;
            progressShown = now; progressVisible = true;
            EditorUtility.DisplayProgressBar(L.T("버전 정보 찾는 중…"), info ?? "", Mathf.Clamp01(fraction));
        }

        public static bool Scan(BoothEntry entry, bool force = false, bool save = true, bool progress = false)
        {
            if (!progress) return ScanCore(entry, force, save);
            progressClock = System.Diagnostics.Stopwatch.StartNew(); progressShown = 0; progressVisible = false;
            try { return ScanCore(entry, force, save); }
            finally
            {
                progressClock = null;
                if (progressVisible) EditorUtility.ClearProgressBar();
            }
        }

        static bool ScanCore(BoothEntry entry, bool force, bool save)
        {
            var roots = BoothLibraryDB.ExistingFolders(entry);
            if (roots.Count == 0) return false;
            var paths = Enumerate(roots);
            var item = BoothVersions.Purchase(entry);
            var aliases = (item == null ? Enumerable.Empty<string>() : (item.files ?? new List<string>()).Where(f => Archive.IsMatch(f) && BoothVersions.VersionOf(f).Length > 0 && !Supplemental.IsMatch(f)).Select(BoothVersions.PackageFamily)).Distinct().OrderBy(s => s, StringComparer.Ordinal).ToList();
            string signature = Fingerprint(roots, paths) + "|" + string.Join("|", aliases);
            if (!force && entry.localVersionSignature == signature)
            {
                string family = InferFamily(entry, entry.versionEvidence ?? new List<BoothVersionEvidence>());
                if (family == entry.detectedFamily) return false;
                entry.detectedFamily = family;
                if (save) BoothLibraryDB.Upsert(entry, null, true);
                return true;
            }
            var evidence = Inspect(roots, paths, aliases);
            entry.versionEvidence = evidence.Take(40).ToList();
            bool conflict;
            entry.detectedVersion = Resolve(evidence, out conflict);
            entry.localVersionConflict = conflict;
            entry.detectedFamily = InferFamily(entry, evidence);
            entry.localVersionSignature = signature;
            entry.localVersionCheckedAt = DateTime.UtcNow.ToString("o");
            if (save) BoothLibraryDB.Upsert(entry, null, true);
            return true;
        }

        public static List<BoothVersionEvidence> FindInFolders(List<string> roots, IEnumerable<string> aliases = null)
        {
            return Inspect(roots, Enumerate(roots), aliases);
        }

        public static string Resolve(List<BoothVersionEvidence> evidence, out bool conflict)
        {
            conflict = false;
            if (evidence.Count == 0) return "";
            var best = evidence.OrderByDescending(e => e.confidence).First();
            var strong = evidence.Where(e => e.confidence >= Math.Max(0.7f, best.confidence - 0.15f)).ToList();
            conflict = strong.Any(e => !Compatible(e.version, best.version));
            if (conflict) return "";
            var precise = strong.Where(e => Compatible(e.version, best.version)).OrderByDescending(e => e.version.Count(c => c == '.')).FirstOrDefault();
            return (precise ?? best).version;
        }

        static List<string> Enumerate(List<string> roots)
        {
            var result = new List<string>();
            foreach (var root in roots)
            {
                var queue = new Queue<Tuple<string, int>>();
                queue.Enqueue(Tuple.Create(root, 0));
                int visited = 0;
                while (queue.Count > 0 && visited < 6000)
                {
                    var current = queue.Dequeue();
                    Tick(current.Item1, 0.3f * visited / 6000f);
                    try
                    {
                        foreach (var file in Directory.EnumerateFiles(current.Item1).OrderBy(f => f, StringComparer.Ordinal))
                        {
                            if (++visited > 6000) break;
                            var ext = Path.GetExtension(file).ToLowerInvariant();
                            if (ext == ".meta") continue;
                            if (ext == ".cs" || ext == ".json" || ext == ".txt" || ext == ".md" || ext == ".prefab" || ext == ".unitypackage") result.Add(file.Replace('\\', '/'));
                        }
                        if (current.Item2 >= 6) continue;
                        foreach (var dir in Directory.EnumerateDirectories(current.Item1).OrderBy(f => f, StringComparer.Ordinal))
                            if (!Excluded.Contains(Path.GetFileName(dir)) && (File.GetAttributes(dir) & FileAttributes.ReparsePoint) == 0) queue.Enqueue(Tuple.Create(dir, current.Item2 + 1));
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
            return result.Distinct(StringComparer.Ordinal).ToList();
        }

        static string Fingerprint(List<string> roots, List<string> paths)
        {
            var text = new StringBuilder("local-scanner-v1|" + string.Join("|", roots));
            foreach (var file in paths)
            {
                try { var info = new FileInfo(file); text.Append('|').Append(file).Append(':').Append(info.Length).Append(':').Append(info.LastWriteTimeUtc.Ticks); }
                catch (IOException) { }
            }
            ulong hash = 14695981039346656037UL;
            unchecked { foreach (char c in text.ToString()) hash = (hash ^ c) * 1099511628211UL; }
            return hash.ToString("x16");
        }

        public static List<BoothVersionEvidence> Inspect(List<string> roots, List<string> paths, IEnumerable<string> aliases = null)
        {
            var result = new List<BoothVersionEvidence>();
            var identities = roots.Select(r => BoothMatcher.Norm(Path.GetFileName(r))).Where(s => s.Length >= 3).ToList();
            if (aliases != null) identities.AddRange(aliases.Select(BoothMatcher.Norm).Where(s => s.Length >= 4));
            foreach (var root in roots) AddName(result, root, "folder", 0.62f, identities, true);
            long bytesRead = 0;
            int index = 0;
            foreach (var path in paths)
            {
                Tick(path, 0.3f + 0.7f * index++ / Math.Max(1, paths.Count));
                var name = Path.GetFileNameWithoutExtension(path);
                var ext = Path.GetExtension(path).ToLowerInvariant();
                if (ext == ".prefab" || ext == ".unitypackage") { AddName(result, path, "asset", ext == ".unitypackage" ? 0.97f : 0.82f, identities, false); continue; }
                bool json = Path.GetFileName(path).Equals("package.json", StringComparison.OrdinalIgnoreCase);
                bool versionFile = Regex.IsMatch(name, @"(?i)^version(?:info)?$|^バージョン$|^버전$");
                bool doc = Regex.IsMatch(name, @"(?i)readme|changelog|history|update|release|変更|更新|履歴|説明|버전|변경|설명");
                if (ext != ".cs" && !json && !versionFile && !doc) continue;
                string text;
                try
                {
                    var info = new FileInfo(path);
                    if (info.Length > 256 * 1024 || bytesRead + info.Length > 8 * 1024 * 1024) continue;
                    bytesRead += info.Length;
                    text = ReadText(path);
                }
                catch (IOException) { continue; }
                catch (UnauthorizedAccessException) { continue; }
                if (json || (versionFile && ext == ".json"))
                {
                    bool own = roots.Any(r => Path.GetDirectoryName(path).Replace('\\', '/') == r || BoothMatcher.Norm(Path.GetFileName(Path.GetDirectoryName(path))) == BoothMatcher.Norm(Path.GetFileName(r)));
                    if (!own) continue;
                    var match = Regex.Match(text, @"""version""\s*:\s*""([^""\r\n]+)""");
                    if (match.Success) Add(result, path, LineOf(text, match.Index), match.Groups[1].Value, "manifest", 1f, match.Value, Path.GetFileName(Path.GetDirectoryName(path)));
                    continue;
                }
                if (versionFile)
                {
                    var raw = text.Trim();
                    if (raw.Length < 65) Add(result, path, 1, raw, "version-file", 0.99f, raw, Path.GetFileName(Path.GetDirectoryName(path)));
                }
                if (ext == ".cs")
                {
                    text = Regex.Replace(text, @"/\*.*?\*/", m => Regex.Replace(m.Value, @"[^\n]", " "), RegexOptions.Singleline);
                    var lines = text.Split('\n');
                    for (int i = 0; i < lines.Length; i++)
                    {
                        var line = lines[i]; int comment = line.IndexOf("//", StringComparison.Ordinal); if (comment >= 0) line = line.Substring(0, comment);
                        var match = Declaration.Match(line);
                        if (!match.Success) continue;
                        string id = match.Groups["id"].Value;
                        if (!Regex.IsMatch(id, "version", RegexOptions.IgnoreCase) || Regex.IsMatch(id, @"(?i)required|min(?:imum)?|max(?:imum)?|sdk|unity|schema|format|preset|dependency|supported")) continue;
                        if (!Regex.IsMatch(match.Groups["mods"].Value, @"(?i)const|static|readonly")) continue;
                        Add(result, path, i + 1, match.Groups["value"].Value, "code", 0.96f, line.Trim(), Path.GetFileName(Path.GetDirectoryName(path)));
                    }
                    continue;
                }
                var historyCandidates = new List<BoothVersionEvidence>();
                var docLines = text.Replace("\\_", "_").Split('\n');
                bool history = Regex.IsMatch(name, @"(?i)changelog|history|update|release|変更|更新|履歴|説明");
                for (int i = 0; i < Math.Min(300, docLines.Length); i++)
                {
                    var line = docLines[i].Trim();
                    if (line.StartsWith("//") || Dependency.IsMatch(line) || Regex.IsMatch(line, @"(?i)unreleased|planned|upcoming|未リリース|予定|미출시|예정")) continue;
                    var match = Token.Match(line);
                    bool ownHeading = i < 18 && identities.Any(id => BoothMatcher.Norm(line).Contains(id));
                    if (!match.Success && (ownHeading || (history && line.StartsWith("#"))))
                        match = Regex.Match(line, @"(?:^|[\s\[])(\d+(?:[._]\d+){1,3}(?:-(?:alpha|beta|rc|pre|preview|dev)(?:[.-]?\d+)*)?)(?=$|[\s\]])", RegexOptions.IgnoreCase);
                    if (!match.Success) continue;
                    bool heading = i < 18 && (Regex.IsMatch(line, @"(?i)^[#*\s]*(?:version|ver\.?|v\d|バージョン|버전)\s*[:：.\d]|^#{1,4}\s*v?\d") || identities.Any(id => BoothMatcher.Norm(line).Contains(id)));
                    bool dated = history && Regex.IsMatch(line, @"^\s*(?:[-*#]\s*)?\d{6,8}\s|^\s*\d{4}[-/.]\d{1,2}[-/.]\d{1,2}");
                    bool historyHeading = history && line.StartsWith("#") && match.Success;
                    if (!heading && !dated && !historyHeading) continue;
                    if (dated || historyHeading)
                    {
                        Add(historyCandidates, path, i + 1, match.Groups[1].Value, "changelog", 0.84f, line, IdentityBefore(line, match.Index));
                        continue;
                    }
                    Add(result, path, i + 1, match.Groups[1].Value, "readme", 0.94f, line, IdentityBefore(line, match.Index));
                    break;
                }
                if (historyCandidates.Count > 0) result.Add(historyCandidates.Aggregate((a, b) => BoothVersions.Compare(a.version, b.version) >= 0 ? a : b));
            }
            return result.GroupBy(e => e.path + "|" + e.line + "|" + e.version).Select(g => g.First()).OrderByDescending(e => e.confidence).ThenBy(e => e.path, StringComparer.Ordinal).ToList();
        }

        static string ReadText(string path)
        {
            var bytes = File.ReadAllBytes(path);
            try { return new UTF8Encoding(false, true).GetString(bytes).TrimStart('\uFEFF'); }
            catch (DecoderFallbackException)
            {
                if (bytes.Length > 1 && (bytes[0] == 255 && bytes[1] == 254 || bytes[0] == 254 && bytes[1] == 255)) return File.ReadAllText(path);
                foreach (int page in new[] { 932, 949 })
                    try { return Encoding.GetEncoding(page, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback).GetString(bytes); } catch (ArgumentException) { } catch (NotSupportedException) { }
                return "";
            }
        }

        static int LineOf(string text, int index) { return text.Take(index).Count(c => c == '\n') + 1; }
        static string IdentityBefore(string name, int versionIndex) { return BoothMatcher.Norm(name.Substring(0, versionIndex).Trim(' ', '_', '-', '.', '#')); }
        static void AddName(List<BoothVersionEvidence> result, string path, string kind, float confidence, List<string> identities, bool root)
        {
            var name = Path.GetFileNameWithoutExtension(path);
            if (root) name = Path.GetFileName(path);
            var match = Token.Match(name);
            if (!match.Success) return;
            var identity = IdentityBefore(name, match.Index);
            if (!root && !identities.Any(id => identity.Length >= 4 && (identity.Contains(id) || id.Contains(identity)))) return;
            Add(result, path, 0, match.Groups[1].Value, kind, confidence, Path.GetFileName(path), identity);
        }
        static void Add(List<BoothVersionEvidence> result, string path, int line, string raw, string kind, float confidence, string excerpt, string identity)
        {
            string version;
            if (!BoothVersions.TryNormalize(raw, out version) || Regex.IsMatch(version, @"^0(?:\.0)*$")) return;
            result.Add(new BoothVersionEvidence { version = version, path = path.Replace('\\', '/'), line = line, kind = kind, confidence = confidence, excerpt = excerpt.Length > 180 ? excerpt.Substring(0, 180) : excerpt, identity = BoothMatcher.Norm(identity) });
        }
        static bool Compatible(string a, string b)
        {
            if (BoothVersions.Compare(a, b) == 0) return true;
            var ac = a.Split('-')[0].Split('.'); var bc = b.Split('-')[0].Split('.');
            return (ac.Length == 1 || bc.Length == 1) && ac[0].TrimStart('0') == bc[0].TrimStart('0');
        }

        public static string InferFamily(BoothEntry entry, List<BoothVersionEvidence> evidence)
        {
            var item = BoothVersions.Purchase(entry);
            if (item == null) return "";
            var files = (item.files ?? new List<string>()).Where(f => Archive.IsMatch(f) && BoothVersions.VersionOf(f).Length > 0 && !Supplemental.IsMatch(f)).ToList();
            var families = files.Select(BoothVersions.PackageFamily).Where(f => f.Length > 0).Distinct().ToList();
            if (families.Count == 1) return families[0];
            var identities = evidence.Select(e => e.identity).Concat(BoothLibraryDB.ExistingFolders(entry).Select(f => BoothMatcher.Norm(Path.GetFileName(f)))).Where(i => i.Length >= 4).ToList();
            var ranked = families.Select(f => new { family = f, score = identities.Select(i => i == f ? 1f : i.StartsWith(f) || f.StartsWith(i) ? 0.7f * Math.Min(i.Length, f.Length) / Math.Max(i.Length, f.Length) : 0f).DefaultIfEmpty(0).Max() }).OrderByDescending(f => f.score).ToList();
            return ranked.Count > 0 && ranked[0].score >= 0.55f && (ranked.Count == 1 || ranked[0].score - ranked[1].score >= 0.15f) ? ranked[0].family : "";
        }
    }
}
