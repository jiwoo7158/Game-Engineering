using UnityEngine;

namespace GameEngineering.DemoEval
{
    /// <summary>IMGUI 한글 폰트와 스타일.</summary>
    internal static class DemoGui
    {
        internal static readonly Color Accent = new(0.97f, 0.76f, 0.38f);
        internal static readonly Color PrimaryText = new(0.96f, 0.96f, 0.96f);
        internal static readonly Color SecondaryText = new(0.76f, 0.78f, 0.81f);

        private static readonly string[] Candidates =
        {
            "Malgun Gothic", "맑은 고딕", "Apple SD Gothic Neo", "AppleGothic",
            "Noto Sans CJK KR", "Noto Sans KR", "NanumGothic", "Gulim"
        };

        private static Font s_font;
        private static bool s_searched;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            s_font = null;
            s_searched = false;
        }

        public static Font Font
        {
            get
            {
                if (s_searched)
                    return s_font;
                s_searched = true;
                try
                {
                    string[] installed = Font.GetOSInstalledFontNames();
                    foreach (string candidate in Candidates)
                    {
                        if (System.Array.IndexOf(installed, candidate) < 0)
                            continue;
                        s_font = Font.CreateDynamicFontFromOSFont(candidate, 14);
                        if (s_font != null)
                            break;
                    }
                }
                catch (System.Exception)
                {
                    s_font = null;
                }
                return s_font;
            }
        }

        public static GUIStyle With(GUIStyle baseStyle, int size, bool wrap = false, FontStyle fontStyle = FontStyle.Normal)
        {
            var style = new GUIStyle(baseStyle) { fontSize = size, wordWrap = wrap, fontStyle = fontStyle, richText = true };
            if (Font != null)
                style.font = Font;
            return style;
        }

        public static Texture2D Solid(Color color)
        {
            var texture = new Texture2D(1, 1) { hideFlags = HideFlags.HideAndDontSave };
            texture.SetPixel(0, 0, color);
            texture.Apply();
            return texture;
        }

        internal static GUIStyle Button(GUIStyle source, bool selected)
        {
            var style = With(source, 13, true, selected ? FontStyle.Bold : FontStyle.Normal);
            style.richText = false;
            style.padding = new RectOffset(8, 8, 5, 5);
            style.fixedHeight = 30f;
            style.normal.background = Solid(selected ? new Color(0.24f, 0.19f, 0.12f) : new Color(0.16f, 0.17f, 0.19f));
            style.hover.background = style.active.background = Solid(new Color(0.27f, 0.28f, 0.30f));
            style.normal.textColor = style.hover.textColor = style.active.textColor = selected ? Accent : PrimaryText;
            return style;
        }

        internal static void Fill(Rect rect, Color color)
        {
            Color previous = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = previous;
        }
    }
}
