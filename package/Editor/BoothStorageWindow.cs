using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;

namespace Uragirimono.BoothLibrary
{
    public class BoothStorageWindow : EditorWindow
    {
        string usage = "", saved = "";
        public static void Open() { var w = GetWindow<BoothStorageWindow>(true, L.T("저장 공간")); w.minSize = new Vector2(580, 340); w.RefreshUsage(); w.Show(); }
        void RefreshUsage() { BoothPurchases.OnEditorContext(Measure); }
        async void Measure()
        {
            string root = BoothBrowser.UserDir;
            try
            {
                long bytes = await Task.Run(() => Directory.Exists(root) ? Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Where(p => !p.Contains("BrowserProfile")).Sum(p => { try { return new FileInfo(p).Length; } catch (IOException) { return 0L; } }) : 0);
                usage = EditorUtility.FormatBytes(bytes); if (this != null) Repaint();
            }
            catch (IOException) { }
        }
        static void Location(string label, string path)
        {
            GUILayout.Label(label, EditorStyles.boldLabel);
            using (new GUILayout.HorizontalScope())
            {
                EditorGUILayout.SelectableLabel(path, EditorStyles.wordWrappedMiniLabel, GUILayout.Height(32));
                if (GUILayout.Button(new GUIContent(EditorGUIUtility.IconContent("Folder Icon").image, L.T("폴더 열기")), GUILayout.Width(30))) { Directory.CreateDirectory(path); EditorUtility.RevealInFinder(path); }
            }
        }
        void OnGUI()
        {
            GUILayout.Space(12);
            Location(L.T("컴퓨터에서 공유"), BoothBrowser.UserDir);
            GUILayout.Label(L.T("구매 목록 · 상품 썸네일 · 다운로드 파일 · 압축 엔진"), EditorStyles.wordWrappedLabel);
            EditorGUILayout.LabelField(L.T("공유 파일 사용량"), usage);
            GUILayout.Space(14);
            Location(L.T("이 프로젝트의 기록"), BoothLibraryDB.RootDir);
            GUILayout.Label(L.T("분류 · 폴더 연결 · 설치 버전 · 사용자 지정 썸네일"), EditorStyles.wordWrappedLabel);
            GUILayout.Space(14);
            EditorGUILayout.HelpBox(L.T("Unity에 임포트한 에셋과 Library는 프로젝트별로 보관됩니다."), MessageType.None);
            using (new GUILayout.HorizontalScope())
            {
                if (GUILayout.Button(L.T("중복 썸네일 정리")))
                {
                    long bytes = BoothLibraryDB.RemoveDuplicateThumbnails(); saved = L.F("{0} 절약", EditorUtility.FormatBytes(bytes)); RefreshUsage();
                }
                if (GUILayout.Button(L.T("새로고침"))) RefreshUsage();
            }
            if (!string.IsNullOrEmpty(saved)) GUILayout.Label(saved);
        }
    }
}
