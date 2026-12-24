using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using NuclearOption.AddressableScripts;
using UnityEngine;
using UnityEngine.ResourceManagement.AsyncOperations;

namespace SetDressing
{
    /// <summary>Paints aircraft props like the game does. Props with the same paint share their materials.</summary>
    internal static class Paint
    {
        private static readonly int Livery = Shader.PropertyToID("_Livery"), Glossiness = Shader.PropertyToID("_Glossiness");
        private static readonly Dictionary<AircraftParameters.Livery, LiveryData> Loaded = new Dictionary<AircraftParameters.Livery, LiveryData>();
        private static readonly Dictionary<(Material, LiveryData), Material> Painted = new Dictionary<(Material, LiveryData), Material>();

        public static async UniTaskVoid Apply(GameObject model, AircraftParameters.Livery livery)
        {
            if (!Loaded.TryGetValue(livery, out LiveryData data) || data == null)
            {
                AsyncOperationHandle<LiveryData> handle = await ModLoader.LoadAsset(livery.assetReference);
                data = handle.IsValid() ? handle.Result : null;
                if (data == null)
                {
                    Plugin.Log.LogWarning($"Couldn't load the livery {livery.name}.");
                    return;
                }
                Loaded[livery] = data;
            }
            // Deleted while it was loading.
            if (model == null) return;
            foreach (Renderer renderer in model.GetComponentsInChildren<Renderer>(true))
            {
                Material[] materials = renderer.sharedMaterials;
                bool changed = false;
                for (int i = 0; i < materials.Length; i++)
                {
                    if (materials[i] == null || !materials[i].HasProperty(Livery)) continue;
                    materials[i] = Coat(materials[i], data);
                    changed = true;
                }
                if (changed) renderer.sharedMaterials = materials;
            }
        }

        private static Material Coat(Material material, LiveryData data)
        {
            if (Painted.TryGetValue((material, data), out Material painted) && painted != null) return painted;
            painted = new Material(material);
            painted.SetTexture(Livery, data.Texture);
            painted.SetFloat(Glossiness, data.Glossiness);
            return Painted[(material, data)] = painted;
        }
    }
}
