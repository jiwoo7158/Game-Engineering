using UnityEngine;

namespace GameEngineering.Perception.AudioSaliency.Integration
{
    /// <summary>
    /// 디버그 화면(IMGUI)에서 한글이 깨지지 않도록 OS의 한글 폰트를 찾아 쓴다. 못 찾으면 기본 폰트.
    /// </summary>
    public static class SaliencyGuiFont
    {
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

        public static Font Get()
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

        public static GUIStyle Label(int size, FontStyle style = FontStyle.Normal, TextAnchor anchor = TextAnchor.UpperLeft)
        {
            var guiStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = size,
                fontStyle = style,
                alignment = anchor,
                richText = false,
                wordWrap = false
            };
            guiStyle.normal.textColor = Color.white;
            Font font = Get();
            if (font != null)
                guiStyle.font = font;
            return guiStyle;
        }

        public static GUIStyle Box(Color background)
        {
            var texture = new Texture2D(1, 1);
            texture.SetPixel(0, 0, background);
            texture.Apply();
            return new GUIStyle(GUI.skin.box) { normal = { background = texture } };
        }
    }
}
