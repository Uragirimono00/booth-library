using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;

namespace Uragirimono.BoothLibrary
{
    public class BoothDownloadWindow : EditorWindow
    {
        [SerializeField] string entryId, archivePath, error;
        [SerializeField] BoothCachedDownload cached;
        [SerializeField] int depth;
        Vector2 scroll;
        List<BoothArchiveOption> options;
        bool extracting, loadingArchive;
        string headerAttempt;
        CancellationTokenSource cancellation;
        void OnEnable()
        {
            BoothDownloads.Changed += Repaint; BoothPurchases.Changed += Repaint;
            EditorApplication.delayCall += () => { if (this == null) return; EnsureHeader(); if (cached != null && !string.IsNullOrEmpty(archivePath)) SetArchive(archivePath); };
        }
        void OnDisable() { BoothDownloads.Changed -= Repaint; BoothPurchases.Changed -= Repaint; if (cancellation != null) cancellation.Cancel(); }
        public static void Open(BoothEntry entry)
        {
            var w = GetWindow<BoothDownloadWindow>(true, L.T("다운로드·임포트"));
            w.entryId = entry.id; w.headerAttempt = null; w.cached = null; w.options = null; w.archivePath = null; w.error = null;
            w.minSize = new Vector2(600, 400); w.EnsureHeader(); w.Show();
        }
        public static void ShowCached(string id, BoothCachedDownload source) { ShowCached(id, source, true); }
        public static void ShowCached(string id, BoothCachedDownload source, bool activate)
        {
            var w = activate ? GetWindow<BoothDownloadWindow>(true, L.T("다운로드·임포트"))
                : Resources.FindObjectsOfTypeAll<BoothDownloadWindow>().FirstOrDefault(window => window.entryId == id);
            if (w == null) return;
            w.entryId = id; w.headerAttempt = null; w.cached = source; w.depth = 0; w.SetArchive(source.path);
            w.minSize = new Vector2(600, 400); w.EnsureHeader();
            if (activate) w.Show(); else w.Repaint();
        }
        void SetArchive(string path) { BoothPurchases.OnEditorContext(() => ReadArchive(path)); }
        async void ReadArchive(string path)
        {
            archivePath = path; error = null; options = null; loadingArchive = true;
            try
            {
                if (!BoothDownloads.InsideCache(path)) throw new IOException(L.T("다운로드한 파일을 찾지 못했습니다."));
                var list = await Task.Run(() => { if (BoothDownloads.IsArchive(path)) return BoothDownloads.ListArchive(path); BoothDownloads.ValidateContainer(path); return null; });
                if (this != null && archivePath == path) options = list;
            }
            catch (Exception ex) { if (this != null && archivePath == path) error = ex.Message; }
            finally { if (this != null && archivePath == path) { loadingArchive = false; Repaint(); } }
        }
        void EnsureHeader()
        {
            var entry = BoothLibraryDB.FindById(entryId); if (entry == null) return;
            var item = BoothVersions.Purchase(entry);
            string id; if (!BoothFetcher.TryGetItemId(entry.boothUrl, out id) || headerAttempt == id) return;
            bool hasImage = BoothLibraryDB.GetThumb(entry) != null || (item != null && BoothPurchases.GetThumb(item.itemId) != null);
            if (hasImage && (!string.IsNullOrWhiteSpace(entry.shopName) || (item != null && !string.IsNullOrWhiteSpace(item.shopName)))) return;
            headerAttempt = id;
            BoothFetcher.Fetch(id, result =>
            {
                if (!result.ok) return;
                var current = BoothLibraryDB.FindById(entryId);
                string currentId;
                if (current == null || !BoothFetcher.TryGetItemId(current.boothUrl, out currentId) || currentId != id) return;
                if (string.IsNullOrWhiteSpace(current.shopName)) current.shopName = result.shopName;
                if (string.IsNullOrWhiteSpace(current.shopUrl)) current.shopUrl = result.shopUrl;
                BoothLibraryDB.Upsert(current, BoothLibraryDB.GetThumb(current) == null ? result.image : null);
                if (this != null) Repaint();
            });
        }
        void DrawHeader(BoothEntry entry, BoothPurchases.Item item)
        {
            var rect = GUILayoutUtility.GetRect(0, 114, GUILayout.ExpandWidth(true));
            GUI.Box(rect, GUIContent.none, EditorStyles.helpBox);
            var thumb = new Rect(rect.x + 10, rect.y + 10, 92, 92);
            var image = BoothLibraryDB.GetThumb(entry) ?? (item != null ? BoothPurchases.GetThumb(item.itemId) : null);
            if (image != null) GUI.DrawTexture(thumb, image, ScaleMode.ScaleAndCrop);
            else
            {
                GUI.Box(thumb, EditorGUIUtility.IconContent("Texture Icon"));
                GUI.Label(new Rect(thumb.x, thumb.yMax - 20, thumb.width, 20), L.T("썸네일 없음"), EditorStyles.centeredGreyMiniLabel);
            }
            float x = thumb.xMax + 12, width = Mathf.Max(50, rect.xMax - x - 12);
            var titleStyle = new GUIStyle(EditorStyles.boldLabel) { wordWrap = true };
            GUI.Label(new Rect(x, rect.y + 12, width, 42), entry.name ?? item?.name ?? "", titleStyle);
            string creator = !string.IsNullOrWhiteSpace(entry.shopName) ? entry.shopName : item?.shopName;
            string shopUrl = !string.IsNullOrWhiteSpace(entry.shopUrl) ? entry.shopUrl : item?.shopUrl;
            string creatorText = string.IsNullOrWhiteSpace(creator) ? L.T("제작자 정보 없음") : L.F("제작자·상점: {0}", creator);
            var creatorRect = new Rect(x, rect.y + 58, width, 20);
            if (!string.IsNullOrEmpty(shopUrl)) { if (GUI.Button(creatorRect, creatorText, EditorStyles.linkLabel)) Application.OpenURL(shopUrl); }
            else GUI.Label(creatorRect, creatorText, EditorStyles.miniLabel);
            if (GUI.Button(new Rect(x, rect.y + 82, 120, 22), L.T("Booth 페이지")) && !string.IsNullOrEmpty(entry.boothUrl)) Application.OpenURL(entry.boothUrl);
            GUILayout.Space(8);
        }
        void OnGUI()
        {
            titleContent = new GUIContent(L.T("다운로드·임포트"));
            var entry = BoothLibraryDB.FindById(entryId);
            if (entry == null) return;
            var item = BoothVersions.Purchase(entry);
            DrawHeader(entry, item);
            scroll = EditorGUILayout.BeginScrollView(scroll);
            if (!string.IsNullOrEmpty(error)) EditorGUILayout.HelpBox(error, MessageType.Error);
            if (BoothDownloads.Busy)
            {
                GUILayout.Label(BoothDownloads.Status, EditorStyles.wordWrappedLabel);
                var rect = GUILayoutUtility.GetRect(1, 20, GUILayout.ExpandWidth(true)); EditorGUI.ProgressBar(rect, BoothDownloads.Progress, "");
                if (GUILayout.Button(L.T("취소"))) BoothDownloads.Cancel();
            }
            else if (!string.IsNullOrEmpty(BoothDownloads.Status)) GUILayout.Label(BoothDownloads.Status, EditorStyles.wordWrappedMiniLabel);
            using (new EditorGUI.DisabledScope(extracting || loadingArchive || BoothDownloads.Busy || BoothPurchases.Busy))
            {
                if (cached != null && error == null)
                {
                    GUILayout.Space(10); GUILayout.Label(cached.filename, EditorStyles.boldLabel);
                    if (options == null)
                    {
                        if (GUILayout.Button(L.T("패키지 임포트…"))) TryImport(archivePath);
                    }
                    else
                    {
                        GUILayout.Label(L.T("압축 파일 안에서 임포트할 패키지를 선택하세요."), EditorStyles.wordWrappedLabel);
                        if (options.Count == 0) EditorGUILayout.HelpBox(L.T("압축 파일 안에 Unity 패키지가 없습니다. 다운로드 폴더에서 파일을 확인하세요."), MessageType.Info);
                        foreach (var option in options)
                            using (new GUILayout.HorizontalScope(EditorStyles.helpBox))
                            {
                                GUILayout.Label(option.entry, EditorStyles.wordWrappedLabel);
                                GUILayout.Label(EditorUtility.FormatBytes(option.bytes), GUILayout.Width(72));
                                using (new EditorGUI.DisabledScope(option.nestedZip && depth >= 3))
                                    if (GUILayout.Button(L.T(option.nestedZip ? "압축 열기" : "임포트"), GUILayout.Width(90))) Extract(option);
                            }
                    }
                    if (GUILayout.Button(L.T("다운로드 폴더 열기"))) EditorUtility.RevealInFinder(archivePath);
                    GUILayout.Space(12);
                }
                GUILayout.Label(L.T("판매 파일"), EditorStyles.boldLabel);
                if (item == null || item.downloads == null || item.downloads.Count == 0)
                {
                    GUILayout.Label(L.T("판매 파일 목록을 먼저 불러오세요."), EditorStyles.wordWrappedLabel);
                    if (GUILayout.Button(L.T("구매 목록 불러오기"))) BoothPurchases.Sync();
                }
                else foreach (var file in item.downloads.OrderBy(f => BoothVersions.PackageFamily(f.name)).ThenByDescending(f => BoothVersions.VersionOf(f.name), Comparer<string>.Create(BoothVersions.Compare)))
                    using (new GUILayout.HorizontalScope(EditorStyles.helpBox))
                    {
                        GUILayout.Label(file.name ?? "", EditorStyles.wordWrappedLabel);
                        bool supported = BoothDownloads.Supported(file.name);
                        if (GUILayout.Button(L.T(supported ? "다운로드·임포트" : "Booth 페이지"), GUILayout.Width(145)))
                        { if (supported) BoothDownloads.Start(entry, file); else Application.OpenURL(item.Url); }
                    }
                if (item != null)
                {
                    var downloads = BoothDownloads.Cached(item.itemId);
                    if (downloads.Count > 0) GUILayout.Label(L.T("다운로드한 파일"), EditorStyles.boldLabel);
                    foreach (var download in downloads)
                        if (GUILayout.Button(download.filename + "  ·  " + (download.downloadedAt ?? "").Substring(0, Math.Min(10, (download.downloadedAt ?? "").Length))))
                        { cached = download; depth = 0; SetArchive(download.path); }
                }
            }
            if (loadingArchive) GUILayout.Label(L.T("압축 파일 목록 읽는 중…"));
            if (extracting) GUILayout.Label(L.T("패키지 압축 푸는 중…"));
            GUILayout.Space(10); EditorGUILayout.EndScrollView();
        }
        void TryImport(string path)
        {
            try { BoothDownloads.Import(entryId, cached, path); }
            catch (Exception ex) { error = ex.Message; }
        }
        void Extract(BoothArchiveOption option) { BoothPurchases.OnEditorContext(() => ExtractCore(option)); }
        async void ExtractCore(BoothArchiveOption option)
        {
            extracting = true; cancellation = new CancellationTokenSource();
            try
            {
                string path = await BoothDownloads.Extract(archivePath, option.entry, cancellation.Token);
                if (this == null || cancellation.IsCancellationRequested) return;
                if (option.nestedZip) { depth++; SetArchive(path); } else TryImport(path);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { error = ex.Message; }
            finally { extracting = false; cancellation.Dispose(); cancellation = null; if (this != null) Repaint(); }
        }
    }
}
