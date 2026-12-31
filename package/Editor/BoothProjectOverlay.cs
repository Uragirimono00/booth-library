using UnityEditor;
using UnityEngine;

namespace Uragirimono.BoothLibrary
{
    /// <summary>프로젝트 창의 등록된 폴더에 썸네일을 겹쳐 그리고, 인스펙터 머리에 Booth 링크를 보여 준다.</summary>
    [InitializeOnLoad]
    static class BoothProjectOverlay
    {
        static BoothProjectOverlay()
        {
            EditorApplication.projectWindowItemOnGUI += OnProjectItem;
            Editor.finishedDefaultHeaderGUI += OnHeader;
        }

        static void OnProjectItem(string guid, Rect rect)
        {
            if (Event.current.type != EventType.Repaint) return;
            var data = BoothLibraryDB.Data;
            if (!data.projectOverlay || data.entries.Count == 0) return;
            var e = BoothLibraryDB.FindByGuid(guid);
            // 자기는 등록되지 않았어도 등록된 폴더를 품고 있으면 그 안의 첫 항목 그림으로.
            var group = e == null ? BoothLibraryDB.FindGroup(guid) : null;
            if (e == null && group == null) return;
            var tex = BoothLibraryDB.GetThumb(e ?? group.first);
            S.Ensure();

            if (rect.height > 20f)
            {
                // 아이콘 보기: 썸네일 구석에 폴더 배지.
                if (tex == null) return;
                float side = Mathf.Min(rect.width, rect.height);
                var icon = new Rect(rect.x + (rect.width - side) * 0.5f + 2, rect.y + 2, side - 4, side - 4);
                GUI.DrawTexture(icon, tex, ScaleMode.ScaleAndCrop);

                DrawFolderBadge(icon, group != null ? group.count : 1);
            }
            else
            {
                // 목록 보기: 줄 오른쪽 끝에 작은 썸네일과 분류. 이름을 가릴 만큼 좁으면 그리지 않는다.
                float h = rect.height;
                var t = new Rect(rect.xMax - h - 2, rect.y, h, h);
                var path = AssetDatabase.GUIDToAssetPath(guid);
                float nameEnd = rect.x + 20f + EditorStyles.label.CalcSize(new GUIContent(System.IO.Path.GetFileName(path))).x;
                if (t.x < nameEnd + 4f) return;
                if (tex != null) GUI.DrawTexture(t, tex, ScaleMode.ScaleAndCrop);
                if (e != null && rect.width > 240f && !string.IsNullOrEmpty(e.category))
                {
                    var c = new GUIContent(L.T(e.category));
                    float w = S.sideCount.CalcSize(c).x + 4;
                    GUI.Label(new Rect(t.x - w - 4, rect.y, w, h), c, S.sideCount);
                }
            }
        }

        public static void DrawFolderBadge(Rect icon, int count)
        {
            S.Ensure();
            float h = Mathf.Clamp(Mathf.Round(icon.width * 0.23f), 14f, 23f);
            string number = count > 1 && icon.width >= 42 ? count.ToString() : "";
            float nw = number.Length > 0 ? S.bandRight.CalcSize(new GUIContent(number)).x + 5 : 0;
            var badge = new Rect(icon.xMax - h - nw - 4, icon.yMax - h - 3, h + nw + 2, h);
            var style = GUI.skin.FindStyle("flow node 0") ?? EditorStyles.helpBox;
            var old = GUI.color;
            GUI.color = new Color(0.19f, 0.24f, 0.31f, 0.98f);
            GUI.Box(new Rect(badge.x + 1, badge.y + 1, badge.width, badge.height), GUIContent.none, style);
            GUI.color = new Color(0.82f, 0.87f, 0.93f, 1);
            GUI.Box(badge, GUIContent.none, style);
            GUI.color = old;
            GUI.DrawTexture(new Rect(badge.x + 3, badge.y + 2, h - 4, h - 4), S.FolderIcon, ScaleMode.ScaleToFit);
            if (number.Length > 0) GUI.Label(new Rect(badge.x + h, badge.y, nw - 2, h), number, S.bandRight);
        }

        static void OnHeader(Editor editor)
        {
            if (editor == null || editor.targets == null || editor.targets.Length != 1) return;
            var target = editor.target;
            if (target == null || !EditorUtility.IsPersistent(target)) return;
            var data = BoothLibraryDB.Data;
            if (!data.projectOverlay || data.entries.Count == 0) return;
            var path = AssetDatabase.GetAssetPath(target);
            if (string.IsNullOrEmpty(path) || !path.StartsWith("Assets/")) return;
            var e = BoothLibraryDB.FindOwner(path);
            if (e == null) return;
            S.Ensure();

            GUILayout.BeginHorizontal(EditorStyles.helpBox);
            var tr = GUILayoutUtility.GetRect(48, 48, GUILayout.Width(48), GUILayout.Height(48));
            var tex = BoothLibraryDB.GetThumb(e);
            if (tex != null) GUI.DrawTexture(tr, tex, ScaleMode.ScaleAndCrop);
            else EditorGUI.DrawRect(tr, S.Empty);
            GUILayout.Space(6);
            GUILayout.BeginVertical();
            GUILayout.Label(e.name ?? "", S.detailName, GUILayout.MinWidth(0), GUILayout.Height(16));
            var sub = e.shopName ?? "";
            if (!string.IsNullOrEmpty(e.category)) sub = sub.Length > 0 ? sub + "   ·   " + L.T(e.category) : L.T(e.category);
            GUILayout.Label(sub, S.sub, GUILayout.MinWidth(0), GUILayout.Height(13));
            GUILayout.Label(BoothVersions.Get(e).text, S.sub, GUILayout.MinWidth(0), GUILayout.Height(15));
            GUILayout.BeginHorizontal();
            using (new EditorGUI.DisabledScope(string.IsNullOrEmpty(e.boothUrl)))
            {
                if (GUILayout.Button(L.T("Booth 페이지"), EditorStyles.miniButton, GUILayout.Width(84))) Application.OpenURL(e.boothUrl);
            }
            if (GUILayout.Button(L.T("라이브러리"), EditorStyles.miniButton, GUILayout.Width(70))) BoothLibraryWindow.ShowEntry(e);
            if (GUILayout.Button(L.T("버전·업데이트"), EditorStyles.miniButton)) BoothVersionWindow.Open(e);
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            GUILayout.EndVertical();
            GUILayout.EndHorizontal();
        }
    }
}
