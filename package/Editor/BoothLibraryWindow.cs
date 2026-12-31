using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.IMGUI.Controls;
using UnityEditorInternal;
using UnityEngine;

namespace Uragirimono.BoothLibrary
{
    /// <summary>등록한 항목을 분류별로 썸네일과 함께 보는 창.</summary>
    public class BoothLibraryWindow : EditorWindow
    {
        const string KAll = "*all", KNone = "*none", KUnreg = "*unreg", KLocal = "*local", KOwned = "*owned", KUpdates = "*updates", KVersionMissing = "*versionMissing";
        const float SideW = 168f, Gap = 12f, Pad = 12f, TextH = 68f, DetailH = 116f, ToolbarH = 50f;

        [SerializeField] string _filter = KAll;
        [SerializeField] string _search = "";
        [SerializeField] float _size = 128f;
        [SerializeField] float _iconSize = 88f;
        [SerializeField] string _selectedId;
        [SerializeField] Vector2 _sideScroll, _gridScroll, _unregScroll;

        public enum ViewMode { Cards, Icons, List }
        public enum SortMode { PurchaseNewest, RegisteredNewest, Name, Creator }
        [SerializeField] ViewMode _viewMode;
        [SerializeField] SortMode _sortMode;
        SearchField _searchField;
        bool _dirty = true;
        bool _scrollToSelected;
        readonly List<BoothEntry> _visible = new List<BoothEntry>();
        readonly Dictionary<string, int> _counts = new Dictionary<string, int>();
        readonly List<string> _unreg = new List<string>();
        readonly List<BoothMatcher.Suggestion> _rows = new List<BoothMatcher.Suggestion>();
        readonly List<BoothMatcher.Suggestion> _rowsShown = new List<BoothMatcher.Suggestion>();
        string _rowsSignature;
        int _sureCount;
        int _noneCount, _localCount, _ownedCount, _updatesCount, _versionMissingCount;

        [MenuItem("Tools/Booth Library")]
        public static void Open()
        {
            var w = GetWindow<BoothLibraryWindow>();
            w.titleContent = new GUIContent(L.T("부스 라이브러리"));
            w.minSize = new Vector2(520, 320);
            w.Show();
        }

        public static void ShowEntry(BoothEntry e)
        {
            Open();
            var w = GetWindow<BoothLibraryWindow>();
            w._filter = KAll;
            w._search = "";
            w._selectedId = e.id;
            w._scrollToSelected = true;
            w._dirty = true;
            w.Repaint();
        }

        [MenuItem("Assets/부스 라이브러리에 등록…", false, 19)]
        static void RegisterSelected()
        {
            RegisterFolders(SelectedFolders());
        }

        [MenuItem("Assets/부스 라이브러리에 등록…", true)]
        static bool RegisterSelectedValidate()
        {
            return SelectedFolders().Count > 0;
        }

        static List<string> SelectedFolders()
        {
            return Selection.assetGUIDs.Select(g => AssetDatabase.GUIDToAssetPath(g)).Where(p => AssetDatabase.IsValidFolder(p)).ToList();
        }

        public static void RegisterFolders(List<string> folders)
        {
            foreach (var f in folders)
            {
                var existing = BoothLibraryDB.FindByGuid(AssetDatabase.AssetPathToGUID(f));
                if (existing == null) continue;
                BoothEntryEditWindow.OpenEdit(existing, folders);
                return;
            }
            BoothEntryEditWindow.OpenNew(folders.Count > 0 ? Path.GetFileName(folders[0]) : "", folders);
        }

        void OnEnable()
        {
            _viewMode = (ViewMode)EditorPrefs.GetInt("BoothLibrary.viewMode", 0);
            _sortMode = (SortMode)EditorPrefs.GetInt("BoothLibrary.sortMode", 0);
            wantsMouseMove = true;
            _dirty = true;
            BoothLibraryDB.Changed += MarkDirty;
            BoothPurchases.Changed += MarkDirty;
            BoothPackageUpdates.Changed += Repaint;
            L.Changed += MarkDirty;
            EditorApplication.projectChanged += MarkDirty;
            EditorApplication.delayCall += () =>
            {
                if (this == null || BoothPurchases.Busy || SessionState.GetBool("BoothLibrary.localVersionsScanned", false)) return;
                SessionState.SetBool("BoothLibrary.localVersionsScanned", true);
                BoothAutoCatalog.AddMissingPurchases();
                BoothLocalVersions.ScanAll();
            };
        }

        void OnDisable()
        {
            BoothLibraryDB.Changed -= MarkDirty;
            BoothPurchases.Changed -= MarkDirty;
            BoothPackageUpdates.Changed -= Repaint;
            L.Changed -= MarkDirty;
            EditorApplication.projectChanged -= MarkDirty;
        }

        void MarkDirty()
        {
            _dirty = true;
            _rowsSignature = null;
            Repaint();
        }

        // ---------- 목록 만들기 ----------

        void Rebuild()
        {
            _dirty = false;
            var d = BoothLibraryDB.Data;
            if (_filter != KAll && _filter != KNone && _filter != KUnreg && _filter != KLocal && _filter != KOwned && _filter != KUpdates && _filter != KVersionMissing && !d.categories.Contains(_filter)) _filter = KAll;
            _counts.Clear();
            _noneCount = 0;
            _localCount = 0;
            _ownedCount = 0;
            _updatesCount = 0;
            _versionMissingCount = 0;
            foreach (var e in d.entries)
            {
                if (BoothLibraryDB.ExistingFolders(e).Count > 0) _localCount++;
                else _ownedCount++;
                if (BoothVersions.Get(e).NeedsAttention) _updatesCount++;
                if (BoothLibraryDB.ExistingFolders(e).Count > 0 && string.IsNullOrEmpty(e.installedVersion)) _versionMissingCount++;
                if (HasCategory(e, d))
                {
                    int c;
                    _counts.TryGetValue(e.category, out c);
                    _counts[e.category] = c + 1;
                }
                else _noneCount++;
            }

            var terms = (_search ?? "").ToLowerInvariant().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            _visible.Clear();
            foreach (var e in d.entries)
            {
                if (_filter == KNone) { if (HasCategory(e, d)) continue; }
                else if (_filter == KLocal) { if (BoothLibraryDB.ExistingFolders(e).Count == 0) continue; }
                else if (_filter == KOwned) { if (BoothLibraryDB.ExistingFolders(e).Count > 0) continue; }
                else if (_filter == KUpdates) { if (!BoothVersions.Get(e).NeedsAttention) continue; }
                else if (_filter == KVersionMissing) { if (BoothLibraryDB.ExistingFolders(e).Count == 0 || !string.IsNullOrEmpty(e.installedVersion)) continue; }
                else if (_filter != KAll && _filter != KUnreg && e.category != _filter) continue;
                if (!Matches(e, terms)) continue;
                _visible.Add(e);
            }
            var purchaseOrder = BoothPurchases.Items.Select((item, index) => new { item.itemId, order = item.purchaseOrderKnown ? item.purchaseOrder : index })
                .GroupBy(x => x.itemId).ToDictionary(g => g.Key, g => g.First().order);
            _visible.Sort((a, b) => CompareEntries(a, b, _sortMode, purchaseOrder));

            BuildUnregistered(d);
            BuildRows();
            _rowsShown.Clear();
            foreach (var row in _rows)
            {
                var low = row.folder.ToLowerInvariant();
                if (row.Best != null) low += "\n" + (row.Best.item.name ?? "").ToLowerInvariant() + "\n" + (row.Best.item.shopName ?? "").ToLowerInvariant();
                if (terms.All(t => low.Contains(t))) _rowsShown.Add(row);
            }
        }

        // 등록 안 한 폴더마다 구매 목록에서 맞는 상품을 찾아 둔다. 목록이 바뀔 때만 다시 계산한다.
        void BuildRows()
        {
            var items = BoothPurchases.Items;
            bool match = items.Count > 0 && !BoothPurchases.Busy;
            var signature = (match ? BoothPurchases.Version.ToString() : "-") + "|" + string.Join("|", _unreg) + "||" + string.Join("|", BoothLibraryDB.RegisteredPaths());
            if (signature == _rowsSignature) return;
            _rowsSignature = signature;
            _rows.Clear();
            if (match)
            {
                try
                {
                    _rows.AddRange(BoothMatcher.Build(_unreg, items));
                }
                catch (Exception ex)
                {
                    Debug.LogWarning("[부스 라이브러리] 구매 목록 맞추기 실패: " + ex);
                    _rows.Clear();
                }
            }
            if (_rows.Count == 0) foreach (var p in _unreg) _rows.Add(new BoothMatcher.Suggestion { folder = p });
            if (match)
            {
                // 상점 폴더째로 등록된 항목은 맞는 하위 폴더로 좁히자고 맨 위에 올린다.
                try { _rows.InsertRange(0, BoothMatcher.Narrow(items)); }
                catch (Exception ex) { Debug.LogWarning("[부스 라이브러리] 구매 목록 맞추기 실패: " + ex); }
            }
            // 확실한 것, 후보가 있는 것, 나머지 순서로.
            var ordered = _rows.OrderBy(r => r.sure ? 0 : r.Best != null ? 1 : 2).ToList();
            _rows.Clear();
            _rows.AddRange(ordered);
            _sureCount = _rows.Count(r => r.sure);
        }

        static bool HasCategory(BoothEntry e, BoothLibraryFile d)
        {
            return !string.IsNullOrEmpty(e.category) && d.categories.Contains(e.category);
        }

        static bool Matches(BoothEntry e, string[] terms)
        {
            if (terms.Length == 0) return true;
            var hay = string.Join("\n", new[] { e.name, e.shopName, e.packageName, e.memo, e.category, string.Join("\n", e.folderPaths) }).ToLowerInvariant();
            foreach (var t in terms) if (!hay.Contains(t)) return false;
            return true;
        }

        // 등록 안 된 최상위 폴더. 안쪽에 등록된 폴더가 있으면 그 옆의 하위 폴더를 대신 보여 준다.
        void BuildUnregistered(BoothLibraryFile d)
        {
            _unreg.Clear();
            _unreg.AddRange(BoothAutoCatalog.UnregisteredFolders());
        }

        // ---------- 화면 ----------

        void OnGUI()
        {
            S.Ensure();
            if (_searchField == null) _searchField = new SearchField();
            if (_dirty && Event.current.type == EventType.Layout) Rebuild();
            HandleDrop();

            DrawToolbar();
            var selected = _filter == KUnreg ? null : BoothLibraryDB.FindById(_selectedId);
            using (new GUILayout.HorizontalScope())
            {
                DrawSidebar();
                using (new GUILayout.VerticalScope())
                {
                    if (_filter == KUnreg) DrawUnregistered();
                    else
                    {
                        DrawPurchaseBar();
                        DrawGrid(selected != null);
                    }
                    if (selected != null) DrawDetail(selected);
                }
            }
            if (Event.current.type == EventType.MouseMove) Repaint();
        }

        static GUIContent ActionIcon(string label, string icon, string tooltip = null)
        {
            return new GUIContent(string.IsNullOrEmpty(label) ? "" : " " + L.T(label), EditorGUIUtility.IconContent(icon).image, L.T(tooltip ?? label));
        }
        public static int CompareEntries(BoothEntry a, BoothEntry b, SortMode mode, Dictionary<string, int> order)
        {
            int value = 0;
            if (mode == SortMode.PurchaseNewest)
            {
                string ai, bi; int ar = int.MaxValue, br = int.MaxValue;
                if (BoothFetcher.TryGetItemId(a.boothUrl, out ai)) order.TryGetValue(ai, out ar);
                if (BoothFetcher.TryGetItemId(b.boothUrl, out bi)) order.TryGetValue(bi, out br);
                if (ai == null || !order.ContainsKey(ai)) ar = int.MaxValue;
                if (bi == null || !order.ContainsKey(bi)) br = int.MaxValue;
                value = ar.CompareTo(br);
            }
            else if (mode == SortMode.RegisteredNewest) value = string.CompareOrdinal(b.addedAt ?? "", a.addedAt ?? "");
            else if (mode == SortMode.Creator) value = string.Compare(a.shopName, b.shopName, StringComparison.CurrentCultureIgnoreCase);
            if (value == 0) value = string.Compare(a.name, b.name, StringComparison.CurrentCultureIgnoreCase);
            return value != 0 ? value : string.CompareOrdinal(a.id, b.id);
        }
        void DrawToolbar()
        {
            using (new GUILayout.HorizontalScope(EditorStyles.toolbar, GUILayout.Height(26)))
            {
                GUILayout.Space(8);
                var search = _searchField.OnToolbarGUI(_search, GUILayout.MinWidth(90));
                if (search != _search) { _search = search; _dirty = true; }
                using (new EditorGUI.DisabledScope(BoothPurchases.Busy || BoothDownloads.Busy || BoothPackageUpdates.Busy))
                    if (GUILayout.Button(ActionIcon("구매 목록", "Refresh", "구매 목록 불러오기"), EditorStyles.toolbarButton, GUILayout.Width(105))) BoothPurchases.Sync();
                if (GUILayout.Button(ActionIcon("", "Toolbar Plus", "폴더 등록"), EditorStyles.toolbarButton, GUILayout.Width(28))) RegisterFolders(SelectedFolders());
                if (GUILayout.Button(ActionIcon("", "Folder Icon", "저장 공간"), EditorStyles.toolbarButton, GUILayout.Width(28))) BoothStorageWindow.Open();
                var savedColor = GUI.color;
                if (BoothPackageUpdates.Latest != null && BoothVersions.Compare(BoothPackageUpdates.Latest.version, BoothPackageUpdates.Version) > 0) GUI.color = new Color(1, .75f, .35f);
                if (GUILayout.Button(new GUIContent("v" + BoothPackageUpdates.Version, L.T("Booth Library 업데이트")), EditorStyles.toolbarButton, GUILayout.Width(58))) BoothPackageUpdateWindow.Open();
                GUI.color = savedColor;
                if (GUILayout.Button(ActionIcon("", "_Popup", "설정"), EditorStyles.toolbarButton, GUILayout.Width(28))) ShowSettingsMenu();
            }
            using (new GUILayout.HorizontalScope(EditorStyles.toolbar, GUILayout.Height(24)))
            {
                GUILayout.Space(8); GUILayout.Label(L.F("{0}개 상품", _visible.Count), EditorStyles.miniLabel, GUILayout.Width(90));
                string[] labels = { L.T("최근 구매순"), L.T("최근 등록순"), L.T("이름순"), L.T("제작자순") };
                int sort = EditorGUILayout.Popup((int)_sortMode, labels, EditorStyles.toolbarPopup, GUILayout.Width(115));
                if (sort != (int)_sortMode) { _sortMode = (SortMode)sort; EditorPrefs.SetInt("BoothLibrary.sortMode", sort); _dirty = true; _gridScroll = Vector2.zero; }
                GUILayout.FlexibleSpace();
                if (_filter != KUnreg)
                {
                    if (_viewMode == ViewMode.Icons) _iconSize = GUILayout.HorizontalSlider(_iconSize, 48, 104, GUILayout.Width(70));
                    else if (_viewMode == ViewMode.Cards) _size = GUILayout.HorizontalSlider(_size, 80, 220, GUILayout.Width(70));
                }
                GUILayout.Space(8);
                string[] icons = { "PreMatQuad", "gridview", "listview" };
                string[] tips = { "카드 보기", "아이콘 보기", "목록 보기" };
                for (int i = 0; i < 3; i++)
                {
                    bool active = _viewMode == (ViewMode)i;
                    var background = GUI.backgroundColor; if (active) GUI.backgroundColor = new Color(.5f, .75f, 1f);
                    if (GUILayout.Toggle(active, ActionIcon("", icons[i], tips[i]), EditorStyles.toolbarButton, GUILayout.Width(30)) && !active)
                    { _viewMode = (ViewMode)i; EditorPrefs.SetInt("BoothLibrary.viewMode", i); _gridScroll = Vector2.zero; }
                    GUI.backgroundColor = background;
                }
                GUILayout.Space(4);
            }
        }

        void ShowSettingsMenu()
        {
            var d = BoothLibraryDB.Data;
            var m = new GenericMenu();
            m.AddItem(new GUIContent(L.T("Booth Library 업데이트")), false, BoothPackageUpdateWindow.Open);
            m.AddItem(new GUIContent(L.T("저장 공간")), false, BoothStorageWindow.Open);
            m.AddSeparator("");
            L.AddLanguageMenu(m);
            m.AddItem(new GUIContent(L.T("기존 폴더 버전 찾기")), false, () => { BoothLocalVersions.ScanAll(true, true); MarkDirty(); });
            m.AddItem(new GUIContent(L.T("하루 한 번 업데이트 확인")), BoothPurchases.DailyChecks, () => BoothPurchases.DailyChecks = !BoothPurchases.DailyChecks);
            m.AddSeparator("");
            m.AddItem(new GUIContent(L.T("패키지 임포트 뒤 등록 창 띄우기")), d.askOnImport, () => { d.askOnImport = !d.askOnImport; BoothLibraryDB.Save(); });
            m.AddItem(new GUIContent(L.T("프로젝트 창·인스펙터에 표시")), d.projectOverlay, () => { d.projectOverlay = !d.projectOverlay; BoothLibraryDB.Save(); });
            m.AddSeparator("");
            if (BoothPurchases.Busy) m.AddDisabledItem(new GUIContent(L.T("Booth 구매 목록 불러오기")));
            else m.AddItem(new GUIContent(L.T("Booth 구매 목록 불러오기")), false, BoothPurchases.Sync);
            if (BoothPurchases.Busy) m.AddDisabledItem(new GUIContent(L.T("구매 상품 자동 분류·폴더 연결")));
            else m.AddItem(new GUIContent(L.T("구매 상품 자동 분류·폴더 연결")), false, () =>
            {
                BoothAutoCatalog.Run();
                MarkDirty();
            });
            AddBrowserItems(m, L.T("로그인 브라우저/"));
            m.AddItem(new GUIContent(L.T("Booth 로그인 정보 지우기")), false, () =>
            {
                if (EditorUtility.DisplayDialog(L.T("로그인 정보 지우기"), L.T("이 도구의 브라우저에 남은 Booth 로그인을 지울까요?"), L.T("지우기"), L.T("취소"))) BoothPurchases.ForgetLogin();
            });
            m.AddItem(new GUIContent(L.T("구매 목록 지우기")), false, () =>
            {
                if (EditorUtility.DisplayDialog(L.T("구매 목록 지우기"), L.T("불러온 구매 목록을 지울까요?\n등록한 항목은 그대로 남습니다."), L.T("지우기"), L.T("취소"))) BoothPurchases.ClearList();
            });
            m.AddSeparator("");
            m.AddItem(new GUIContent(L.T("분류 관리…")), false, BoothCategoryWindow.Open);
            m.AddItem(new GUIContent(L.T("저장 폴더 열기")), false, () =>
            {
                Directory.CreateDirectory(BoothLibraryDB.RootDir);
                EditorUtility.RevealInFinder(File.Exists(BoothLibraryDB.FilePath) ? BoothLibraryDB.FilePath : BoothLibraryDB.RootDir);
            });
            m.ShowAsContext();
        }

        static void AddBrowserItems(GenericMenu m, string prefix)
        {
            var current = BoothBrowser.Selected;
            bool custom = BoothBrowser.IsCustomSelected;
            foreach (var b in BoothBrowser.Installed())
            {
                var browser = b;
                m.AddItem(new GUIContent(prefix + b.label), !custom && current != null && current.id == b.id, () => BoothBrowser.Select(browser));
            }
            if (custom) m.AddItem(new GUIContent(prefix + current.label), true, () => { });
            m.AddSeparator(prefix);
            m.AddItem(new GUIContent(prefix + L.T("직접 고르기…")), false, () =>
            {
                var start = current != null ? Path.GetDirectoryName(current.path) : "";
                var path = EditorUtility.OpenFilePanel(L.T("브라우저 실행 파일"), start, Application.platform == RuntimePlatform.WindowsEditor ? "exe" : "");
                if (!string.IsNullOrEmpty(path)) BoothBrowser.SelectCustom(path.Replace('/', Path.DirectorySeparatorChar));
            });
        }

        void DrawSidebar()
        {
            var d = BoothLibraryDB.Data;
            var rect = EditorGUILayout.BeginVertical(GUILayout.Width(SideW), GUILayout.ExpandHeight(true));
            EditorGUI.DrawRect(rect, S.SideBg);
            _sideScroll = GUILayout.BeginScrollView(_sideScroll, GUIStyle.none, GUI.skin.verticalScrollbar);
            GUILayout.Space(6);
            SideItem(L.T("전체"), d.entries.Count, KAll);
            SideItem(L.T("프로젝트에 있음"), _localCount, KLocal);
            SideItem(L.T("폴더 미연결"), _ownedCount, KOwned);
            SideItem(L.T("버전 미등록"), _versionMissingCount, KVersionMissing);
            SideItem(L.T("업데이트 있음"), _updatesCount, KUpdates);
            foreach (var c in d.categories)
            {
                int n;
                _counts.TryGetValue(c, out n);
                SideItem(L.T(c), n, c);
            }
            if (_noneCount > 0) SideItem(L.T("분류 없음"), _noneCount, KNone);
            GUILayout.Space(8);
            var line = GUILayoutUtility.GetRect(0, 1, GUILayout.ExpandWidth(true));
            EditorGUI.DrawRect(new Rect(line.x + 10, line.y, line.width - 20, 1), S.Line);
            GUILayout.Space(8);
            SideItem(L.T("연결 안 된 폴더"), _rows.Count, KUnreg);
            GUILayout.EndScrollView();
            EditorGUILayout.EndVertical();
        }

        void SideItem(string label, int count, string key)
        {
            var r = GUILayoutUtility.GetRect(0, 24, GUILayout.ExpandWidth(true));
            var ev = Event.current;
            bool sel = _filter == key;
            if (sel) EditorGUI.DrawRect(r, S.Sel);
            else if (r.Contains(ev.mousePosition)) EditorGUI.DrawRect(r, S.Hover);
            GUI.Label(new Rect(r.x + 12, r.y, r.width - 50, r.height), label, S.sideItem);
            GUI.Label(new Rect(r.xMax - 40, r.y, 30, r.height), count.ToString(), S.sideCount);
            if (ev.type == EventType.MouseDown && ev.button == 0 && r.Contains(ev.mousePosition))
            {
                _filter = key;
                _dirty = true;
                _gridScroll = Vector2.zero;
                ev.Use();
                Repaint();
            }
        }

        void DrawGrid(bool hasDetail)
        {
            if (_viewMode == ViewMode.List) { DrawList(hasDetail); return; }
            float innerW = position.width - SideW - 14f;
            float viewH = position.height - ToolbarH - 32f - (hasDetail ? DetailH : 0f);
            float cardW = _viewMode == ViewMode.Icons ? _iconSize : _size, cardH = cardW + (_viewMode == ViewMode.Icons ? 28 : TextH);
            int cols = Mathf.Max(1, Mathf.FloorToInt((innerW - Pad * 2 + Gap) / (cardW + Gap)));
            int rows = Mathf.CeilToInt(_visible.Count / (float)cols);
            float totalH = Mathf.Max(10f, Pad * 2 + rows * (cardH + Gap) - Gap);

            if (_scrollToSelected && Event.current.type == EventType.Layout)
            {
                _scrollToSelected = false;
                int idx = _visible.FindIndex(x => x.id == _selectedId);
                if (idx >= 0)
                {
                    float y = Pad + (idx / cols) * (cardH + Gap);
                    if (y < _gridScroll.y || y + cardH > _gridScroll.y + viewH) _gridScroll.y = Mathf.Max(0, y - Pad);
                }
            }

            _gridScroll = GUILayout.BeginScrollView(_gridScroll);
            var area = GUILayoutUtility.GetRect(innerW, totalH, GUIStyle.none, GUILayout.Width(innerW), GUILayout.Height(totalH));

            if (_visible.Count == 0)
            {
                bool nothing = BoothLibraryDB.Data.entries.Count == 0;
                GUI.Label(new Rect(area.x, area.y + 40, innerW, 40), nothing ? L.T("폴더를 여기로 끌어다 놓기") : L.T("해당하는 항목 없음"), S.centerDim);
            }

            float top = _gridScroll.y - cardH, bottom = _gridScroll.y + viewH;
            for (int i = 0; i < _visible.Count; i++)
            {
                var r = new Rect(area.x + Pad + (i % cols) * (cardW + Gap), area.y + Pad + (i / cols) * (cardH + Gap), cardW, cardH);
                if (r.y < top || r.y > bottom) continue;
                DrawCard(r, _visible[i]);
            }
            GUILayout.EndScrollView();
        }

        void DrawCard(Rect r, BoothEntry e)
        {
            var ev = Event.current;
            var thumb = new Rect(r.x, r.y, r.width, r.width);
            var pill = new Rect(thumb.xMax - 50, thumb.yMax - 21, 45, 16);
            bool hasUrl = !string.IsNullOrEmpty(e.boothUrl);
            bool hover = r.Contains(ev.mousePosition);
            bool missing = e.folderGuids.Count > 0 && BoothLibraryDB.ExistingFolders(e).Count == 0;

            if (e.id == _selectedId) EditorGUI.DrawRect(S.Grow(r, 5), S.Sel);
            else if (hover) EditorGUI.DrawRect(S.Grow(r, 5), S.Hover);

            var tex = BoothLibraryDB.GetThumb(e);
            if (tex != null) GUI.DrawTexture(thumb, tex, ScaleMode.ScaleAndCrop);
            else
            {
                EditorGUI.DrawRect(thumb, S.Empty);
                float s = Mathf.Min(48f, thumb.width * 0.4f);
                GUI.DrawTexture(new Rect(thumb.center.x - s / 2, thumb.center.y - s / 2, s, s), S.FolderIcon, ScaleMode.ScaleToFit);
            }
            if (missing)
            {
                EditorGUI.DrawRect(thumb, new Color(0, 0, 0, 0.6f));
                GUI.Label(thumb, L.T("폴더 없음"), S.centerWhite);
            }
            if (hasUrl)
            {
                bool over = pill.Contains(ev.mousePosition);
                EditorGUI.DrawRect(pill, over ? new Color(0.94f, 0.33f, 0.31f, 1f) : new Color(0f, 0f, 0f, 0.72f));
                GUI.Label(pill, "BOOTH", S.pill);
                EditorGUIUtility.AddCursorRect(pill, MouseCursor.Link);
            }

            var nameContent = new GUIContent(e.name, e.name);
            float nameH = Mathf.Min(_viewMode == ViewMode.Icons ? 18f : 28f, S.cardName.CalcHeight(nameContent, r.width));
            GUI.Label(new Rect(r.x, thumb.yMax + 5, r.width, nameH), nameContent, _viewMode == ViewMode.Icons ? S.iconName : S.cardName);
            if (_viewMode != ViewMode.Icons) GUI.Label(new Rect(r.x, thumb.yMax + 6 + nameH, r.width, 14), e.shopName ?? "", S.cardSub);
            var status = BoothVersions.Get(e);
            var color = GUI.color;
            if (status.NeedsAttention) GUI.color = new Color(1f, 0.72f, 0.3f);
            else if (status.imported) GUI.color = new Color(0.65f, 0.89f, 0.73f);
            if (_viewMode != ViewMode.Icons) GUI.Label(new Rect(r.x, thumb.yMax + 50, r.width, 16), new GUIContent(status.text, status.text), S.sub);
            else GUI.Label(new Rect(r.x, thumb.yMax + 2, r.width, 24), new GUIContent("", e.name + "\n" + e.shopName + "\n" + status.text));
            GUI.color = color;

            if (ev.type != EventType.MouseDown || !hover) return;
            if (ev.button == 0)
            {
                if (hasUrl && pill.Contains(ev.mousePosition)) Application.OpenURL(e.boothUrl);
                else
                {
                    _selectedId = e.id;
                    if (ev.clickCount >= 2)
                    {
                        if (e.folderGuids.Count == 0 && hasUrl) Application.OpenURL(e.boothUrl);
                        else OpenFolder(e);
                    }
                    else Ping(e);
                }
                ev.Use();
                Repaint();
            }
            else if (ev.button == 1)
            {
                _selectedId = e.id;
                ShowCardMenu(e);
                ev.Use();
                Repaint();
            }
        }

        void DrawList(bool hasDetail)
        {
            float width = Mathf.Max(240, position.width - SideW - 18), rowH = 58;
            float viewH = position.height - ToolbarH - 32 - (hasDetail ? DetailH : 0);
            if (_scrollToSelected && Event.current.type == EventType.Layout)
            {
                _scrollToSelected = false; int index = _visible.FindIndex(e => e.id == _selectedId);
                if (index >= 0) _gridScroll.y = Mathf.Max(0, index * rowH - rowH);
            }
            _gridScroll = GUILayout.BeginScrollView(_gridScroll);
            var area = GUILayoutUtility.GetRect(width, Mathf.Max(12, _visible.Count * rowH + 12), GUILayout.Width(width));
            for (int i = 0; i < _visible.Count; i++)
            {
                var r = new Rect(area.x + 6, area.y + i * rowH + 4, width - 12, rowH - 3);
                if (r.y + rowH < _gridScroll.y || r.y > _gridScroll.y + viewH) continue;
                var entry = _visible[i]; var ev = Event.current; bool hover = r.Contains(ev.mousePosition);
                if (entry.id == _selectedId) EditorGUI.DrawRect(r, S.Sel); else if (hover) EditorGUI.DrawRect(r, S.Hover);
                else if (i % 2 == 0) EditorGUI.DrawRect(r, new Color(1, 1, 1, 0.025f));
                var thumb = new Rect(r.x + 5, r.y + 5, 44, 44); var image = BoothLibraryDB.GetThumb(entry);
                if (image != null) GUI.DrawTexture(thumb, image, ScaleMode.ScaleAndCrop); else GUI.DrawTexture(thumb, S.FolderIcon, ScaleMode.ScaleToFit);
                float titleW = Mathf.Max(90, r.width - (width > 520 ? 270 : 65));
                GUI.Label(new Rect(thumb.xMax + 10, r.y + 7, titleW, 18), new GUIContent(entry.name, entry.name), EditorStyles.boldLabel);
                GUI.Label(new Rect(thumb.xMax + 10, r.y + 29, titleW, 16), entry.shopName ?? "", S.sub);
                if (width > 520)
                {
                    var status = BoothVersions.Get(entry);
                    GUI.Label(new Rect(r.xMax - 192, r.y + 9, 182, 18), status.text, S.sub);
                    GUI.Label(new Rect(r.xMax - 192, r.y + 30, 182, 16), L.T(entry.category), S.sub);
                }
                if (ev.type == EventType.MouseDown && hover)
                {
                    _selectedId = entry.id;
                    if (ev.button == 1) ShowCardMenu(entry);
                    else if (ev.button == 0) { if (ev.clickCount >= 2) { if (BoothLibraryDB.ExistingFolders(entry).Count > 0) OpenFolder(entry); else if (!string.IsNullOrEmpty(entry.boothUrl)) Application.OpenURL(entry.boothUrl); } else Ping(entry); }
                    ev.Use(); Repaint();
                }
            }
            GUILayout.EndScrollView();
        }

        void DrawDetail(BoothEntry e)
        {
            var r = GUILayoutUtility.GetRect(0, DetailH, GUILayout.ExpandWidth(true), GUILayout.Height(DetailH));
            EditorGUI.DrawRect(r, S.BarBg);
            EditorGUI.DrawRect(new Rect(r.x, r.y, r.width, 1), S.Line);

            var t = new Rect(r.x + 12, r.y + 10, 64, 64);
            var tex = BoothLibraryDB.GetThumb(e);
            if (tex != null) GUI.DrawTexture(t, tex, ScaleMode.ScaleAndCrop);
            else EditorGUI.DrawRect(t, S.Empty);

            const float btnW = 132f;
            float x = t.xMax + 12;
            float w = Mathf.Max(40f, r.xMax - x - btnW - 24f);
            bool hasUrl = !string.IsNullOrEmpty(e.boothUrl);

            GUI.Label(new Rect(x, r.y + 9, w, 18), e.name, S.detailName);
            var parts = new[] { e.shopName, e.price, L.T(e.category) }.Where(p => !string.IsNullOrEmpty(p));
            GUI.Label(new Rect(x, r.y + 28, w, 15), string.Join("   ·   ", parts), S.sub);
            GUI.Label(new Rect(x, r.y + 46, w, 16), BoothVersions.Get(e).text, S.sub);

            if (hasUrl)
            {
                float lw = Mathf.Min(w, S.link.CalcSize(new GUIContent(e.boothUrl)).x + 2);
                var lr = new Rect(x, r.y + 65, lw, 15);
                EditorGUIUtility.AddCursorRect(lr, MouseCursor.Link);
                if (GUI.Button(lr, e.boothUrl, S.link)) Application.OpenURL(e.boothUrl);
            }

            var folders = BoothLibraryDB.ExistingFolders(e);
            var folderText = folders.Count == 0 ? "" : folders.Count == 1 ? folders[0] : folders[0] + "   " + L.F("외 {0}", folders.Count - 1);
            if (folderText.Length > 0)
            {
                float fw = Mathf.Min(w, S.subButton.CalcSize(new GUIContent(folderText)).x + 2);
                if (GUI.Button(new Rect(x, r.y + 84, fw, 15), folderText, S.subButton)) Ping(e);
            }

            float bx = r.xMax - btnW - 12;
            using (new EditorGUI.DisabledScope(!hasUrl))
            {
                if (GUI.Button(new Rect(bx, r.y + 14, btnW, 24), ActionIcon("다운로드·임포트", "Prefab Icon"))) BoothDownloadWindow.Open(e);
            }
            if (GUI.Button(new Rect(bx, r.y + 44, btnW, 24), ActionIcon("편집", "editicon.sml"))) BoothEntryEditWindow.OpenEdit(e);
            if (GUI.Button(new Rect(bx, r.y + 74, btnW, 24), ActionIcon(string.IsNullOrEmpty(e.installedVersion) ? "버전 등록…" : "버전·업데이트", "Refresh"))) BoothVersionWindow.Open(e);
        }

        void DrawUnregistered()
        {
            var d = BoothLibraryDB.Data;
            DrawPurchaseBar();
            _unregScroll = GUILayout.BeginScrollView(_unregScroll);
            GUILayout.Space(4);
            if (_rowsShown.Count == 0)
                GUILayout.Label(L.T("없음"), S.centerDim, GUILayout.Height(60));

            foreach (var row in _rowsShown)
            {
                var r = GUILayoutUtility.GetRect(0, row.Best != null ? 46 : 24, GUILayout.ExpandWidth(true));
                DrawRow(r, row, d);
            }

            if (d.ignoredFolders.Count > 0)
            {
                GUILayout.Space(10);
                using (new GUILayout.HorizontalScope())
                {
                    GUILayout.Space(12);
                    if (GUILayout.Button(L.F("제외한 폴더 {0}개 되돌리기", d.ignoredFolders.Count), EditorStyles.miniButton, GUILayout.Width(170)))
                    {
                        d.ignoredFolders.Clear();
                        BoothLibraryDB.Save();
                        GUIUtility.ExitGUI();
                    }
                }
            }
            GUILayout.Space(8);
            GUILayout.EndScrollView();
        }

        void DrawPurchaseBar()
        {
            var r = GUILayoutUtility.GetRect(0, 32, GUILayout.ExpandWidth(true), GUILayout.Height(32));
            EditorGUI.DrawRect(r, S.BarBg);
            EditorGUI.DrawRect(new Rect(r.x, r.yMax - 1, r.width, 1), S.Line);

            bool busy = BoothPurchases.Busy;
            int count = BoothPurchases.Items.Count;
            string text = !string.IsNullOrEmpty(BoothPurchases.Status) ? BoothPurchases.Status
                : count > 0 ? L.F("구매 목록 {0}개", count) + (BoothPurchases.FetchedAt.Length > 0 ? "   ·   " + BoothPurchases.FetchedAt : "") : "";
            bool failed = !busy && (BoothPurchases.Status ?? "").StartsWith(L.T("실패: "));

            float x = r.xMax - 12;
            if (busy)
            {
                x -= 60;
                if (GUI.Button(new Rect(x, r.y + 6, 60, 20), L.T("취소"))) BoothPurchases.Cancel();
            }
            else
            {
                var browser = BoothBrowser.Selected;
                var label = new GUIContent(browser != null ? browser.label : L.T("브라우저"));
                float bw = Mathf.Clamp(EditorStyles.popup.CalcSize(label).x + 6, 64, 120);
                x -= bw + 4;
                var popup = new Rect(x, r.y + 7, bw, 18);
                if (EditorGUI.DropdownButton(popup, label, FocusType.Passive, EditorStyles.popup))
                {
                    var m = new GenericMenu();
                    AddBrowserItems(m, "");
                    m.DropDown(popup);
                }
                if (_sureCount > 0)
                {
                    var sure = new GUIContent(L.F("일치하는 폴더 {0}개 연결", _sureCount));
                    float sureW = Mathf.Max(136, GUI.skin.button.CalcSize(sure).x + 8);
                    x -= sureW + 8;
                    if (GUI.Button(new Rect(x, r.y + 6, sureW, 20), sure)) LinkAllSure();
                }
            }
            GUI.Label(new Rect(r.x + 12, r.y, Mathf.Max(0, x - r.x - 20), r.height), text, failed ? S.error : S.sub);
        }

        void LinkAllSure()
        {
            var sure = _rows.Where(x => x.sure && x.Best != null).ToList();
            if (sure.Count == 0) return;
            if (!EditorUtility.DisplayDialog(L.T("구매 목록 연결"), L.F("폴더 {0}개를 구매 상품에 연결할까요?", sure.Count), L.T("연결"), L.T("취소"))) return;
            foreach (var s in sure) BoothMatcher.Link(s.folder, s.Best.item, false);
            BoothLibraryDB.Save();
            GUIUtility.ExitGUI();
        }

        void DrawRow(Rect r, BoothMatcher.Suggestion row, BoothLibraryFile d)
        {
            var ev = Event.current;
            var best = row.Best;
            bool has = best != null;
            if (r.Contains(ev.mousePosition)) EditorGUI.DrawRect(r, S.Hover);

            float btnW = has ? 196f : 122f;
            float nameW = has ? Mathf.Max(110f, (r.width - btnW - 34f) * 0.36f) : Mathf.Max(40f, r.width - btnW - 34f);
            GUI.DrawTexture(new Rect(r.x + 12, r.center.y - 8, 16, 16), S.FolderIcon, ScaleMode.ScaleToFit);
            var nameRect = new Rect(r.x + 34, r.y, nameW, r.height);
            GUI.Label(nameRect, row.folder.Substring("Assets/".Length), S.rowName);

            float by = r.center.y - 9;
            float bx = r.xMax - 12;
            bx -= 48;
            if (GUI.Button(new Rect(bx, by, 48, 18), L.T("제외"), EditorStyles.miniButton))
            {
                d.ignoredFolders.Add(AssetDatabase.AssetPathToGUID(row.folder));
                BoothLibraryDB.Save();
                GUIUtility.ExitGUI();
            }
            bx -= 52;
            if (GUI.Button(new Rect(bx, by, 48, 18), has ? L.T("직접") : L.T("등록"), EditorStyles.miniButton))
                RegisterFolders(new List<string> { row.folder });

            if (has)
            {
                bx -= 26;
                if (GUI.Button(new Rect(bx, by, 22, 18), "▾", EditorStyles.miniButton)) ShowCandidateMenu(row);
                bx -= 56;
                if (GUI.Button(new Rect(bx, by, 52, 18), L.T("연결"), EditorStyles.miniButton))
                {
                    BoothMatcher.Link(row.folder, best.item, true);
                    GUIUtility.ExitGUI();
                }

                var t = new Rect(nameRect.xMax + 8, r.y + 4, 38, 38);
                var tex = BoothPurchases.GetThumb(best.item.itemId);
                if (tex != null) GUI.DrawTexture(t, tex, ScaleMode.ScaleAndCrop);
                else EditorGUI.DrawRect(t, S.Empty);
                float tx = t.xMax + 8;
                float tw = Mathf.Max(0f, bx - 8 - tx);
                GUI.Label(new Rect(tx, r.y + 6, tw, 16), new GUIContent(best.item.name, best.item.name), S.rowName);
                var subText = best.item.shopName ?? "";
                if (row.sure) subText = L.T("확실   ·   ") + subText;
                GUI.Label(new Rect(tx, r.y + 24, tw, 14), subText, S.sub);
            }

            if (ev.type == EventType.MouseDown && ev.button == 0 && nameRect.Contains(ev.mousePosition))
            {
                var obj = AssetDatabase.LoadAssetAtPath<DefaultAsset>(row.folder);
                if (obj != null) EditorGUIUtility.PingObject(obj);
                ev.Use();
            }
        }

        void ShowCandidateMenu(BoothMatcher.Suggestion row)
        {
            var m = new GenericMenu();
            foreach (var c in row.candidates.Take(8))
            {
                var item = c.item;
                var label = ((item.name ?? "") + "   —   " + (item.shopName ?? "")).Replace("/", "\u2215");
                m.AddItem(new GUIContent(label), false, () => BoothMatcher.Link(row.folder, item, true));
            }
            m.AddSeparator("");
            m.AddItem(new GUIContent(L.T("구매 목록에서 찾기…")), false, () => BoothPurchasePicker.Open(item => BoothMatcher.Link(row.folder, item, true)));
            m.ShowAsContext();
        }

        // ---------- 동작 ----------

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
                RegisterFolders(folders);
            }
            ev.Use();
        }

        static void Ping(BoothEntry e)
        {
            var path = BoothLibraryDB.ExistingFolders(e).FirstOrDefault();
            if (path == null) return;
            var obj = AssetDatabase.LoadAssetAtPath<DefaultAsset>(path);
            if (obj == null) return;
            Selection.activeObject = obj;
            EditorGUIUtility.PingObject(obj);
        }

        static void OpenFolder(BoothEntry e)
        {
            var path = BoothLibraryDB.ExistingFolders(e).FirstOrDefault();
            if (path == null) return;
            var obj = AssetDatabase.LoadAssetAtPath<DefaultAsset>(path);
            if (obj == null) return;
            EditorUtility.FocusProjectWindow();
            Selection.activeObject = obj;
            AssetDatabase.OpenAsset(obj);
        }

        void ShowCardMenu(BoothEntry e)
        {
            var d = BoothLibraryDB.Data;
            var m = new GenericMenu();
            m.AddItem(new GUIContent(L.T("폴더 보기")), false, () => Ping(e));
            if (!string.IsNullOrEmpty(e.boothUrl))
            {
                m.AddItem(new GUIContent(L.T("Booth 페이지 열기")), false, () => Application.OpenURL(e.boothUrl));
                m.AddItem(new GUIContent(L.T("주소 복사")), false, () => EditorGUIUtility.systemCopyBuffer = e.boothUrl);
            }
            m.AddSeparator("");
            foreach (var c in d.categories)
            {
                var cat = c;
                m.AddItem(new GUIContent(L.T("분류/") + L.T(cat)), e.category == cat, () =>
                {
                    e.category = cat;
                    e.categoryOverride = true;
                    BoothLibraryDB.Save();
                });
            }
            m.AddItem(new GUIContent(L.T("편집…")), false, () => BoothEntryEditWindow.OpenEdit(e));
            m.AddItem(new GUIContent(L.T("다운로드·임포트")), false, () => BoothDownloadWindow.Open(e));
            m.AddItem(new GUIContent(L.T("버전·업데이트")), false, () => BoothVersionWindow.Open(e));
            if (string.IsNullOrEmpty(e.installedVersion)) m.AddItem(new GUIContent(L.T("버전 등록…")), false, () => BoothVersionWindow.Open(e));
            m.AddSeparator("");
            m.AddItem(new GUIContent(L.T("목록에서 빼기")), false, () =>
            {
                if (BoothEntryEditWindow.ConfirmRemove(e)) BoothLibraryDB.Remove(e);
            });
            m.ShowAsContext();
        }
    }

    /// <summary>분류 이름·순서를 고치는 작은 창.</summary>
    public class BoothCategoryWindow : EditorWindow
    {
        ReorderableList _list;
        Vector2 _scroll;

        public static void Open()
        {
            var w = GetWindow<BoothCategoryWindow>(true, L.T("분류 관리"));
            w.minSize = new Vector2(260, 320);
            w.ShowUtility();
        }

        void OnEnable()
        {
            BoothLibraryDB.Changed += Repaint;
        }

        void OnDisable()
        {
            BoothLibraryDB.Changed -= Repaint;
        }

        void Build()
        {
            var cats = BoothLibraryDB.Data.categories;
            _list = new ReorderableList(cats, typeof(string), true, false, true, true);
            _list.drawElementCallback = (rect, index, active, focused) =>
            {
                if (index < 0 || index >= cats.Count) return;
                rect.y += 2;
                rect.height = EditorGUIUtility.singleLineHeight;
                var old = cats[index];
                var display = L.T(old);
                var now = EditorGUI.DelayedTextField(rect, display);
                if (now != display) BoothLibraryDB.RenameCategory(old, now);
            };
            _list.onAddCallback = l =>
            {
                var name = L.T("새 분류");
                int n = 2;
                while (cats.Contains(name)) name = L.T("새 분류") + " " + n++;
                BoothLibraryDB.AddCategory(name);
            };
            _list.onRemoveCallback = l =>
            {
                if (l.index < 0 || l.index >= cats.Count) return;
                BoothLibraryDB.RemoveCategory(cats[l.index]);
            };
            _list.onReorderCallback = l => BoothLibraryDB.Save();
        }

        void OnGUI()
        {
            if (_list == null || _list.list != BoothLibraryDB.Data.categories) Build();
            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            GUILayout.Space(6);
            _list.DoLayoutList();
            EditorGUILayout.EndScrollView();
        }
    }
}
