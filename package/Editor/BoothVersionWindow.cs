using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace Uragirimono.BoothLibrary
{
    public class BoothVersionWindow : EditorWindow
    {
        [SerializeField] string entryId, installed, package, comparisonFamily;
        [SerializeField] Vector2 scroll;

        void OnEnable()
        {
            BoothPurchases.Changed += Repaint;
            BoothLibraryDB.Changed += Repaint;
        }
        void OnDisable()
        {
            BoothPurchases.Changed -= Repaint;
            BoothLibraryDB.Changed -= Repaint;
        }

        public static void Open(BoothEntry entry)
        {
            BoothLocalVersions.Scan(entry, false, true, true);
            var window = GetWindow<BoothVersionWindow>(true, L.T("버전·업데이트"));
            window.entryId = entry.id;
            window.installed = !string.IsNullOrEmpty(entry.installedVersion) ? entry.installedVersion : !entry.localVersionConflict ? entry.detectedVersion ?? "" : "";
            window.package = entry.installedPackage ?? "";
            window.comparisonFamily = !string.IsNullOrEmpty(entry.installedFamily) ? entry.installedFamily : entry.detectedFamily ?? "";
            window.minSize = new Vector2(510, 420);
            window.Show();
        }

        void OnGUI()
        {
            S.Ensure();
            titleContent = new GUIContent(L.T("버전·업데이트"));
            var entry = BoothLibraryDB.FindById(entryId);
            if (entry == null) return;
            var status = BoothVersions.Get(entry);
            var item = BoothVersions.Purchase(entry);
            scroll = EditorGUILayout.BeginScrollView(scroll);
            GUILayout.Space(12);
            GUILayout.Label(entry.name ?? "", EditorStyles.boldLabel);
            var state = status.imported ? L.T("임포트됨") : status.missing ? L.T("폴더 없음") : L.T("폴더 미연결");
            if (state != status.text) GUILayout.Label(state, EditorStyles.miniLabel);
            EditorGUILayout.HelpBox(status.text ?? "", status.NeedsAttention ? MessageType.Warning : MessageType.Info);
            if (status.newerVersion)
            {
                if (GUILayout.Button(L.T("업데이트 파일 보기"))) BoothDownloadWindow.Open(entry);
            }
            GUILayout.Space(8);
            installed = EditorGUILayout.TextField(L.T("설치 버전"), installed ?? "");
            var enteredPackage = EditorGUILayout.TextField(L.T("설치한 파일"), package ?? "");
            if (enteredPackage != package)
            {
                package = enteredPackage;
                if (!string.IsNullOrWhiteSpace(package)) comparisonFamily = BoothVersions.PackageFamily(package);
            }
            if (item != null && item.files != null && item.files.Count > 0)
            {
                var options = item.files.Where(f => Regex.IsMatch(f, @"\.(zip|unitypackage|rar|7z)$", RegexOptions.IgnoreCase) && BoothVersions.VersionOf(f).Length > 0).GroupBy(BoothVersions.PackageFamily)
                    .Select(g => g.Aggregate((a, b) => BoothVersions.Compare(BoothVersions.VersionOf(a), BoothVersions.VersionOf(b)) >= 0 ? a : b)).ToList();
                var families = options.Select(BoothVersions.PackageFamily).ToList();
                var labels = new[] { L.T("선택…") }.Concat(options).ToArray();
                int previous = families.IndexOf(comparisonFamily) + 1;
                int choice = EditorGUILayout.Popup(L.T("내가 쓰는 파일"), previous, labels);
                if (choice != previous) comparisonFamily = choice > 0 ? families[choice - 1] : "";
            }
            if (!string.IsNullOrEmpty(entry.importedAt))
                EditorGUILayout.LabelField(L.T("마지막 임포트"), DateText(entry.importedAt));
            using (new GUILayout.HorizontalScope())
            {
                string normalized;
                bool valid = BoothVersions.TryNormalize(installed, out normalized);
                using (new EditorGUI.DisabledScope(!valid))
                    if (GUILayout.Button(L.T(string.IsNullOrEmpty(entry.installedVersion) ? "등록" : "저장")))
                    {
                        Commit(entry, normalized);
                        GUIUtility.ExitGUI();
                    }
                if (GUILayout.Button(L.T("패키지 임포트…")))
                {
                    string file = EditorUtility.OpenFilePanel(L.T("패키지 임포트…"), "", "unitypackage");
                    if (!string.IsNullOrEmpty(file)) AssetDatabase.ImportPackage(file, true);
                }
            }
            if (entry.installedPackages != null && entry.installedPackages.Count > 1)
                foreach (var record in entry.installedPackages)
                    GUILayout.Label((string.IsNullOrEmpty(record.package) ? record.comparisonFamily : record.package) + "  ·  " + record.version, EditorStyles.wordWrappedMiniLabel);
            GUILayout.Space(10);
            using (new GUILayout.HorizontalScope())
            {
                GUILayout.Label(L.T("폴더에서 찾은 버전"), EditorStyles.boldLabel);
                if (GUILayout.Button(L.T("폴더에서 다시 찾기"), EditorStyles.miniButton))
                {
                    BoothLocalVersions.Scan(entry, true, true, true);
                    if (string.IsNullOrEmpty(entry.installedVersion) && !entry.localVersionConflict) installed = entry.detectedVersion ?? "";
                    if (string.IsNullOrEmpty(comparisonFamily)) comparisonFamily = entry.detectedFamily ?? "";
                }
            }
            if (entry.localVersionConflict) EditorGUILayout.HelpBox(L.T("폴더 안의 버전이 서로 다릅니다."), MessageType.Warning);
            if (entry.versionEvidence == null || entry.versionEvidence.Count == 0) GUILayout.Label(L.T("폴더에서 찾은 버전 없음"), EditorStyles.wordWrappedMiniLabel);
            else foreach (var evidence in entry.versionEvidence.Take(12))
                {
                    using (new GUILayout.HorizontalScope())
                    {
                        if (GUILayout.Button("v" + evidence.version, GUILayout.Width(100))) installed = evidence.version;
                        var source = evidence.path + (evidence.line > 0 ? ":" + evidence.line : "");
                        if (GUILayout.Button(new GUIContent(source, source + "\n" + evidence.excerpt), EditorStyles.miniLabel))
                        {
                            var asset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(evidence.path);
                            if (asset != null) EditorGUIUtility.PingObject(asset);
                        }
                    }
                    if (evidence.confidence < 0.8f) GUILayout.Label(L.T("이름에서 추정"), EditorStyles.wordWrappedMiniLabel);
                    GUILayout.Label(evidence.excerpt ?? "", EditorStyles.wordWrappedMiniLabel);
                }
            if (item != null)
            {
                GUILayout.Space(12);
                if (!string.IsNullOrEmpty(item.lastCheckedAt)) EditorGUILayout.LabelField(L.T("마지막 확인"), DateText(item.lastCheckedAt));
                if (!string.IsNullOrEmpty(item.lastFilesChangedAt)) EditorGUILayout.LabelField(L.T("변경 감지일"), DateText(item.lastFilesChangedAt));
                GUILayout.Label(new GUIContent(L.T("판매 파일"), L.T("이름이 같고 내용만 바뀐 파일은 알아채지 못합니다.")), EditorStyles.boldLabel);
                foreach (var file in item.files ?? (System.Collections.Generic.IEnumerable<string>)Enumerable.Empty<string>()) EditorGUILayout.SelectableLabel(file, EditorStyles.wordWrappedLabel, GUILayout.MinHeight(18), GUILayout.MaxHeight(40));
                if (status.filesChanged && item.previousFiles != null && item.previousFiles.Count > 0)
                {
                    GUILayout.Space(8);
                    GUILayout.Label(L.T("변경 전 파일"), EditorStyles.boldLabel);
                    foreach (var file in item.previousFiles) GUILayout.Label(file, EditorStyles.wordWrappedMiniLabel);
                }
                if (status.filesChanged && GUILayout.Button(L.T("확인했음"))) BoothVersions.Acknowledge(entry);
            }
            GUILayout.Space(12);
            using (new GUILayout.HorizontalScope())
            {
                if (GUILayout.Button(L.T("다운로드·임포트"))) BoothDownloadWindow.Open(entry);
                if (GUILayout.Button(L.T("구매 목록 불러오기"))) BoothPurchases.Sync();
                if (GUILayout.Button(L.T("Booth 페이지")) && !string.IsNullOrEmpty(entry.boothUrl)) Application.OpenURL(entry.boothUrl);
            }
            GUILayout.Space(10);
            EditorGUILayout.EndScrollView();
        }

        // 등록이 끝났다는 것을 창을 닫고 라이브러리 창에 알림을 띄워서 보여 준다.
        void Commit(BoothEntry entry, string version)
        {
            BoothVersions.RecordManual(entry, version, (package ?? "").Trim(), comparisonFamily ?? "");
            BoothLibraryDB.Save();
            var note = new GUIContent(L.F("v{0} 등록됨", version));
            var library = Resources.FindObjectsOfTypeAll<BoothLibraryWindow>().FirstOrDefault();
            if (library == null) { ShowNotification(note, 2); return; }
            library.ShowNotification(note, 2);
            library.Repaint();
            Close();
        }

        static string DateText(string value)
        {
            DateTime date;
            return DateTime.TryParse(value, null, System.Globalization.DateTimeStyles.RoundtripKind, out date) ? date.ToLocalTime().ToString("yyyy-MM-dd HH:mm") : value;
        }
    }
}
