using System;
using System.Collections.Generic;
using Mirage;
using UnityEngine;

namespace SetDressing
{
    /// <summary>
    /// Makes the objects. A prop's prefab is an empty piece of the game's scenery, which gets its model when it is placed.
    /// Models are made once per unit, the first time one is needed.
    /// </summary>
    internal static class Workshop
    {
        private static readonly Dictionary<UnitDefinition, GameObject> Models = new Dictionary<UnitDefinition, GameObject>();
        private static Transform shelf;

        /// <summary>Everything on the shelf is asleep: scripts only start on copies that are taken off it.</summary>
        private static Transform Shelf
        {
            get
            {
                if (shelf != null) return shelf;
                var holder = new GameObject("SetDressing");
                holder.SetActive(false);
                UnityEngine.Object.DontDestroyOnLoad(holder);
                return shelf = holder.transform;
            }
        }

        public static GameObject MakePrefab(SceneryDefinition definition)
        {
            var prefab = new GameObject(definition.jsonKey);
            prefab.transform.SetParent(Shelf, false);
            prefab.AddComponent<NetworkIdentity>().PrefabHash = Catalog.NetworkId(definition.jsonKey);
            ((Unit)prefab.AddComponent<Scenery>()).definition = definition;
            prefab.AddComponent<PropModel>();
            return prefab;
        }

        public static GameObject Model(UnitDefinition source)
        {
            if (Models.TryGetValue(source, out GameObject model) && model != null) return model;
            model = UnityEngine.Object.Instantiate(source.unitPrefab, Shelf, false);
            model.name = "Model";
            model.transform.localPosition = Vector3.zero;
            model.transform.localRotation = source is AircraftDefinition aircraft ? Quaternion.Euler(aircraft.restRotation) : Quaternion.identity;
            RestPose.Apply(model, source.spawnOffset.y);
            Strip.Apply(model);
            model.SetActive(true);
            return Models[source] = model;
        }
    }

    /// <summary>Puts the model on a prop the moment it appears.</summary>
    internal sealed class PropModel : MonoBehaviour
    {
        private void Awake()
        {
            Prop prop = Catalog.Find(GetComponent<Unit>().definition);
            if (prop == null) return;
            try
            {
                GameObject model = Instantiate(Workshop.Model(prop.Source), transform, false);
                if (prop.Livery >= 0) Paint.Apply(model, ((AircraftDefinition)prop.Source).aircraftParameters.liveries[prop.Livery]).Forget();
            }
            catch (Exception exception)
            {
                Plugin.Log.LogError($"Couldn't make a prop of {prop.Source.unitName}. {exception}");
            }
        }
    }
}
