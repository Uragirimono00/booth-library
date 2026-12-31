using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Uragirimono.BoothLibrary
{
    /// <summary>패키지 임포트가 끝나면 새로 들어온 폴더를 찾아 등록 창을 띄운다.</summary>
    [InitializeOnLoad]
    public static class BoothImportHook
    {
        const string KName = "BoothLibrary.pendingName";
        const string KPaths = "BoothLibrary.pendingPaths";
        const string KDone = "BoothLibrary.pendingDone";
        const string KStart = "BoothLibrary.pendingStart";

        static BoothImportHook()
        {
            AssetDatabase.importPackageStarted += OnStarted;
            AssetDatabase.importPackageCompleted += OnCompleted;
            AssetDatabase.importPackageCancelled += name => { BoothDownloads.ImportCancelled(name); Clear(); };
            AssetDatabase.importPackageFailed += (name, error) => { BoothDownloads.ImportCancelled(name); Clear(); };
            // 스크립트가 든 패키지는 임포트 직후 다시 컴파일되므로, 그 뒤에 이어서 처리한다.
            if (SessionState.GetBool(KDone, false)) EditorApplication.delayCall += Flush;
        }

        static void OnStarted(string packageName)
        {
            BoothDownloads.ImportStarted(packageName);
            SessionState.SetString(KName, CleanName(packageName));
            SessionState.SetString(KPaths, "");
            SessionState.SetString(KStart, DateTime.UtcNow.Ticks.ToString());
            SessionState.SetBool(KDone, false);
        }

        internal static void Collect(string[] imported)
        {
            if (imported == null || imported.Length == 0) return;
            if (string.IsNullOrEmpty(SessionState.GetString(KStart, ""))) return;
            var prev = SessionState.GetString(KPaths, "");
            var add = string.Join("\n", imported.Where(p => p.StartsWith("Assets/")));
            if (add.Length == 0) return;
            SessionState.SetString(KPaths, prev.Length == 0 ? add : prev + "\n" + add);
        }

        static void OnCompleted(string packageName)
        {
            if (string.IsNullOrEmpty(SessionState.GetString(KStart, ""))) return;
            if (string.IsNullOrEmpty(SessionState.GetString(KName, ""))) SessionState.SetString(KName, CleanName(packageName));
            SessionState.SetBool(KDone, true);
            EditorApplication.delayCall += Flush;
        }

        // 스크립트로 임포트하면 이름 대신 전체 경로가 온다.
        static string CleanName(string packageName)
        {
            if (string.IsNullOrEmpty(packageName)) return "";
            int i = packageName.LastIndexOfAny(new[] { '/', '\\' });
            return i >= 0 ? packageName.Substring(i + 1) : packageName;
        }

        static void Clear()
        {
            SessionState.EraseString(KName);
            SessionState.EraseString(KPaths);
            SessionState.EraseString(KStart);
            SessionState.EraseBool(KDone);
        }

        public class Pending
        {
            public string packageName;
            public List<string> roots = new List<string>();
            public HashSet<string> newRoots = new HashSet<string>();
        }

        static void Flush()
        {
            if (!SessionState.GetBool(KDone, false)) return;
            var p = ReadPending();
            Clear();
            if (BoothDownloads.CompleteImport(p.packageName, p.roots) != null) return;
            BoothVersions.TrackImport(p.packageName, p.roots);
            if (Application.isBatchMode || !BoothLibraryDB.Data.askOnImport) return;
            if (p.roots.Count == 0) return;
            BoothEntryEditWindow.OpenForImport(p.packageName, p.roots, p.newRoots);
        }

        /// <summary>지금 임포트 중인(방금 끝난) 패키지가 만든 폴더.</summary>
        public static Pending ReadPending()
        {
            var result = new Pending { packageName = SessionState.GetString(KName, "") };
            var paths = SessionState.GetString(KPaths, "").Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
            long startTicks;
            long.TryParse(SessionState.GetString(KStart, "0"), out startTicks);

            var since = new DateTime(Math.Max(0, startTicks), DateTimeKind.Utc).AddSeconds(-0.5);
            var newCache = new Dictionary<string, bool>();
            Func<string, bool> isNew = p =>
            {
                bool v;
                if (newCache.TryGetValue(p, out v)) return v;
                v = false;
                try
                {
                    if (AssetDatabase.IsValidFolder(p)) v = Directory.GetCreationTimeUtc(Path.GetFullPath(p)) >= since;
                }
                catch { }
                newCache[p] = v;
                return v;
            };

            result.roots = ComputeRoots(paths, AssetDatabase.IsValidFolder, isNew, true);
            foreach (var r in result.roots) if (isNew(r)) result.newRoots.Add(r);
            return result;
        }

        /// <summary>
        /// 임포트된 경로에서 "이 패키지의 폴더"를 고른다.
        /// 새로 생긴 폴더는 그 가운데 가장 위 폴더, 원래 있던 폴더 안에 들어간 파일은 공통 폴더.
        /// </summary>
        public static List<string> ComputeRoots(IEnumerable<string> imported, Func<string, bool> isFolder, Func<string, bool> isNewFolder, bool descend)
        {
            var set = new HashSet<string>();
            foreach (var p in imported)
                if (!string.IsNullOrEmpty(p) && p.StartsWith("Assets/")) set.Add(p);

            var roots = new HashSet<string>();
            var loose = new List<string>();
            foreach (var p in set)
            {
                bool folder = isFolder(p);
                string top = null;
                for (var cur = folder ? p : Parent(p); !string.IsNullOrEmpty(cur) && cur != "Assets"; cur = Parent(cur))
                    if (isNewFolder(cur)) top = cur;
                if (top != null) roots.Add(top);
                else if (!folder) loose.Add(p);
            }

            if (loose.Count > 0)
            {
                var common = CommonDir(loose);
                if (!string.IsNullOrEmpty(common) && common != "Assets") roots.Add(common);
                else
                    foreach (var p in loose)
                    {
                        int i = p.IndexOf('/', 7);
                        if (i > 0) roots.Add(p.Substring(0, i));
                    }
            }

            var list = roots.Where(r => !roots.Any(o => o != r && r.StartsWith(o + "/"))).ToList();
            if (descend)
                list = list.Select(r => isNewFolder(r) ? Descend(r) : r).Distinct().ToList();
            if (list.Count > 8)
                list = list.Select(TopLevel).Distinct().ToList();
            list.Sort(StringComparer.OrdinalIgnoreCase);
            return list;
        }

        // "Assets/상점/상품" 꼴이면 상점 폴더 대신 상품 폴더를 고른다.
        static string Descend(string root)
        {
            if (root.IndexOf('/', 7) >= 0) return root;
            try
            {
                var subs = AssetDatabase.GetSubFolders(root);
                if (subs.Length != 1) return root;
                bool hasFile = Directory.EnumerateFiles(Path.GetFullPath(root)).Any(f => !f.EndsWith(".meta", StringComparison.OrdinalIgnoreCase));
                return hasFile ? root : subs[0];
            }
            catch
            {
                return root;
            }
        }

        static string TopLevel(string path)
        {
            int i = path.IndexOf('/', 7);
            return i < 0 ? path : path.Substring(0, i);
        }

        static string Parent(string path)
        {
            int i = path.LastIndexOf('/');
            return i < 0 ? "" : path.Substring(0, i);
        }

        static string CommonDir(List<string> files)
        {
            string common = null;
            foreach (var f in files)
            {
                var dir = Parent(f);
                if (common == null) { common = dir; continue; }
                while (common.Length > 0 && dir != common && !dir.StartsWith(common + "/")) common = Parent(common);
                if (common.Length == 0) break;
            }
            return common ?? "";
        }
    }

    class BoothImportPostprocessor : AssetPostprocessor
    {
        static void OnPostprocessAllAssets(string[] importedAssets, string[] deletedAssets, string[] movedAssets, string[] movedFromAssetPaths)
        {
            BoothImportHook.Collect(importedAssets);
        }
    }
}
