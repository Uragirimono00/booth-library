using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Uragirimono.BoothLibrary
{
    [Serializable]
    public class BoothEntry
    {
        public string id;
        public string name;
        public string category;
        public bool categoryOverride;
        public string boothUrl;
        public string shopName;
        public string shopUrl;
        public string price;
        public string packageName;
        public string memo;
        public string addedAt;
        public string installedVersion;
        public string installedPackage;
        public string installedFamily;
        public string installedVariant;
        public string detectedVersion, detectedFamily, localVersionCheckedAt, localVersionSignature;
        public bool localVersionConflict;
        public List<BoothVersionEvidence> versionEvidence = new List<BoothVersionEvidence>();
        public string importedAt;
        public int installedRemoteRevision = -1;
        public int reviewedRemoteRevision = -1;
        public List<BoothInstalledPackage> installedPackages = new List<BoothInstalledPackage>();
        public List<string> folderGuids = new List<string>();
        // 마지막으로 확인한 경로. 폴더가 지워져도 어디였는지 보여 주려고 남긴다.
        public List<string> folderPaths = new List<string>();

        public BoothEntry Clone()
        {
            return JsonUtility.FromJson<BoothEntry>(JsonUtility.ToJson(this));
        }
    }

    [Serializable]
    public class BoothLibraryFile
    {
        public int version = 1;
        public bool askOnImport = true;
        public bool projectOverlay = true;
        public List<string> categories = new List<string>();
        public List<string> ignoredFolders = new List<string>();
        public List<BoothEntry> entries = new List<BoothEntry>();
    }

    /// <summary>프로젝트 폴더 옆 BoothLibrary/library.json 과 thumbs/ 를 읽고 쓴다.</summary>
    [InitializeOnLoad]
    public static class BoothLibraryDB
    {
        static readonly string[] DefaultCategories =
        {
            "아바타", "옷", "머리", "액세서리", "기믹", "텍스처·메이크업", "모션·포즈", "셰이더", "도구", "소품·월드", "기타",
        };

        static string _rootOverride;
        static BoothLibraryFile _data;
        static Dictionary<string, BoothEntry> _byGuid;
        static Dictionary<string, BoothEntry> _byPath;
        static Dictionary<string, Group> _groups;

        /// <summary>등록된 폴더를 품은 상위 폴더.</summary>
        public sealed class Group
        {
            public BoothEntry first;
            public int count;
            internal HashSet<string> ids = new HashSet<string>();
        }
        static readonly Dictionary<string, Texture2D> _thumbs = new Dictionary<string, Texture2D>();

        public static event Action Changed;

        static BoothLibraryDB()
        {
            EditorApplication.projectChanged += () => { _byGuid = null; };
            AssemblyReloadEvents.beforeAssemblyReload += ClearThumbCache;
        }

        public static string RootDir
        {
            get { return _rootOverride ?? Path.GetFullPath(Path.Combine(Application.dataPath, "..", "BoothLibrary")); }
        }

        public static string FilePath { get { return Path.Combine(RootDir, "library.json"); } }
        static string ThumbDir { get { return Path.Combine(RootDir, "thumbs"); } }

        public static BoothLibraryFile Data
        {
            get
            {
                if (_data == null) Load();
                return _data;
            }
        }

        /// <summary>저장 위치를 바꾼다 (시험용). null 이면 원래 위치.</summary>
        public static void OverrideRoot(string dir)
        {
            _rootOverride = dir;
            _data = null;
            _byGuid = null;
            ClearThumbCache();
        }

        static void Load()
        {
            _data = null;
            var path = FilePath;
            if (File.Exists(path))
            {
                try
                {
                    _data = JsonUtility.FromJson<BoothLibraryFile>(File.ReadAllText(path, Encoding.UTF8));
                }
                catch (Exception ex)
                {
                    Debug.LogWarning("[부스 라이브러리] library.json 을 읽지 못했습니다: " + ex.Message);
                }
                if (_data == null)
                {
                    // 망가진 파일을 덮어쓰지 않도록 옆에 남겨 둔다.
                    var keep = Path.Combine(RootDir, "library.broken-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".json");
                    try { File.Copy(path, keep, true); } catch { }
                }
            }
            if (_data == null) _data = new BoothLibraryFile();
            if (_data.categories == null) _data.categories = new List<string>();
            if (_data.ignoredFolders == null) _data.ignoredFolders = new List<string>();
            if (_data.entries == null) _data.entries = new List<BoothEntry>();
            if (_data.categories.Count == 0) _data.categories.AddRange(DefaultCategories);
            foreach (var e in _data.entries) Align(e);
            _byGuid = null;
        }

        static void Align(BoothEntry e)
        {
            if (e.folderGuids == null) e.folderGuids = new List<string>();
            if (e.folderPaths == null) e.folderPaths = new List<string>();
            while (e.folderPaths.Count < e.folderGuids.Count) e.folderPaths.Add("");
            if (e.folderPaths.Count > e.folderGuids.Count)
                e.folderPaths.RemoveRange(e.folderGuids.Count, e.folderPaths.Count - e.folderGuids.Count);
        }

        public static void Save()
        {
            var d = Data;
            foreach (var e in d.entries)
            {
                Align(e);
                for (int i = 0; i < e.folderGuids.Count; i++)
                {
                    var p = AssetDatabase.GUIDToAssetPath(e.folderGuids[i]);
                    if (!string.IsNullOrEmpty(p)) e.folderPaths[i] = p;
                }
            }
            Directory.CreateDirectory(RootDir);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonUtility.ToJson(d, true), new UTF8Encoding(false));
            if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null);
            else File.Move(tmp, FilePath);
            _byGuid = null;
            NotifyChanged();
        }

        static void NotifyChanged()
        {
            if (Changed != null) Changed();
            EditorApplication.RepaintProjectWindow();
        }

        // ---------- 찾기 ----------

        static void EnsureMaps()
        {
            if (_byGuid != null) return;
            _byGuid = new Dictionary<string, BoothEntry>();
            _byPath = new Dictionary<string, BoothEntry>();
            foreach (var e in Data.entries)
            {
                foreach (var g in e.folderGuids)
                {
                    if (string.IsNullOrEmpty(g)) continue;
                    _byGuid[g] = e;
                    var p = AssetDatabase.GUIDToAssetPath(g);
                    if (!string.IsNullOrEmpty(p)) _byPath[p] = e;
                }
            }

            // 등록된 폴더의 상위 폴더는 그 안의 첫 항목으로 보여 준다.
            _groups = new Dictionary<string, Group>();
            var paths = new List<string>(_byPath.Keys);
            paths.Sort(EditorUtility.NaturalCompare);
            foreach (var path in paths)
            {
                var e = _byPath[path];
                var p = path;
                while (true)
                {
                    int i = p.LastIndexOf('/');
                    if (i <= 0) break;
                    p = p.Substring(0, i);
                    if (p == "Assets" || _byPath.ContainsKey(p)) break;
                    var g = AssetDatabase.AssetPathToGUID(p);
                    if (string.IsNullOrEmpty(g)) break;
                    Group group;
                    if (!_groups.TryGetValue(g, out group)) _groups[g] = group = new Group { first = e };
                    if (group.ids.Add(e.id)) group.count++;
                }
            }
        }

        /// <summary>자기는 등록되지 않았지만 등록된 폴더를 품은 폴더면 그 묶음.</summary>
        public static Group FindGroup(string guid)
        {
            if (string.IsNullOrEmpty(guid)) return null;
            EnsureMaps();
            Group g;
            return _groups.TryGetValue(guid, out g) ? g : null;
        }

        public static BoothEntry FindByGuid(string guid)
        {
            if (string.IsNullOrEmpty(guid)) return null;
            EnsureMaps();
            BoothEntry e;
            return _byGuid.TryGetValue(guid, out e) ? e : null;
        }

        public static BoothEntry FindById(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            foreach (var e in Data.entries) if (e.id == id) return e;
            return null;
        }

        /// <summary>이 에셋이 든 폴더 가운데 가장 가까운 등록 항목.</summary>
        public static BoothEntry FindOwner(string assetPath)
        {
            EnsureMaps();
            var p = assetPath;
            while (!string.IsNullOrEmpty(p) && p != "Assets")
            {
                BoothEntry e;
                if (_byPath.TryGetValue(p, out e)) return e;
                int i = p.LastIndexOf('/');
                if (i < 0) break;
                p = p.Substring(0, i);
            }
            return null;
        }

        /// <summary>등록된 폴더의 지금 경로 전부.</summary>
        public static ICollection<string> RegisteredPaths()
        {
            EnsureMaps();
            return _byPath.Keys;
        }

        public static List<string> ExistingFolders(BoothEntry e)
        {
            var list = new List<string>();
            foreach (var g in e.folderGuids)
            {
                var p = AssetDatabase.GUIDToAssetPath(g);
                if (!string.IsNullOrEmpty(p) && AssetDatabase.IsValidFolder(p)) list.Add(p);
            }
            return list;
        }

        // ---------- 고치기 ----------

        public static void Upsert(BoothEntry entry, byte[] newThumb, bool save = true)
        {
            var d = Data;
            if (string.IsNullOrEmpty(entry.id)) entry.id = Guid.NewGuid().ToString("N");
            if (string.IsNullOrEmpty(entry.addedAt)) entry.addedAt = DateTime.UtcNow.ToString("o");
            Align(entry);

            // 폴더 하나는 항목 하나에만.
            foreach (var other in d.entries)
            {
                if (other.id == entry.id) continue;
                Align(other);
                for (int i = other.folderGuids.Count - 1; i >= 0; i--)
                {
                    if (!entry.folderGuids.Contains(other.folderGuids[i])) continue;
                    other.folderGuids.RemoveAt(i);
                    other.folderPaths.RemoveAt(i);
                }
            }

            int idx = d.entries.FindIndex(x => x.id == entry.id);
            if (idx >= 0) d.entries[idx] = entry;
            else d.entries.Add(entry);

            if (newThumb != null && newThumb.Length > 0)
            {
                string itemId; var shared = BoothFetcher.TryGetItemId(entry.boothUrl, out itemId) ? BoothPurchases.ThumbBytes(itemId) : null;
                if (shared == null || !shared.SequenceEqual(newThumb)) WriteThumb(entry.id, newThumb);
            }
            _byGuid = null;
            if (save) Save();
        }

        public static void Remove(BoothEntry entry)
        {
            Data.entries.RemoveAll(x => x.id == entry.id);
            DropThumb(entry.id);
            try
            {
                var p = ThumbPath(entry.id);
                if (File.Exists(p)) File.Delete(p);
            }
            catch { }
            Save();
        }

        public static void AddCategory(string name)
        {
            name = (name ?? "").Trim();
            if (name.Length == 0 || Data.categories.Contains(name)) return;
            Data.categories.Add(name);
            Save();
        }

        public static void RenameCategory(string from, string to)
        {
            to = (to ?? "").Trim();
            var d = Data;
            int i = d.categories.IndexOf(from);
            if (i < 0 || to.Length == 0 || d.categories.Contains(to)) return;
            d.categories[i] = to;
            foreach (var e in d.entries) if (e.category == from) { e.category = to; e.categoryOverride = true; }
            Save();
        }

        public static void RemoveCategory(string name)
        {
            var d = Data;
            if (!d.categories.Remove(name)) return;
            foreach (var e in d.entries) if (e.category == name) e.category = "";
            Save();
        }

        // ---------- 썸네일 ----------

        static string ThumbPath(string id) { return Path.Combine(ThumbDir, id + ".jpg"); }

        public static Texture2D GetThumb(BoothEntry e)
        {
            if (e == null || string.IsNullOrEmpty(e.id)) return null;
            Texture2D tex;
            if (_thumbs.TryGetValue(e.id, out tex) && tex != null) return tex;
            tex = null;
            try
            {
                var p = ThumbPath(e.id);
                if (File.Exists(p)) tex = LoadTexture(File.ReadAllBytes(p));
            }
            catch { }
            if (tex != null) { _thumbs[e.id] = tex; return tex; }
            string itemId;
            return BoothFetcher.TryGetItemId(e.boothUrl, out itemId) ? BoothPurchases.GetThumb(itemId) : null;
        }

        public static Texture2D LoadTexture(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0) return null;
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            tex.hideFlags = HideFlags.HideAndDontSave;
            if (!tex.LoadImage(bytes, true))
            {
                UnityEngine.Object.DestroyImmediate(tex);
                return null;
            }
            tex.wrapMode = TextureWrapMode.Clamp;
            return tex;
        }

        public static long RemoveDuplicateThumbnails()
        {
            long saved = 0;
            foreach (var entry in Data.entries)
            {
                string itemId; if (!BoothFetcher.TryGetItemId(entry.boothUrl, out itemId)) continue;
                string file = ThumbPath(entry.id); if (!File.Exists(file)) continue;
                var shared = BoothPurchases.ThumbBytes(itemId); if (shared == null) continue;
                var local = File.ReadAllBytes(file); if (!local.SequenceEqual(shared)) continue;
                File.Delete(file); DropThumb(entry.id); saved += local.LongLength;
            }
            if (Changed != null) Changed();
            return saved;
        }

        static void WriteThumb(string id, byte[] bytes)
        {
            Directory.CreateDirectory(ThumbDir);
            File.WriteAllBytes(ThumbPath(id), bytes);
            DropThumb(id);
        }

        static void DropThumb(string id)
        {
            Texture2D tex;
            if (_thumbs.TryGetValue(id, out tex) && tex != null) UnityEngine.Object.DestroyImmediate(tex);
            _thumbs.Remove(id);
        }

        static void ClearThumbCache()
        {
            foreach (var t in _thumbs.Values) if (t != null) UnityEngine.Object.DestroyImmediate(t);
            _thumbs.Clear();
        }
    }
}
