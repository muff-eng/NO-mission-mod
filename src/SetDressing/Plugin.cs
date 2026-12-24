using System;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;

namespace SetDressing
{
    [BepInPlugin(Guid, "Set Dressing", "0.1.0")]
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
}
