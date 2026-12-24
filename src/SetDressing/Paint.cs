using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using NuclearOption.AddressableScripts;
using NuclearOption.AddressableScripts.ModFoldersImpl;
using UnityEngine;
using UnityEngine.ResourceManagement.AsyncOperations;

namespace SetDressing
{
    /// <summary>Paints aircraft props like the game does. Props with the same paint share their materials.</summary>
    internal static class Paint
    {
        private static readonly int Livery = Shader.PropertyToID("_Livery"), Glossiness = Shader.PropertyToID("_Glossiness"), Color = Shader.PropertyToID("_Color");
        private static readonly Dictionary<(AircraftDefinition, LiveryKey), LiveryData> Loaded = new Dictionary<(AircraftDefinition, LiveryKey), LiveryData>();
        private static readonly Dictionary<(Material, LiveryData, bool), Material> Painted = new Dictionary<(Material, LiveryData, bool), Material>();
        private static readonly Dictionary<Material, Material> Unpainted = new Dictionary<Material, Material>();

        /// <summary>
        /// Skins get the whole livery, tinted parts only its main color. The fallback is for players who don't have the skin.
        /// Nothing happens if the livery is no longer wanted once it is loaded.
        /// </summary>
        public static async UniTaskVoid Apply(AircraftDefinition aircraft, LiveryKey livery, LiveryKey fallback, Func<bool> wanted, List<Renderer> skins, List<Renderer> tinted)
        {
            LiveryData data = await Load(aircraft, livery);
            if (data == null && !livery.Equals(fallback)) data = await Load(aircraft, fallback);
            if (data == null || !wanted()) return;
            foreach (Renderer renderer in skins) Coat(renderer, data, false);
            if (data.Colors == null || data.Colors.Length == 0) return;
            foreach (Renderer renderer in tinted) Coat(renderer, data, true);
        }

        private static async UniTask<LiveryData> Load(AircraftDefinition aircraft, LiveryKey livery)
        {
            if (Loaded.TryGetValue((aircraft, livery), out LiveryData data) && data != null) return data;
            try
            {
                AsyncOperationHandle<LiveryData> handle = default;
                if (livery.Type == LiveryKey.KeyType.Builtin)
                {
                    List<AircraftParameters.Livery> own = aircraft.aircraftParameters.liveries;
                    if (livery.Index >= 0 && livery.Index < own.Count) handle = await ModLoader.LoadAsset(own[livery.Index].assetReference);
                }
                else if (Skins.CanLoad(livery, aircraft, "", out string folder))
                {
                    ModLoader skins = livery.Type == LiveryKey.KeyType.AppData ? (ModLoader)ModFolders.AppDataSkins : ModFolders.WorkshopSkins;
                    handle = await skins.LoadAsset<LiveryData>(folder);
                }
                if (handle.IsValid() && handle.Result != null) return Loaded[(aircraft, livery)] = handle.Result;
            }
            catch (Exception exception)
            {
                Plugin.Log.LogWarning(exception);
            }
            Plugin.Log.LogWarning($"Couldn't load the livery {livery} of {aircraft.unitName}.");
            return null;
        }

        private static void Coat(Renderer renderer, LiveryData data, bool tint)
        {
            if (renderer == null) return;
            Material[] materials = renderer.sharedMaterials;
            for (int i = 0; i < materials.Length; i++)
            {
                if (materials[i] == null || !materials[i].HasProperty(tint ? Color : Livery)) continue;
                if (!Unpainted.TryGetValue(materials[i], out Material original)) original = materials[i];
                if (!Painted.TryGetValue((original, data, tint), out Material painted) || painted == null)
                {
                    painted = new Material(original);
                    if (tint) painted.SetColor(Color, data.Colors[0].Color);
                    else
                    {
                        painted.SetTexture(Livery, data.Texture);
                        painted.SetFloat(Glossiness, data.Glossiness);
                    }
                    Painted[(original, data, tint)] = painted;
                    Unpainted[painted] = original;
                }
                materials[i] = painted;
            }
            renderer.sharedMaterials = materials;
        }
    }
}
