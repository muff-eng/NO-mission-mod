using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using MissionAutopilot.UI;
using NuclearOption.MissionEditorScripts;
using UnityEngine;

namespace MissionAutopilot
{
    [BepInPlugin(Guid, "Mission Autopilot", "0.2.0")]
    public sealed class Plugin : BaseUnityPlugin
    {
        public const string Guid = "com.muffeng.missionautopilot";

        internal static ManualLogSource Log;
        internal static ConfigEntry<KeyCode> ToggleKey;
        internal static ConfigEntry<float> UiScale;

        private void Awake()
        {
            Log = Logger;
            ToggleKey = Config.Bind("General", "ToggleKey", KeyCode.F8, "Opens and closes the window in the mission editor.");
            UiScale = Config.Bind("General", "UiScale", 1f,
                new ConfigDescription("Size of the window.", new AcceptableValueRange<float>(0.5f, 3f)));
            new Harmony(Guid).PatchAll(typeof(Plugin).Assembly);
            Log.LogInfo("Ready. Open the mission editor and press " + ToggleKey.Value + ".");
        }
    }

    /// <summary>The window lives on the editor object, so it exists exactly as long as the editor does.</summary>
    [HarmonyPatch(typeof(MissionEditor), "Awake")]
    internal static class EditorOpenedPatch
    {
        private static void Postfix(MissionEditor __instance) => __instance.gameObject.AddComponent<AutopilotWindow>();
    }

    /// <summary>Stops editor hotkeys and camera movement while typing in the window.</summary>
    [HarmonyPatch(typeof(InputFieldChecker), "Update")]
    internal static class TypingPatch
    {
        private static void Postfix()
        {
            if (AutopilotWindow.IsTyping) InputFieldChecker.InsideInputField = true;
        }
    }

    /// <summary>Stops the mouse wheel from zooming the camera while scrolling a list in the window.</summary>
    [HarmonyPatch(typeof(CameraFreeState), nameof(CameraFreeState.UpdateState))]
    internal static class ScrollPatch
    {
        private static void Prefix(float ___FOVAdjustment, out float __state) => __state = ___FOVAdjustment;

        private static void Postfix(ref float ___FOVAdjustment, float __state)
        {
            if (AutopilotWindow.IsMouseOver) ___FOVAdjustment = __state;
        }
    }
}
