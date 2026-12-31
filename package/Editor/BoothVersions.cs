using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;

namespace Uragirimono.BoothLibrary
{
    [Serializable]
    public class BoothDownload
    {
        public string id, name, updatedAt;
    }

    [Serializable]
    public class BoothInstalledPackage
    {
        public string package, version, recordedAt, comparisonFamily, variant, importedFile;
        public int remoteRevision;
        public bool manual;
    }

    public static class BoothVersions
    {
        static readonly Regex ExplicitVersion = new Regex(@"(?i)(?:^|[^a-z0-9])v(?:er(?:sion)?)?[._\s-]*(\d+(?:[._]\d+){0,3})((?:-(?:alpha|beta|rc|pre|preview|dev)(?:[.-]?\d+)*)|[a-z]?)(?=$|[^a-z0-9])");
        static readonly Regex BareVersion = new Regex(@"(?:^|[ _-])(\d+(?:\.\d+){1,3})([a-z]?)(?=$|[ _-])", RegexOptions.IgnoreCase);

        public sealed class Status
        {
            public bool imported, missing, newerVersion, filesChanged;
            public string installed, available, text;
            public bool NeedsAttention { get { return newerVersion || filesChanged; } }
        }

        public static string VersionOf(string file)
        {
            var stem = Stem(file);
            var match = ExplicitVersion.Match(stem);
            if (!match.Success) match = BareVersion.Match(stem);
            return match.Success ? match.Groups[1].Value.Replace('_', '.') + match.Groups[2].Value.ToLowerInvariant() : "";
        }

        static string Stem(string file)
        {
            var name = Path.GetFileName(file ?? "");
            return Regex.Replace(name, @"(?i)\.(unitypackage|zip|rar|7z)$", "");
        }

        public static string PackageFamily(string file)
        {
            var stem = Stem(file);
            stem = ExplicitVersion.Replace(stem, " ");
            stem = BareVersion.Replace(stem, " ");
            return BoothMatcher.Norm(stem);
        }

        public static bool TryNormalize(string raw, out string version)
        {
            version = Regex.Replace((raw ?? "").Trim().Replace("\\_", "_").Replace('_', '.'), @"(?i)^(?:version|ver\.?|v|バージョン|버전)\s*[:：._=-]?\s*", "");
            if (!Regex.IsMatch(version, @"(?i)^\d+(?:\.\d+){0,3}(?:[a-z]|-(?:alpha|beta|rc|pre|preview|dev)(?:[.-]?\d+)*)?$")) { version = ""; return false; }
            version = version.ToLowerInvariant();
            return true;
        }

        public static int Compare(string left, string right)
        {
            var a = Regex.Match(left ?? "", @"^(\d+(?:\.\d+){0,3})(.*)$");
            var b = Regex.Match(right ?? "", @"^(\d+(?:\.\d+){0,3})(.*)$");
            if (!a.Success || !b.Success) return string.Compare(left, right, StringComparison.OrdinalIgnoreCase);
            var ac = a.Groups[1].Value.Split('.'); var bc = b.Groups[1].Value.Split('.');
            for (int i = 0; i < Math.Max(ac.Length, bc.Length); i++)
            {
                long av, bv;
                long.TryParse(i < ac.Length ? ac[i] : "0", out av); long.TryParse(i < bc.Length ? bc[i] : "0", out bv);
                if (av != bv) return av.CompareTo(bv);
            }
            string ap = a.Groups[2].Value.TrimStart('-'), bp = b.Groups[2].Value.TrimStart('-');
            if (ap.Length == 0 || bp.Length == 0) return ap.Length == bp.Length ? 0 : ap.Length == 0 ? 1 : -1;
            var aa = ap.Split('.'); var ba = bp.Split('.');
            for (int i = 0; i < Math.Min(aa.Length, ba.Length); i++)
            {
                long av, bv; bool an = long.TryParse(aa[i], out av), bn = long.TryParse(ba[i], out bv);
                int diff = an && bn ? av.CompareTo(bv) : an != bn ? an ? -1 : 1 : string.Compare(aa[i], ba[i], StringComparison.OrdinalIgnoreCase);
                if (diff != 0) return diff;
            }
            return aa.Length.CompareTo(ba.Length);
        }

        static string Manifest(IEnumerable<BoothDownload> files)
        {
            return string.Join("\n", files.Where(f => f != null).Select(f => (f.id ?? "") + "|" + (f.name ?? "") + "|" + (f.updatedAt ?? "")).OrderBy(s => s, StringComparer.Ordinal));
        }

        static string Names(IEnumerable<string> files)
        {
            return string.Join("\n", files.Where(f => !string.IsNullOrEmpty(f)).Distinct().OrderBy(s => s, StringComparer.Ordinal));
        }

        /// <summary>처음에는 기준만 저장하고, 이후 파일명·파일 ID·표시된 시각 변경을 기록한다.</summary>
        public static void UpdateRemote(BoothPurchases.Item item, BoothPurchases.PageItem page, string checkedAt)
        {
            var names = (page.files ?? new List<string>()).Where(f => !string.IsNullOrEmpty(f)).Distinct().ToList();
            var downloads = page.downloads ?? new List<BoothDownload>();
            bool changed = item.fileManifestKnown
                ? Names(item.files ?? new List<string>()) != Names(names) || (downloads.Count > 0 && Manifest(item.downloads ?? new List<BoothDownload>()) != Manifest(downloads))
                : item.files != null && item.files.Count > 0 && Names(item.files) != Names(names);
            if (changed)
            {
                item.previousFiles = new List<string>(item.files ?? new List<string>());
                item.fileRevision = Math.Max(1, item.fileRevision) + 1;
                item.lastFilesChangedAt = checkedAt;
            }
            else if (item.fileRevision == 0) item.fileRevision = 1;
            item.files = names;
            item.downloads = downloads.Where(f => f != null).Select(f => new BoothDownload { id = f.id, name = f.name, updatedAt = f.updatedAt }).ToList();
            item.fileManifestKnown = true;
            item.lastCheckedAt = checkedAt;
        }

        public static BoothPurchases.Item Purchase(BoothEntry entry)
        {
            string id;
            return entry != null && BoothFetcher.TryGetItemId(entry.boothUrl, out id) ? BoothPurchases.Find(id) : null;
        }

        public static Status Get(BoothEntry entry)
        {
            var status = new Status();
            if (entry == null) return status;
            status.imported = BoothLibraryDB.ExistingFolders(entry).Count > 0;
            status.missing = !status.imported && (!string.IsNullOrEmpty(entry.importedAt) || entry.folderGuids.Count > 0);
            status.installed = entry.installedVersion ?? "";
            var item = Purchase(entry);
            if (item != null)
            {
                int baseline = entry.installedPackages != null && entry.installedPackages.Count > 0 ? entry.installedPackages.Min(p => p.remoteRevision) : entry.installedRemoteRevision;
                status.filesChanged = !string.IsNullOrEmpty(item.lastFilesChangedAt)
                    && item.fileRevision > Math.Max(baseline, entry.reviewedRemoteRevision);
                var family = !string.IsNullOrEmpty(entry.installedFamily) ? entry.installedFamily : PackageFamily(entry.installedPackage);
                var candidates = (item.files ?? new List<string>()).Where(f => VersionOf(f).Length > 0 && family.Length > 0 && PackageFamily(f) == family);
                foreach (var f in candidates)
                {
                    var version = VersionOf(f);
                    if (status.available == null || Compare(version, status.available) > 0) status.available = version;
                }
                status.newerVersion = status.imported && status.installed.Length > 0 && !string.IsNullOrEmpty(status.available) && Compare(status.available, status.installed) > 0;
                foreach (var installed in entry.installedPackages ?? new List<BoothInstalledPackage>())
                {
                    if (string.IsNullOrEmpty(installed.version)) continue;
                    string latest = "";
                    foreach (var file in (item.files ?? new List<string>()).Where(f => PackageFamily(f) == (!string.IsNullOrEmpty(installed.comparisonFamily) ? installed.comparisonFamily : PackageFamily(installed.package))))
                    {
                        var version = VersionOf(file);
                        if (version.Length > 0 && (latest.Length == 0 || Compare(version, latest) > 0)) latest = version;
                    }
                    if (status.imported && latest.Length > 0 && Compare(latest, installed.version) > 0)
                    {
                        status.newerVersion = true;
                        status.installed = installed.version;
                        status.available = latest;
                    }
                }
            }
            if (status.newerVersion) status.text = L.F("구버전 {0} → {1}", status.installed, status.available);
            else if (status.filesChanged) status.text = L.T("판매 파일 변경");
            else if (status.missing) status.text = L.T("폴더 없음");
            else if (!status.imported) status.text = L.T("임포트 미확인");
            else if (status.installed.Length == 0)
            {
                if (entry.localVersionConflict) status.text = L.T("버전 정보 충돌 · 등록 필요");
                else if (!string.IsNullOrEmpty(entry.detectedVersion)) status.text = L.F("감지 {0} · 등록 필요", entry.detectedVersion);
                else status.text = L.T("임포트됨 · 버전 미등록");
            }
            else if (string.IsNullOrEmpty(status.available)) status.text = L.F("설치 {0} · 비교 미확인", status.installed);
            else status.text = L.F("설치 {0} · 같은 버전", status.installed);
            return status;
        }

        public static void RecordImport(BoothEntry entry, string package)
        {
            entry.installedPackage = package ?? "";
            entry.packageName = package ?? "";
            entry.installedVersion = VersionOf(package);
            entry.installedFamily = PackageFamily(package);
            entry.installedVariant = PackageFamily(package);
            entry.importedAt = DateTime.UtcNow.ToString("o");
            var item = Purchase(entry);
            entry.installedRemoteRevision = item != null ? item.fileRevision : -1;
            StorePackage(entry, false);
        }

        public static void RecordManual(BoothEntry entry, string version, string package, string comparisonFamily = null)
        {
            entry.installedVersion = version;
            entry.installedPackage = package;
            entry.installedFamily = comparisonFamily ?? PackageFamily(package);
            entry.installedVariant = !string.IsNullOrEmpty(package) ? PackageFamily(package) : entry.installedFamily;
            StorePackage(entry, true);
        }

        public static void RecordDownloadImport(BoothEntry entry, string sourceName, string package, int revision)
        {
            entry.packageName = package;
            entry.installedPackage = sourceName;
            entry.installedFamily = PackageFamily(sourceName);
            entry.installedVariant = PackageFamily(package);
            entry.installedVersion = VersionOf(sourceName);
            if (string.IsNullOrEmpty(entry.installedVersion)) entry.installedVersion = VersionOf(package);
            entry.importedAt = DateTime.UtcNow.ToString("o");
            entry.installedRemoteRevision = revision;
            StorePackage(entry, false);
            var record = entry.installedPackages.LastOrDefault();
            if (record != null) record.importedFile = package;
        }

        static void StorePackage(BoothEntry entry, bool manual)
        {
            if (entry.installedPackages == null) entry.installedPackages = new List<BoothInstalledPackage>();
            if (string.IsNullOrEmpty(entry.installedPackage) && string.IsNullOrEmpty(entry.installedFamily)) return;
            string family = !string.IsNullOrEmpty(entry.installedFamily) ? entry.installedFamily : PackageFamily(entry.installedPackage);
            string variant = !string.IsNullOrEmpty(entry.installedVariant) ? entry.installedVariant : family;
            entry.installedPackages.RemoveAll(p => (!string.IsNullOrEmpty(p.comparisonFamily) ? p.comparisonFamily : PackageFamily(p.package)) == family
                && (!string.IsNullOrEmpty(p.variant) ? p.variant : !string.IsNullOrEmpty(p.comparisonFamily) ? p.comparisonFamily : PackageFamily(p.package)) == variant);
            entry.installedPackages.Add(new BoothInstalledPackage
            {
                package = entry.installedPackage, version = entry.installedVersion,
                recordedAt = DateTime.UtcNow.ToString("o"), remoteRevision = entry.installedRemoteRevision, manual = manual, comparisonFamily = entry.installedFamily, variant = variant
            });
        }

        public static BoothEntry TrackImport(string package, List<string> roots)
        {
            // 패키지 이름으로 확인한 상품만 기록한다. 스킨 추가로 기본 아바타 버전을 덮어쓰지 않는다.
            var item = BoothMatcher.MatchPackage(package, new List<string>(), BoothPurchases.Items);
            var bare = PackageFamily(package);
            if (VersionOf(package).Length == 0 && new[] { "manuka", "moe", "maya", "kikyo", "shinano", "kaguya", "airi", "milfy", "rurune" }.Contains(bare)
                && !roots.Any(r => r.Count(c => c == '/') == 1 && BoothMatcher.Norm(Path.GetFileName(r)) == bare)) return null;
            BoothEntry entry = null;
            if (item != null)
            {
                entry = BoothLibraryDB.Data.entries.FirstOrDefault(e => Purchase(e) == item);
                foreach (var folder in roots)
                {
                    var name = Path.GetFileName(folder).ToLowerInvariant();
                    if (new[] { "plugins", "editor", "shaders", "resources" }.Contains(name)) continue;
                    entry = BoothMatcher.Link(folder, item, false) ?? entry;
                }
            }
            else entry = BoothLibraryDB.Data.entries.FirstOrDefault(e => !string.IsNullOrEmpty(e.installedPackage) && PackageFamily(e.installedPackage) == PackageFamily(package));
            if (entry == null) return null;
            RecordImport(entry, package);
            BoothLibraryDB.Upsert(entry, null, true);
            return entry;
        }

        public static void Acknowledge(BoothEntry entry)
        {
            var item = Purchase(entry);
            if (item == null) return;
            entry.reviewedRemoteRevision = item.fileRevision;
            BoothLibraryDB.Save();
        }
    }
}
