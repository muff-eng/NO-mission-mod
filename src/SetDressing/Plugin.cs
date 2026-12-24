using System;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using Mirage;
using NuclearOption.MissionEditorScripts;
using NuclearOption.MissionEditorScripts.MultiSelect;
using NuclearOption.Networking;
using NuclearOption.SavedMission;

namespace SetDressing
{
    [BepInPlugin(Guid, "Set Dressing", "0.2.0")]
    public sealed class Plugin : BaseUnityPlugin
    {
        public const string Guid = "com.muffeng.setdressing";

        internal static ManualLogSource Log;

        private void Awake()
        {
            Log = Logger;
            RestPose.Warn = message => Log.LogWarning(message);
            try
            {
                new Harmony(Guid).PatchAll(typeof(Plugin).Assembly);
            }
            catch (Exception exception)
            {
                Log.LogError("This version doesn't work with this game version, so it stays off. " + exception);
            }
        }
    }

    /// <summary>The game has just listed all its units. Runs after other mods, so units they add get a prop too.</summary>
    [HarmonyPatch(typeof(Encyclopedia), "AfterLoad", new Type[0])]
    internal static class LoadPatch
    {
        [HarmonyPriority(Priority.Last)]
        private static void Postfix(Encyclopedia __instance)
        {
            try
            {
                int added = Catalog.AddAll(__instance, Workshop.MakePrefab);
                Plugin.Log.LogInfo($"Added {added} props to the Scenery tab.");
            }
            catch (Exception exception)
            {
                Plugin.Log.LogError("Couldn't add props. " + exception);
            }
        }
    }

    /// <summary>Keeps props out of the list of things a depot can store.</summary>
    [HarmonyPatch(typeof(UnitStorage), nameof(UnitStorage.CanFit))]
    internal static class StoragePatch
    {
        private static void Postfix(UnitDefinition unitDefinition, ref bool __result)
        {
            if (__result && Catalog.Find(unitDefinition) != null) __result = false;
        }
    }

    /// <summary>The game only prepares props for multiplayer that the editor lists.</summary>
    [HarmonyPatch(typeof(NetworkManagerNuclearOption), "RegisterPrefabs")]
    internal static class RetiredPatch
    {
        private static void Postfix(NetworkManagerNuclearOption __instance)
        {
            foreach (SceneryDefinition prop in Catalog.Retired.Values)
                __instance.ClientObjectManager.RegisterPrefab(prop.unitPrefab.GetComponent<NetworkIdentity>());
        }
    }

    [HarmonyPatch(typeof(SceneryOptions), nameof(SceneryOptions.OnTargetsChanged))]
    internal static class SelectPatch
    {
        private static void Postfix(SceneryOptions __instance)
        {
            try
            {
                LookPanel.Open(__instance, RestPose.Get<UnitPanel>(__instance, "unitMenu"), RestPose.Get<MultiSelect<SavedUnit>>(__instance, "targets").Targets);
            }
            catch (Exception exception)
            {
                Plugin.Log.LogError("Couldn't show the livery and weapons. " + exception);
                LookPanel.Close(__instance);
            }
        }
    }

    [HarmonyPatch(typeof(SceneryOptions), nameof(SceneryOptions.Cleanup))]
    internal static class DeselectPatch
    {
        private static void Postfix(SceneryOptions __instance) => LookPanel.Close(__instance);
    }

    /// <summary>The game pastes the choice along with the rest of the unit. This shows it.</summary>
    [HarmonyPatch(typeof(UnitCopyPaste), nameof(UnitCopyPaste.CopyPaste))]
    internal static class PastePatch
    {
        private static void Postfix(SavedUnit pasteTo) => PropModel.Refresh(new[] { pasteTo });
    }
}
