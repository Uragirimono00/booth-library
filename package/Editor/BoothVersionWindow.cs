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
            BoothLocalVersions.Scan(entry);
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
            GUILayout.Label(status.imported ? L.T("임포트됨") : status.missing ? L.T("폴더 없음") : L.T("임포트 미확인"), EditorStyles.miniLabel);
            EditorGUILayout.HelpBox(status.text ?? "", status.NeedsAttention ? MessageType.Warning : MessageType.Info);
            if (status.newerVersion)
            {
                GUILayout.Label(L.T("구버전으로 등록되어 있습니다. 업데이트할지는 직접 선택할 수 있습니다."), EditorStyles.wordWrappedMiniLabel);
                if (GUILayout.Button(L.T("업데이트 파일 보기"))) BoothDownloadWindow.Open(entry);
            }
            GUILayout.Space(8);
            installed = EditorGUILayout.TextField(L.T("설치 버전"), installed ?? "");
            var enteredPackage = EditorGUILayout.TextField(L.T("설치 패키지"), package ?? "");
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
                var labels = new[] { L.T("비교 대상 선택…") }.Concat(options).ToArray();
                int previous = families.IndexOf(comparisonFamily) + 1;
                int choice = EditorGUILayout.Popup(L.T("비교할 판매 파일"), previous, labels);
                if (choice != previous) comparisonFamily = choice > 0 ? families[choice - 1] : "";
            }
            if (!string.IsNullOrEmpty(entry.importedAt))
                EditorGUILayout.LabelField(L.T("마지막 임포트"), DateText(entry.importedAt));
            GUILayout.Label(L.T("폴더에서 찾은 근거를 확인한 뒤 버전을 등록하세요. 비교 대상 선택은 설치 버전을 바꾸지 않습니다."), EditorStyles.wordWrappedMiniLabel);
            using (new GUILayout.HorizontalScope())
            {
                string normalized;
                bool valid = BoothVersions.TryNormalize(installed, out normalized);
                using (new EditorGUI.DisabledScope(!valid))
                    if (GUILayout.Button(L.T(string.IsNullOrEmpty(entry.installedVersion) ? "버전 등록하기" : "버전 기록 수정")))
                    {
                        BoothVersions.RecordManual(entry, normalized, (package ?? "").Trim(), comparisonFamily ?? "");
                        BoothLibraryDB.Save();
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
                    BoothLocalVersions.Scan(entry, true);
                    if (string.IsNullOrEmpty(entry.installedVersion) && !entry.localVersionConflict) installed = entry.detectedVersion ?? "";
                    if (string.IsNullOrEmpty(comparisonFamily)) comparisonFamily = entry.detectedFamily ?? "";
                }
            }
            if (entry.localVersionConflict) EditorGUILayout.HelpBox(L.T("서로 다른 버전 정보가 있습니다. 근거를 보고 설치 버전을 선택하세요."), MessageType.Warning);
            if (entry.versionEvidence == null || entry.versionEvidence.Count == 0) GUILayout.Label(L.T("폴더에서 버전 정보를 찾지 못했습니다. 직접 입력할 수 있습니다."), EditorStyles.wordWrappedMiniLabel);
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
                    if (evidence.confidence < 0.8f) GUILayout.Label(L.T("이름에서 찾은 버전 후보입니다. 등록 전에 확인하세요."), EditorStyles.wordWrappedMiniLabel);
                    GUILayout.Label(evidence.excerpt ?? "", EditorStyles.wordWrappedMiniLabel);
                }
            if (item != null)
            {
                GUILayout.Space(12);
                if (!string.IsNullOrEmpty(item.lastCheckedAt)) EditorGUILayout.LabelField(L.T("마지막 확인"), DateText(item.lastCheckedAt));
                if (!string.IsNullOrEmpty(item.lastFilesChangedAt)) EditorGUILayout.LabelField(L.T("변경 확인 시각"), DateText(item.lastFilesChangedAt));
                GUILayout.Label(L.T("판매 파일"), EditorStyles.boldLabel);
                foreach (var file in item.files ?? (System.Collections.Generic.IEnumerable<string>)Enumerable.Empty<string>()) EditorGUILayout.SelectableLabel(file, EditorStyles.wordWrappedLabel, GUILayout.MinHeight(18), GUILayout.MaxHeight(40));
                if (status.filesChanged && item.previousFiles != null && item.previousFiles.Count > 0)
                {
                    GUILayout.Space(8);
                    GUILayout.Label(L.T("변경 전 파일"), EditorStyles.boldLabel);
                    foreach (var file in item.previousFiles) GUILayout.Label(file, EditorStyles.wordWrappedMiniLabel);
                }
                if (status.filesChanged && GUILayout.Button(L.T("변경 확인"))) BoothVersions.Acknowledge(entry);
            }
            GUILayout.Space(12);
            EditorGUILayout.HelpBox(L.T("파일명·파일 ID 변경을 비교합니다. 같은 이름·ID로 내용만 교체된 파일은 감지하지 못할 수 있습니다."), MessageType.None);
            using (new GUILayout.HorizontalScope())
            {
                if (GUILayout.Button(L.T("다운로드·임포트"))) BoothDownloadWindow.Open(entry);
                if (GUILayout.Button(L.T("구매 목록 불러오기"))) BoothPurchases.Sync();
                if (GUILayout.Button(L.T("Booth 페이지")) && !string.IsNullOrEmpty(entry.boothUrl)) Application.OpenURL(entry.boothUrl);
            }
            GUILayout.Space(10);
            EditorGUILayout.EndScrollView();
        }

        static string DateText(string value)
        {
            DateTime date;
            return DateTime.TryParse(value, null, System.Globalization.DateTimeStyles.RoundtripKind, out date) ? date.ToLocalTime().ToString("yyyy-MM-dd HH:mm") : value;
        }
    }
}
