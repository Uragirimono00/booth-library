using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Uragirimono.BoothLibrary
{
    /// <summary>항목 하나를 등록하거나 고치는 창. 패키지 임포트 뒤에도 이 창이 뜬다.</summary>
    public class BoothEntryEditWindow : EditorWindow
    {
        const float ThumbSize = 120f;

        [SerializeField] BoothEntry _e;
        [SerializeField] bool _isNew;
        [SerializeField] byte[] _newThumb;
        [SerializeField] string _fetchedId;
        [SerializeField] bool _nameEdited;
        [SerializeField] bool _addingCat;
        [SerializeField] string _newCat = "";
        [SerializeField] bool _urlDirty;
        [SerializeField] Vector2 _scroll;
        [SerializeField] bool _pendingImport;
        [SerializeField] string _pendingPackage;

        [NonSerialized] bool _fetching;
        [NonSerialized] string _status;
        [NonSerialized] bool _statusError;
        [NonSerialized] double _urlChangedAt;
        [NonSerialized] Texture2D _ownPreview;

        // ---------- 열기 ----------

        public static void OpenForImport(string packageName, List<string> roots, ICollection<string> newRoots = null)
        {
            var existing = FindExistingForImport(packageName, roots, newRoots);
            if (existing == null)
            {
                OpenNew(packageName, roots, packageName);
                return;
            }
            var have = BoothLibraryDB.ExistingFolders(existing);
            var extra = roots.Where(r => !have.Any(p => r == p || r.StartsWith(p + "/"))).ToList();
            if (extra.Count == 0) return; // 등록해 둔 항목을 다시 임포트한 것 — 물을 게 없음
            OpenEdit(existing, extra, packageName);
        }

        public static BoothEntry FindExistingForImport(string packageName, List<string> roots, ICollection<string> newRoots)
        {
            foreach (var r in roots)
            {
                var e = BoothLibraryDB.FindByGuid(AssetDatabase.AssetPathToGUID(r));
                if (e != null) return e;
            }
            if (!string.IsNullOrEmpty(packageName))
            {
                var e = BoothLibraryDB.Data.entries.FirstOrDefault(x => x.packageName == packageName);
                if (e != null) return e;
            }
            // 새 폴더 없이 등록된 폴더 안의 파일만 바뀌었으면 그 항목의 갱신으로 본다.
            if (newRoots != null && newRoots.Count > 0) return null;
            BoothEntry owner = null;
            foreach (var r in roots)
            {
                var o = BoothLibraryDB.FindOwner(r);
                if (o == null || (owner != null && o != owner)) return null;
                owner = o;
            }
            return owner;
        }

        public static void OpenNew(string defaultName, IList<string> folders, string packageName = null)
        {
            var e = new BoothEntry { name = defaultName ?? "", packageName = packageName ?? "", category = "" };
            var w = Create(e, true, packageName);
            if (folders != null) foreach (var f in folders) w.AddFolder(f);

            // 구매 목록에 딱 맞는 상품이 있으면 그 정보로 채운다.
            BoothPurchases.Item bought = null;
            try { bought = BoothMatcher.MatchPackage(packageName, folders, BoothPurchases.Items); }
            catch (Exception ex) { Debug.LogWarning("[부스 라이브러리] 구매 목록 맞추기 실패: " + ex.Message); }
            if (bought != null)
            {
                w.ApplyPurchase(bought);
                return;
            }

            // 상품 페이지 주소를 복사해 둔 채로 임포트했으면 바로 채운다.
            var clip = EditorGUIUtility.systemCopyBuffer;
            string id;
            if (!string.IsNullOrEmpty(clip) && clip.Length < 300 && BoothFetcher.TryGetItemId(clip, out id))
            {
                e.boothUrl = NormalizeUrl(clip);
                w._urlDirty = true;
            }
        }

        public static void OpenEdit(BoothEntry existing, IList<string> extraFolders = null, string packageName = null)
        {
            var e = existing.Clone();
            if (!string.IsNullOrEmpty(packageName) && string.IsNullOrEmpty(e.packageName)) e.packageName = packageName;
            var w = Create(e, false, packageName);
            w._nameEdited = !string.IsNullOrEmpty(e.name);
            string id;
            if (BoothFetcher.TryGetItemId(e.boothUrl, out id)) w._fetchedId = id;
            if (extraFolders != null) foreach (var f in extraFolders) w.AddFolder(f);
        }

        static BoothEntryEditWindow Create(BoothEntry e, bool isNew, string packageName)
        {
            var w = CreateInstance<BoothEntryEditWindow>();
            w._e = e;
            w._isNew = isNew;
            w._pendingImport = !string.IsNullOrEmpty(packageName);
            w._pendingPackage = packageName;
            w.titleContent = new GUIContent(string.IsNullOrEmpty(packageName) ? (isNew ? L.T("폴더 등록") : L.T("항목 편집")) : L.T("패키지 등록 — ") + packageName);
            w.minSize = new Vector2(460, 400);
            var main = EditorGUIUtility.GetMainWindowPosition();
            var size = new Vector2(520, 470);
            w.position = new Rect(main.x + (main.width - size.x) * 0.5f, main.y + (main.height - size.y) * 0.5f, size.x, size.y);
            w.ShowUtility();
            w.Focus();
            return w;
        }

        static string NormalizeUrl(string url)
        {
            url = (url ?? "").Trim();
            string id;
            if (url.Length > 0 && !url.StartsWith("http", StringComparison.OrdinalIgnoreCase) && BoothFetcher.TryGetItemId(url, out id))
                url = "https://" + url;
            return url;
        }

        // ---------- 폴더 목록 ----------

        void AddFolder(string path)
        {
            if (string.IsNullOrEmpty(path) || !AssetDatabase.IsValidFolder(path)) return;
            var guid = AssetDatabase.AssetPathToGUID(path);
            if (string.IsNullOrEmpty(guid) || _e.folderGuids.Contains(guid)) return;
            SyncPaths();
            _e.folderGuids.Add(guid);
            _e.folderPaths.Add(path);
            if (string.IsNullOrEmpty(_e.name)) _e.name = Path.GetFileName(path);
        }

        void SyncPaths()
        {
            while (_e.folderPaths.Count < _e.folderGuids.Count) _e.folderPaths.Add("");
            if (_e.folderPaths.Count > _e.folderGuids.Count)
                _e.folderPaths.RemoveRange(_e.folderGuids.Count, _e.folderPaths.Count - _e.folderGuids.Count);
        }

        // ---------- Booth 정보 ----------

        void Update()
        {
            if (!_urlDirty || _fetching || _e == null) return;
            if (EditorApplication.timeSinceStartup - _urlChangedAt < 0.5) return;
            _urlDirty = false;
            string id;
            if (BoothFetcher.TryGetItemId(_e.boothUrl, out id) && id != _fetchedId) StartFetch(id);
        }

        void StartFetch(string id)
        {
            _fetching = true;
            _status = L.T("받아 오는 중…");
            _statusError = false;
            Repaint();
            BoothFetcher.Fetch(id, r =>
            {
                if (this == null) return;
                ApplyFetch(r);
            });
        }

        void ApplyFetch(BoothFetcher.Result r)
        {
            _fetching = false;
            if (!r.ok)
            {
                _status = r.error;
                _statusError = true;
                Repaint();
                return;
            }
            _fetchedId = r.itemId;
            _status = "";
            if (!_nameEdited || string.IsNullOrEmpty(_e.name)) _e.name = r.name;
            _e.shopName = r.shopName ?? "";
            _e.shopUrl = r.shopUrl ?? "";
            _e.price = r.price ?? "";
            if (string.IsNullOrEmpty(_e.category))
                _e.category = BoothFetcher.SuggestCategory(r, BoothLibraryDB.Data.categories);
            if (r.image != null) SetNewThumb(r.image);
            GUI.FocusControl(null);
            Repaint();
        }

        void ApplyPurchase(BoothPurchases.Item item)
        {
            BoothMatcher.ApplyTo(_e, item);
            _fetchedId = item.itemId;
            _nameEdited = true;
            _urlDirty = false;
            _status = "";
            var bytes = BoothPurchases.ThumbBytes(item.itemId);
            if (bytes != null) SetNewThumb(bytes);
            GUI.FocusControl(null);
            Repaint();
        }

        void SetNewThumb(byte[] bytes)
        {
            _newThumb = bytes;
            if (_ownPreview != null) DestroyImmediate(_ownPreview);
            _ownPreview = null;
        }

        Texture2D Preview()
        {
            if (_newThumb != null && _newThumb.Length > 0)
            {
                if (_ownPreview == null) _ownPreview = BoothLibraryDB.LoadTexture(_newThumb);
                return _ownPreview;
            }
            return BoothLibraryDB.GetThumb(_e);
        }

        void PickImage()
        {
            var path = EditorUtility.OpenFilePanel(L.T("썸네일 이미지"), "", "png,jpg,jpeg");
            if (string.IsNullOrEmpty(path)) return;
            try
            {
                var bytes = BoothFetcher.NormalizeThumb(File.ReadAllBytes(path));
                if (bytes == null)
                {
                    _status = L.T("이미지를 읽지 못함");
                    _statusError = true;
                    return;
                }
                SetNewThumb(bytes);
            }
            catch (Exception ex)
            {
                _status = ex.Message;
                _statusError = true;
            }
        }

        void OnDestroy()
        {
            if (_ownPreview != null) DestroyImmediate(_ownPreview);
        }

        // ---------- 화면 ----------

        void OnGUI()
        {
            if (_e == null)
            {
                Close();
                return;
            }
            S.Ensure();
            HandleDrop();
            var data = BoothLibraryDB.Data;
            float oldLabel = EditorGUIUtility.labelWidth;
            EditorGUIUtility.labelWidth = 72;

            GUILayout.Space(12);
            using (new GUILayout.HorizontalScope())
            {
                GUILayout.Space(12);
                using (new GUILayout.VerticalScope(GUILayout.Width(ThumbSize)))
                {
                    var tr = GUILayoutUtility.GetRect(ThumbSize, ThumbSize, GUILayout.Width(ThumbSize), GUILayout.Height(ThumbSize));
                    EditorGUI.DrawRect(tr, S.Empty);
                    var tex = Preview();
                    if (tex != null) GUI.DrawTexture(tr, tex, ScaleMode.ScaleAndCrop);
                    GUILayout.Space(2);
                    if (GUILayout.Button(L.T("이미지 선택"), EditorStyles.miniButton)) PickImage();
                    if (BoothPurchases.Items.Count > 0 && GUILayout.Button(L.T("구매 목록에서"), EditorStyles.miniButton))
                        BoothPurchasePicker.Open(item => { if (this != null) ApplyPurchase(item); });
                }
                GUILayout.Space(10);
                using (new GUILayout.VerticalScope())
                {
                    EditorGUI.BeginChangeCheck();
                    var n = EditorGUILayout.TextField(L.T("이름"), _e.name ?? "");
                    if (EditorGUI.EndChangeCheck())
                    {
                        _e.name = n;
                        _nameEdited = true;
                    }

                    using (new GUILayout.HorizontalScope())
                    {
                        EditorGUI.BeginChangeCheck();
                        var u = EditorGUILayout.TextField(L.T("Booth 주소"), _e.boothUrl ?? "");
                        if (EditorGUI.EndChangeCheck())
                        {
                            _e.boothUrl = u;
                            _urlDirty = true;
                            _urlChangedAt = EditorApplication.timeSinceStartup;
                        }
                        if (GUILayout.Button(L.T("붙여넣기"), EditorStyles.miniButton, GUILayout.Width(66)))
                        {
                            _e.boothUrl = NormalizeUrl(EditorGUIUtility.systemCopyBuffer);
                            GUI.FocusControl(null);
                            _urlDirty = true;
                            _urlChangedAt = 0;
                        }
                    }

                    string id;
                    bool validUrl = BoothFetcher.TryGetItemId(_e.boothUrl, out id);
                    using (new GUILayout.HorizontalScope())
                    {
                        EditorGUILayout.PrefixLabel(L.T("상점"));
                        var shop = string.IsNullOrEmpty(_e.shopName) ? "—" : _e.shopName;
                        if (!string.IsNullOrEmpty(_e.price)) shop += "   " + _e.price;
                        GUILayout.Label(shop, S.rowName, GUILayout.MinWidth(0), GUILayout.Height(18));
                        using (new EditorGUI.DisabledScope(!validUrl || _fetching))
                        {
                            if (GUILayout.Button(L.T("다시 받기"), EditorStyles.miniButton, GUILayout.Width(66)))
                            {
                                GUI.FocusControl(null);
                                StartFetch(id);
                            }
                        }
                    }

                    if (!string.IsNullOrEmpty(_e.packageName))
                    {
                        using (new GUILayout.HorizontalScope())
                        {
                            EditorGUILayout.PrefixLabel(L.T("패키지"));
                            GUILayout.Label(_e.packageName, S.rowName, GUILayout.MinWidth(0), GUILayout.Height(18));
                        }
                    }

                    if (!string.IsNullOrEmpty(_status))
                        GUILayout.Label(_status, _statusError ? S.error : S.sub);
                    else if (!validUrl && !string.IsNullOrEmpty(_e.boothUrl))
                        GUILayout.Label(L.T("Booth 상품 주소가 아님"), S.error);
                }
                GUILayout.Space(12);
            }

            GUILayout.Space(8);
            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            DrawCategories(data);
            GUILayout.Space(8);
            DrawFolders();
            GUILayout.Space(8);
            using (new GUILayout.HorizontalScope())
            {
                GUILayout.Space(12);
                using (new GUILayout.VerticalScope())
                {
                    GUILayout.Label(L.T("메모"), S.section);
                    _e.memo = EditorGUILayout.TextArea(_e.memo ?? "", GUILayout.MinHeight(36));
                }
                GUILayout.Space(12);
            }
            EditorGUILayout.EndScrollView();

            GUILayout.FlexibleSpace();
            var line = GUILayoutUtility.GetRect(0, 1, GUILayout.ExpandWidth(true));
            EditorGUI.DrawRect(line, S.Line);
            GUILayout.Space(8);
            using (new GUILayout.HorizontalScope())
            {
                GUILayout.Space(12);
                if (!_isNew && GUILayout.Button(L.T("목록에서 빼기"), GUILayout.Width(100), GUILayout.Height(24)))
                {
                    if (ConfirmRemove(_e))
                    {
                        BoothLibraryDB.Remove(_e);
                        Close();
                        GUIUtility.ExitGUI();
                    }
                }
                GUILayout.FlexibleSpace();
                if (GUILayout.Button(L.T("취소"), GUILayout.Width(80), GUILayout.Height(24)))
                {
                    Close();
                    GUIUtility.ExitGUI();
                }
                if (GUILayout.Button(L.T("저장"), GUILayout.Width(80), GUILayout.Height(24)))
                {
                    Save();
                    GUIUtility.ExitGUI();
                }
                GUILayout.Space(12);
            }
            GUILayout.Space(10);
            EditorGUIUtility.labelWidth = oldLabel;
        }

        void DrawCategories(BoothLibraryFile data)
        {
            using (new GUILayout.HorizontalScope())
            {
                GUILayout.Space(12);
                GUILayout.Label(L.T("분류"), S.section);
            }

            float avail = position.width - 24f;
            float x = 0;
            var style = EditorStyles.miniButton;
            GUILayout.BeginHorizontal();
            GUILayout.Space(12);
            for (int i = 0; i <= data.categories.Count; i++)
            {
                bool isAdd = i == data.categories.Count;
                if (isAdd && _addingCat) break;
                var label = isAdd ? "＋" : data.categories[i];
                float w = Mathf.Max(isAdd ? 26f : 44f, style.CalcSize(new GUIContent(L.T(label))).x + 8f);
                if (x + w > avail && x > 0)
                {
                    GUILayout.EndHorizontal();
                    GUILayout.BeginHorizontal();
                    GUILayout.Space(12);
                    x = 0;
                }
                if (isAdd)
                {
                    if (GUILayout.Button(label, style, GUILayout.Width(w))) _addingCat = true;
                }
                else
                {
                    bool on = _e.category == label;
                    bool now = GUILayout.Toggle(on, L.T(label), style, GUILayout.Width(w));
                    if (now != on) { _e.category = now ? label : ""; _e.categoryOverride = true; }
                }
                x += w + 3f;
            }
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();

            if (_addingCat)
            {
                using (new GUILayout.HorizontalScope())
                {
                    GUILayout.Space(12);
                    _newCat = EditorGUILayout.TextField(_newCat, GUILayout.Width(160));
                    if (GUILayout.Button(L.T("추가"), EditorStyles.miniButton, GUILayout.Width(44)))
                    {
                        var c = (_newCat ?? "").Trim();
                        if (c.Length > 0)
                        {
                            BoothLibraryDB.AddCategory(c);
                            _e.category = c;
                            _e.categoryOverride = true;
                        }
                        _addingCat = false;
                        _newCat = "";
                        GUI.FocusControl(null);
                    }
                    if (GUILayout.Button(L.T("취소"), EditorStyles.miniButton, GUILayout.Width(44)))
                    {
                        _addingCat = false;
                        _newCat = "";
                        GUI.FocusControl(null);
                    }
                    GUILayout.FlexibleSpace();
                }
            }
        }

        void DrawFolders()
        {
            SyncPaths();
            using (new GUILayout.HorizontalScope())
            {
                GUILayout.Space(12);
                GUILayout.Label(L.T("폴더"), S.section);
            }

            int remove = -1;
            for (int i = 0; i < _e.folderGuids.Count; i++)
            {
                var guid = _e.folderGuids[i];
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var obj = string.IsNullOrEmpty(path) ? null : AssetDatabase.LoadAssetAtPath<DefaultAsset>(path);
                using (new GUILayout.HorizontalScope())
                {
                    GUILayout.Space(12);
                    if (obj == null)
                    {
                        GUILayout.Label(L.T("없음") + "   " + _e.folderPaths[i], S.error, GUILayout.MinWidth(0));
                    }
                    else
                    {
                        var picked = EditorGUILayout.ObjectField(obj, typeof(DefaultAsset), false);
                        if (picked != obj && picked != null)
                        {
                            var np = AssetDatabase.GetAssetPath(picked);
                            var ng = AssetDatabase.AssetPathToGUID(np);
                            if (AssetDatabase.IsValidFolder(np) && !_e.folderGuids.Contains(ng))
                            {
                                _e.folderGuids[i] = ng;
                                _e.folderPaths[i] = np;
                            }
                        }
                    }
                    if (GUILayout.Button("−", EditorStyles.miniButton, GUILayout.Width(22))) remove = i;
                    GUILayout.Space(12);
                }

                var other = BoothLibraryDB.FindByGuid(guid);
                if (other != null && other.id != _e.id)
                {
                    using (new GUILayout.HorizontalScope())
                    {
                        GUILayout.Space(14);
                        GUILayout.Label(other.name + " · " + L.T("등록된 폴더 — 저장하면 이 항목으로 옮김"), S.sub, GUILayout.MinWidth(0));
                    }
                }
            }
            if (remove >= 0)
            {
                _e.folderGuids.RemoveAt(remove);
                _e.folderPaths.RemoveAt(remove);
            }

            using (new GUILayout.HorizontalScope())
            {
                GUILayout.Space(12);
                var add = EditorGUILayout.ObjectField(null, typeof(DefaultAsset), false);
                if (add != null) AddFolder(AssetDatabase.GetAssetPath(add));
                GUILayout.Space(22 + 12 + 3);
            }
        }

        void HandleDrop()
        {
            var ev = Event.current;
            if (ev.type != EventType.DragUpdated && ev.type != EventType.DragPerform) return;
            var folders = DragAndDrop.paths.Where(AssetDatabase.IsValidFolder).ToList();
            if (folders.Count == 0) return;
            DragAndDrop.visualMode = DragAndDropVisualMode.Link;
            if (ev.type == EventType.DragPerform)
            {
                DragAndDrop.AcceptDrag();
                foreach (var f in folders) AddFolder(f);
            }
            ev.Use();
        }

        void Save()
        {
            _e.name = (_e.name ?? "").Trim();
            if (_e.name.Length == 0)
            {
                var first = BoothLibraryDB.ExistingFolders(_e).FirstOrDefault();
                _e.name = !string.IsNullOrEmpty(_e.packageName) ? _e.packageName : first != null ? Path.GetFileName(first) : L.T("이름 없음");
            }
            _e.boothUrl = NormalizeUrl(_e.boothUrl);
            SyncPaths();
            if (_pendingImport) BoothVersions.RecordImport(_e, _pendingPackage);
            BoothLibraryDB.Upsert(_e, _newThumb);
            Close();
        }

        public static bool ConfirmRemove(BoothEntry e)
        {
            return EditorUtility.DisplayDialog(L.T("목록에서 빼기"), L.F("'{0}' 등록을 지울까요?\n폴더와 파일은 그대로 남습니다.", e.name), L.T("빼기"), L.T("취소"));
        }
    }
}
