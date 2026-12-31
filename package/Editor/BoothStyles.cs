using UnityEditor;
using UnityEngine;

namespace Uragirimono.BoothLibrary
{
    static class S
    {
        public static GUIStyle iconName, cardName, cardSub, pill, centerDim, centerWhite, sideItem, sideCount;
        public static GUIStyle detailName, sub, subButton, link, error, section, rowName, bandLeft, bandRight;

        public static Color Sel { get { return new Color(0.24f, 0.49f, 0.91f, 0.45f); } }
        public static Color Hover { get { return EditorGUIUtility.isProSkin ? new Color(1f, 1f, 1f, 0.07f) : new Color(0f, 0f, 0f, 0.07f); } }
        public static Color Empty { get { return EditorGUIUtility.isProSkin ? new Color(0.16f, 0.16f, 0.16f) : new Color(0.68f, 0.68f, 0.68f); } }
        public static Color SideBg { get { return EditorGUIUtility.isProSkin ? new Color(0.19f, 0.19f, 0.19f) : new Color(0.80f, 0.80f, 0.80f); } }
        public static Color BarBg { get { return EditorGUIUtility.isProSkin ? new Color(0.24f, 0.24f, 0.24f) : new Color(0.84f, 0.84f, 0.84f); } }
        public static Color Band { get { return new Color(0f, 0f, 0f, 0.66f); } }
        public static Color Line { get { return EditorGUIUtility.isProSkin ? new Color(0.12f, 0.12f, 0.12f) : new Color(0.6f, 0.6f, 0.6f); } }
        static Color Dim { get { return EditorGUIUtility.isProSkin ? new Color(0.62f, 0.62f, 0.62f) : new Color(0.38f, 0.38f, 0.38f); } }

        public static void Ensure()
        {
            if (cardName != null) return;

            cardName = new GUIStyle(EditorStyles.label) { fontSize = 11, wordWrap = true, clipping = TextClipping.Clip, alignment = TextAnchor.UpperLeft };
            iconName = new GUIStyle(cardName) { wordWrap = false };
            cardName.padding = new RectOffset(0, 0, 0, 0);

            sub = new GUIStyle(EditorStyles.miniLabel) { clipping = TextClipping.Clip, alignment = TextAnchor.MiddleLeft };
            sub.normal.textColor = Dim;
            sub.padding = new RectOffset(0, 0, 0, 0);

            cardSub = new GUIStyle(sub) { alignment = TextAnchor.UpperLeft };

            subButton = new GUIStyle(sub);
            subButton.hover.textColor = EditorStyles.label.normal.textColor;

            pill = new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleCenter, fontSize = 9, fontStyle = FontStyle.Bold };
            pill.normal.textColor = Color.white;
            pill.padding = new RectOffset(0, 0, 0, 0);

            centerDim = new GUIStyle(EditorStyles.label) { alignment = TextAnchor.MiddleCenter, wordWrap = true };
            centerDim.normal.textColor = Dim;

            centerWhite = new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
            centerWhite.normal.textColor = Color.white;

            sideItem = new GUIStyle(EditorStyles.label) { alignment = TextAnchor.MiddleLeft, clipping = TextClipping.Clip };
            sideItem.padding = new RectOffset(0, 0, 0, 0);

            sideCount = new GUIStyle(sub) { alignment = TextAnchor.MiddleRight };

            detailName = new GUIStyle(EditorStyles.boldLabel) { clipping = TextClipping.Clip, alignment = TextAnchor.MiddleLeft };
            detailName.padding = new RectOffset(0, 0, 0, 0);

            link = new GUIStyle(EditorStyles.linkLabel) { clipping = TextClipping.Clip, alignment = TextAnchor.MiddleLeft, fontSize = 10 };
            link.padding = new RectOffset(0, 0, 0, 0);
            link.margin = new RectOffset(0, 0, 0, 0);

            error = new GUIStyle(EditorStyles.miniLabel) { wordWrap = true };
            error.normal.textColor = EditorGUIUtility.isProSkin ? new Color(1f, 0.52f, 0.45f) : new Color(0.75f, 0.15f, 0.1f);

            section = new GUIStyle(EditorStyles.miniBoldLabel);
            section.normal.textColor = Dim;

            rowName = new GUIStyle(EditorStyles.label) { clipping = TextClipping.Clip, alignment = TextAnchor.MiddleLeft };

            bandLeft = new GUIStyle(EditorStyles.miniLabel) { clipping = TextClipping.Clip, alignment = TextAnchor.MiddleLeft, fontSize = 10 };
            bandLeft.normal.textColor = Color.white;
            bandLeft.padding = new RectOffset(0, 0, 0, 0);
            bandRight = new GUIStyle(bandLeft) { alignment = TextAnchor.MiddleRight, fontStyle = FontStyle.Bold };
        }

        public static Texture FolderIcon
        {
            get { return EditorGUIUtility.IconContent("Folder Icon").image; }
        }

        public static Rect Grow(Rect r, float by)
        {
            return new Rect(r.x - by, r.y - by, r.width + by * 2, r.height + by * 2);
        }
    }
}
