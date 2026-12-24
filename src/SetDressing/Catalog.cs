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
        /// <summary>Which of the aircraft's own liveries to use if none was picked, or -1 for units that have none.</summary>
        public int Livery = -1;
        public LiveryKey DefaultLivery => new LiveryKey(Math.Max(Livery, 0));
    }

    /// <summary>Lists a prop for every aircraft, vehicle and ship among the game's own scenery.</summary>
    internal static class Catalog
    {
        private static readonly Dictionary<UnitDefinition, Prop> Props = new Dictionary<UnitDefinition, Prop>();

        /// <summary>Version 0.1.0 had a prop for each livery. Missions made with it still need them, but the editor no longer lists them.</summary>
        public static readonly Dictionary<string, SceneryDefinition> Retired = new Dictionary<string, SceneryDefinition>();

        public static Prop Find(UnitDefinition definition) =>
            definition is SceneryDefinition && Props.TryGetValue(definition, out Prop prop) ? prop : null;

        /// <summary>Returns how many were added to the editor's list.</summary>
        public static int AddAll(Encyclopedia encyclopedia, Func<SceneryDefinition, GameObject> makePrefab)
        {
            int before = encyclopedia.scenery.Count;
            foreach (AircraftDefinition aircraft in encyclopedia.aircraft)
            {
                int liveries = aircraft == null || aircraft.aircraftParameters == null || aircraft.aircraftParameters.liveries == null ? 0 : aircraft.aircraftParameters.liveries.Count;
                Add(encyclopedia, aircraft, "Aircraft", liveries == 0 ? -1 : 0, makePrefab);
                for (int i = 1; i < liveries; i++) Add(encyclopedia, aircraft, "Aircraft", i, makePrefab);
            }
            foreach (VehicleDefinition vehicle in encyclopedia.vehicles) Add(encyclopedia, vehicle, "Vehicle", -1, makePrefab);
            foreach (ShipDefinition ship in encyclopedia.ships) Add(encyclopedia, ship, "Ship", -1, makePrefab);
            return encyclopedia.scenery.Count - before;
        }

        private static void Add(Encyclopedia encyclopedia, UnitDefinition source, string kind, int livery, Func<SceneryDefinition, GameObject> makePrefab)
        {
            if (source == null || source.unitPrefab == null || source.NotAllowed(includeEventContent: true)) return;
            // Saved in missions, so this must never change.
            string key = "prop_" + source.jsonKey + (livery > 0 ? "_" + livery : "");
            if (Encyclopedia.Lookup.ContainsKey(key)) return;

            if (!Retired.TryGetValue(key, out SceneryDefinition definition) || Props[definition].Source != source)
            {
                definition = Create(source, kind, livery, key, makePrefab);
                if (livery > 0) Retired[key] = definition;
            }
            if (livery <= 0) encyclopedia.scenery.Add(definition);
            Encyclopedia.Lookup.Add(key, definition);
            // At the end, so the numbers the game already gave out stay the same.
            ((INetworkDefinition)definition).LookupIndex = encyclopedia.IndexLookup.Count;
            encyclopedia.IndexLookup.Add(definition);
        }

        private static SceneryDefinition Create(UnitDefinition source, string kind, int livery, string key, Func<SceneryDefinition, GameObject> makePrefab)
        {
            var definition = ScriptableObject.CreateInstance<SceneryDefinition>();
            Describe(definition, source);
            definition.name = key;
            definition.jsonKey = key;
            definition.unitName = $"Prop {kind}: {source.unitName}";
            Props[definition] = new Prop { Source = source, Livery = livery };
            definition.unitPrefab = makePrefab(definition);
            return definition;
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
