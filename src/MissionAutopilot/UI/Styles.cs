using UnityEngine;

namespace MissionAutopilot.UI
{
    internal static class Styles
    {
        public static GUIStyle Wrap, Good, Bad, Warn, Window;
        private static Texture2D background;

        /// <summary>Must run inside OnGUI. The texture check covers a scene change destroying it.</summary>
        public static void Ensure()
        {
            if (background != null) return;
            background = new Texture2D(1, 1) { hideFlags = HideFlags.HideAndDontSave };
            background.SetPixel(0, 0, new Color(0.09f, 0.11f, 0.13f, 0.97f));
            background.Apply();
            Window = new GUIStyle(GUI.skin.window);
            Window.normal.background = Window.onNormal.background = background;
            Wrap = new GUIStyle(GUI.skin.label) { wordWrap = true, richText = true };
            Good = Tinted(new Color(0.55f, 0.95f, 0.6f));
            Bad = Tinted(new Color(1f, 0.5f, 0.45f));
            Warn = Tinted(new Color(1f, 0.85f, 0.4f));
        }

        private static GUIStyle Tinted(Color color)
        {
            var style = new GUIStyle(Wrap);
            style.normal.textColor = style.hover.textColor = color;
            return style;
        }
    }
}
