using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;

namespace Uragirimono.BoothLibrary
{
    /// <summary>구매 상품 전체를 등록하고 프로젝트에 있는 폴더를 연결한다.</summary>
    public static class BoothAutoCatalog
    {
        public sealed class Report
        {
            public int products, added, linked, pending;
            public override string ToString()
            {
                return L.F("구매 {0}개 · 폴더 {1}개 자동 연결 · 확인 필요 {2}개", products, linked, pending);
            }
        }

        public static int AddMissingPurchases()
        {
            var known = new HashSet<string>();
            foreach (var entry in BoothLibraryDB.Data.entries) { string id; if (BoothFetcher.TryGetItemId(entry.boothUrl, out id)) known.Add(id); }
            int count = 0;
            foreach (var item in BoothPurchases.Items)
            {
                if (!known.Add(item.itemId)) continue;
                var entry = new BoothEntry(); BoothMatcher.ApplyTo(entry, item);
                BoothLibraryDB.Upsert(entry, null, false); count++;
            }
            if (count > 0) BoothLibraryDB.Save();
            return count;
        }

        public static Report Run()
        {
            var items = BoothPurchases.Items;
            var report = new Report { products = items.Count };
            if (items.Count == 0) return report;
            Backup();
            var byId = new Dictionary<string, BoothEntry>();
            foreach (var e in BoothLibraryDB.Data.entries)
            {
                string id;
                if (BoothFetcher.TryGetItemId(e.boothUrl, out id) && !byId.ContainsKey(id)) byId[id] = e;
            }
            foreach (var item in items)
            {
                BoothEntry entry;
                bool fresh = !byId.TryGetValue(item.itemId, out entry);
                if (fresh)
                {
                    entry = new BoothEntry();
                    BoothMatcher.ApplyTo(entry, item);
                    byId[item.itemId] = entry;
                    report.added++;
                }
                else
                {
                    if (string.IsNullOrEmpty(entry.name)) entry.name = item.name;
                    if (string.IsNullOrEmpty(entry.shopName)) entry.shopName = item.shopName;
                    if (string.IsNullOrEmpty(entry.shopUrl)) entry.shopUrl = item.shopUrl;
                    if (!entry.categoryOverride || string.IsNullOrEmpty(entry.category)) entry.category = Category(item);
                }
                if (string.IsNullOrEmpty(entry.category) && BoothLibraryDB.Data.categories.Contains("기타")) entry.category = "기타";
                var thumb = fresh || BoothLibraryDB.GetThumb(entry) == null ? BoothPurchases.ThumbBytes(item.itemId) : null;
                BoothLibraryDB.Upsert(entry, thumb, false);
            }

            // 등록된 상점 폴더 안에 다른 구매 상품이 함께 있으면 각각 연결한다.
            foreach (var entry in BoothLibraryDB.Data.entries.ToList())
                foreach (var folder in BoothLibraryDB.ExistingFolders(entry).ToList())
                {
                    var children = BoothMatcher.Build(new[] { folder }, items);
                    if (children.Count == 0 || children.Any(r => r.folder == folder) || !children.Any(r => r.sure)) continue;
                    var guid = AssetDatabase.AssetPathToGUID(folder);
                    int index = entry.folderGuids.IndexOf(guid);
                    if (index >= 0)
                    {
                        entry.folderGuids.RemoveAt(index);
                        if (index < entry.folderPaths.Count) entry.folderPaths.RemoveAt(index);
                        BoothLibraryDB.Upsert(entry, null, false);
                    }
                    foreach (var row in children.Where(r => r.sure && r.Best != null))
                    {
                        BoothMatcher.Link(row.folder, row.Best.item, false);
                        report.linked++;
                    }
                }

            // 상점 폴더째 묶인 항목을 먼저 상품 폴더로 좁힌다.
            foreach (var row in BoothMatcher.Narrow(items))
                if (row.sure && row.Best != null)
                {
                    BoothMatcher.Link(row.folder, row.Best.item, false);
                    report.linked++;
                }
            // 한 번 연결하면 이웃 상품 폴더가 드러날 수 있다.
            for (int pass = 0; pass < 3; pass++)
            {
                var rows = BoothMatcher.Build(UnregisteredFolders(), items);
                var sure = rows.Where(r => r.sure && r.Best != null).ToList();
                report.pending = rows.Count(r => !r.sure && r.Best != null);
                if (sure.Count == 0) break;
                foreach (var row in sure)
                {
                    BoothMatcher.Link(row.folder, row.Best.item, false);
                    report.linked++;
                }
            }
            BoothLocalVersions.ScanAll();
            BoothLibraryDB.Save();
            EditorApplication.RepaintProjectWindow();
            return report;
        }

        static string Category(BoothPurchases.Item item)
        {
            return BoothFetcher.SuggestCategory(new BoothFetcher.Result
            {
                name = item.name, boothCategory = item.boothCategory,
                tags = item.tags != null ? item.tags.ToArray() : null
            }, BoothLibraryDB.Data.categories);
        }

        public static List<string> UnregisteredFolders()
        {
            var result = new List<string>();
            var registered = BoothLibraryDB.RegisteredPaths().ToList();
            var ignored = new HashSet<string>(BoothLibraryDB.Data.ignoredFolders);
            foreach (var folder in AssetDatabase.GetSubFolders("Assets")) Collect(folder, registered, ignored, result);
            return result;
        }

        static void Collect(string folder, List<string> registered, HashSet<string> ignored, List<string> result)
        {
            if (ignored.Contains(AssetDatabase.AssetPathToGUID(folder))) return;
            if (registered.Any(r => folder == r || folder.StartsWith(r + "/", StringComparison.Ordinal))) return;
            if (registered.Any(r => r.StartsWith(folder + "/", StringComparison.Ordinal)))
            {
                foreach (var sub in AssetDatabase.GetSubFolders(folder)) Collect(sub, registered, ignored, result);
            }
            else result.Add(folder);
        }

        static void Backup()
        {
            if (!File.Exists(BoothLibraryDB.FilePath)) return;
            var dir = Path.Combine(BoothLibraryDB.RootDir, "backups");
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, "before-auto-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + ".json");
            File.Copy(BoothLibraryDB.FilePath, path, false);
        }
    }
}
