using System;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using NuclearOption.MissionEditorScripts;
using RollAboard.Game;
using UnityEngine;

namespace RollAboard
{
    [BepInPlugin(Guid, "Roll Aboard", "0.1.0")]
    public sealed class Plugin : BaseUnityPlugin
    {
        public const string Guid = "com.muffeng.rollaboard";

        internal static ManualLogSource Log;
        internal static ConfigEntry<KeyCode> LoadKey;
        internal static ConfigEntry<float> SearchRadius;
        internal static ConfigEntry<float> DriveSpeed;

        private void Awake()
        {
            Log = Logger;
            LoadKey = Config.Bind("General", "LoadKey", KeyCode.F7, "Calls vehicles into the cargo bay. Press again to stop.");
            SearchRadius = Config.Bind("General", "SearchRadius", 80f,
                new ConfigDescription("How far away vehicles are called from when none are selected, in metres.", new AcceptableValueRange<float>(20f, 300f)));
            DriveSpeed = Config.Bind("General", "DriveSpeed", 25f,
                new ConfigDescription("How fast vehicles drive to the ramp, in km/h.", new AcceptableValueRange<float>(5f, 60f)));
            try
            {
                System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(Hidden).TypeHandle);
                new Harmony(Guid).PatchAll(typeof(Plugin).Assembly);
            }
            catch (Exception exception)
            {
                Log.LogError("This version doesn't work with this game version, so it stays off. " + exception);
                return;
            }
            Log.LogInfo("Ready. Land next to friendly vehicles and press " + LoadKey.Value + ".");
        }
    }

    [HarmonyPatch(typeof(PilotPlayerState), nameof(PilotPlayerState.UpdateState))]
    internal static class KeyPatch
    {
        private static void Postfix(Pilot pilot)
        {
            if (!Input.GetKeyDown(Plugin.LoadKey.Value) || InputFieldChecker.InsideInputField) return;
            if (!GameManager.flightControlsEnabled || pilot.aircraft == null || !GameManager.IsLocalAircraft(pilot.aircraft)) return;
            Boarding.Toggle(pilot.aircraft);
        }
    }

    /// <summary>The game just unloaded something. If it came aboard with this mod, it gets its identity back.</summary>
    [HarmonyPatch(typeof(Spawner), nameof(Spawner.SpawnUnit))]
    internal static class UnloadPatch
    {
        private static void Postfix(Unit __result, Unit owner)
        {
            if (__result != null && owner is Aircraft aircraft && aircraft.TryGetComponent(out Manifest manifest)) manifest.Disembark(__result);
        }
    }
}
