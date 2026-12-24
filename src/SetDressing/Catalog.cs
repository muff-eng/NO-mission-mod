using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace SetDressing
{
    /// <summary>What a prop looks like.</summary>
    internal sealed class Prop
    {
        public UnitDefinition Source;
        /// <summary>Which of the aircraft's paint schemes to use, or -1 for units that have none.</summary>
        public int Livery = -1;
    }

    /// <summary>Lists a prop for every aircraft, vehicle and ship among the game's own scenery.</summary>
    internal static class Catalog
    {
        private static readonly Dictionary<UnitDefinition, Prop> Props = new Dictionary<UnitDefinition, Prop>();

        public static Prop Find(UnitDefinition definition) =>
            definition is SceneryDefinition && Props.TryGetValue(definition, out Prop prop) ? prop : null;

        /// <summary>Returns how many were added.</summary>
        public static int AddAll(Encyclopedia encyclopedia, Func<SceneryDefinition, GameObject> makePrefab)
        {
            int before = encyclopedia.scenery.Count;
            foreach (AircraftDefinition aircraft in encyclopedia.aircraft)
            {
                List<AircraftParameters.Livery> liveries = aircraft == null || aircraft.aircraftParameters == null ? null : aircraft.aircraftParameters.liveries;
                if (liveries == null || liveries.Count == 0) Add(encyclopedia, aircraft, "Aircraft", -1, null, makePrefab);
                else for (int i = 0; i < liveries.Count; i++) Add(encyclopedia, aircraft, "Aircraft", i, liveries.Count > 1 ? liveries[i].name : null, makePrefab);
            }
            foreach (VehicleDefinition vehicle in encyclopedia.vehicles) Add(encyclopedia, vehicle, "Vehicle", -1, null, makePrefab);
            foreach (ShipDefinition ship in encyclopedia.ships) Add(encyclopedia, ship, "Ship", -1, null, makePrefab);
            return encyclopedia.scenery.Count - before;
        }

        private static void Add(Encyclopedia encyclopedia, UnitDefinition source, string kind, int livery, string liveryName, Func<SceneryDefinition, GameObject> makePrefab)
        {
            if (source == null || source.unitPrefab == null || source.NotAllowed(includeEventContent: true)) return;
            // Saved in missions, so this must never change.
            string key = "prop_" + source.jsonKey + (livery > 0 ? "_" + livery : "");
            if (Encyclopedia.Lookup.ContainsKey(key)) return;

            var definition = ScriptableObject.CreateInstance<SceneryDefinition>();
            Describe(definition, source);
            definition.name = key;
            definition.jsonKey = key;
            definition.unitName = $"Prop {kind}: {source.unitName}" + (liveryName == null ? "" : $" ({liveryName})");
            Props[definition] = new Prop { Source = source, Livery = livery };
            definition.unitPrefab = makePrefab(definition);

            encyclopedia.scenery.Add(definition);
            Encyclopedia.Lookup.Add(key, definition);
            // At the end, so the numbers the game already gave out stay the same.
            ((INetworkDefinition)definition).LookupIndex = encyclopedia.IndexLookup.Count;
            encyclopedia.IndexLookup.Add(definition);
        }

        /// <summary>Same size and icons as the real thing, but worth nothing and able to do nothing.</summary>
        internal static void Describe(SceneryDefinition prop, UnitDefinition source)
        {
            foreach (FieldInfo field in typeof(UnitDefinition).GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                field.SetValue(prop, field.GetValue(source));
            prop.typeIdentity = default;
            prop.roleIdentity = default;
            prop.value = 0f;
            prop.manpower = 0f;
            prop.captureCapacity = 0;
            prop.captureStrength = 0f;
            prop.captureDefense = 0f;
            prop.radarSize = 0f;
            prop.CanSlingLoad = false;
            prop.ShowInEncyclopedia = false;
            prop.WorkshopTag = "";
            prop.RichPresenceOverride = "";
            // The game leaves units without a size off the map.
            prop.mapIconSize = 0f;
            // Wrecks can sink into the ground, and displays can hang in the air.
            prop.minEditorHeight = Mathf.Min(source.minEditorHeight, -25f);
            prop.maxEditorHeight = Mathf.Max(source.maxEditorHeight, 1000f);
        }

        /// <summary>The number that tells other players' games which prop to show. Has to be the same everywhere.</summary>
        internal static int NetworkId(string key)
        {
            unchecked
            {
                uint hash = 2166136261;
                foreach (char c in "SetDressing:" + key) hash = (hash ^ c) * 16777619;
                return hash == 0 ? 1 : (int)hash;
            }
        }
    }
}
