using System;
using System.Collections.Generic;
using System.Globalization;
using MissionAutopilot.Core;
using MissionAutopilot.Game;
using UnityEngine;

namespace MissionAutopilot.UI
{
    /// <summary>Input rows shared by the tabs.</summary>
    internal static class Fields
    {
        public static void Plan(Plan plan)
        {
            GUILayout.BeginVertical(GUI.skin.box);
            GUILayout.Label("<b>" + plan.Title + "</b>", Styles.Wrap);
            foreach (string line in plan.IsValid ? plan.Summary : plan.Errors) GUILayout.Label(line, plan.IsValid ? Styles.Wrap : Styles.Warn);
            foreach (string line in plan.Warnings) GUILayout.Label(line, Styles.Warn);
            GUILayout.EndVertical();
        }

        public static void Faction(string label, string current, Action<string> set)
        {
            List<string> factions = EditorBridge.Factions();
            GUILayout.Label(label);
            int index = factions.IndexOf(current);
            int picked = GUILayout.SelectionGrid(index, factions.ToArray(), 2);
            if (picked != index && picked >= 0) set(factions[picked]);
        }

        public static float Percent(string label, float value)
        {
            GUILayout.Label($"{label}: {Mathf.RoundToInt(value * 100f)}%");
            return Mathf.Round(GUILayout.HorizontalSlider(value, 0.1f, 1f) * 20f) / 20f;
        }

        public static string Text(string label, string value)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, GUILayout.Width(150f));
            value = GUILayout.TextField(value);
            GUILayout.EndHorizontal();
            return value;
        }

        public static string Number(string label, string value)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label);
            value = GUILayout.TextField(value, GUILayout.Width(80f));
            GUILayout.EndHorizontal();
            if (!TryParse(value, out _)) GUILayout.Label("That isn't a number, so 0 is used.", Styles.Bad);
            return value;
        }

        public static float Parse(string text) => TryParse(text, out float value) ? value : 0f;

        private static bool TryParse(string text, out float value) =>
            float.TryParse((text ?? "").Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value)
            && value >= 0f && !float.IsInfinity(value);
    }
}
