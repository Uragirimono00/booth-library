using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.IMGUI.Controls;
using UnityEngine;

namespace Uragirimono.BoothLibrary
{
    /// <summary>구매 목록에서 상품 하나를 검색해 고르는 창.</summary>
    public class BoothPurchasePicker : EditorWindow
    {
        const float RowH = 46f;

        static Action<BoothPurchases.Item> _onPick;

        string _search = "";
        Vector2 _scroll;
        SearchField _searchField;
        readonly List<BoothPurchases.Item> _shown = new List<BoothPurchases.Item>();
        string _builtFor;

        public static void Open(Action<BoothPurchases.Item> onPick)
        {
            _onPick = onPick;
            var w = GetWindow<BoothPurchasePicker>(true, L.T("구매 목록"));
            w.minSize = new Vector2(380, 360);
            w._search = "";
            w._builtFor = null;
            w.ShowUtility();
            w.Focus();
        }

        void OnEnable()
        {
            wantsMouseMove = true;
        }

        void Build()
        {
            var key = _search + "\n" + BoothPurchases.Version;
            if (key == _builtFor) return;
            _builtFor = key;
            _shown.Clear();
            var terms = (_search ?? "").ToLowerInvariant().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var item in BoothPurchases.Items)
            {
                var hay = ((item.name ?? "") + "\n" + (item.shopName ?? "") + "\n" + string.Join("\n", item.files ?? new List<string>())).ToLowerInvariant();
                if (terms.All(t => hay.Contains(t))) _shown.Add(item);
            }
        }

        void OnGUI()
        {
            if (_onPick == null)
            {
                Close();
                return;
            }
            S.Ensure();
            if (_searchField == null)
            {
                _searchField = new SearchField();
                _searchField.SetFocus();
            }
            if (Event.current.type == EventType.Layout) Build();

            using (new GUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                _search = _searchField.OnToolbarGUI(_search);
            }

            float viewH = position.height - 21f;
            _scroll = GUILayout.BeginScrollView(_scroll);
            float width = position.width - 14f;
            var area = GUILayoutUtility.GetRect(width, Mathf.Max(10f, _shown.Count * RowH), GUIStyle.none, GUILayout.Width(width));
            if (_shown.Count == 0) GUI.Label(new Rect(area.x, area.y + 30, width, 30), L.T("없음"), S.centerDim);

            var ev = Event.current;
            int from = Mathf.Max(0, Mathf.FloorToInt(_scroll.y / RowH));
            int to = Mathf.Min(_shown.Count, Mathf.CeilToInt((_scroll.y + viewH) / RowH) + 1);
            for (int i = from; i < to; i++)
            {
                var item = _shown[i];
                var r = new Rect(area.x, area.y + i * RowH, width, RowH);
                if (r.Contains(ev.mousePosition)) EditorGUI.DrawRect(r, S.Hover);
                var t = new Rect(r.x + 10, r.y + 4, 38, 38);
                var tex = BoothPurchases.GetThumb(item.itemId);
                if (tex != null) GUI.DrawTexture(t, tex, ScaleMode.ScaleAndCrop);
                else EditorGUI.DrawRect(t, S.Empty);
                float tx = t.xMax + 8;
                GUI.Label(new Rect(tx, r.y + 6, r.xMax - tx - 8, 16), item.name ?? "", S.rowName);
                GUI.Label(new Rect(tx, r.y + 24, r.xMax - tx - 8, 14), item.shopName ?? "", S.sub);

                if (ev.type == EventType.MouseDown && ev.button == 0 && r.Contains(ev.mousePosition))
                {
                    var pick = _onPick;
                    _onPick = null;
                    ev.Use();
                    Close();
                    if (pick != null) pick(item);
                    GUIUtility.ExitGUI();
                }
            }
            GUILayout.EndScrollView();
            if (ev.type == EventType.MouseMove) Repaint();
        }
    }
}
