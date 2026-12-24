using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using NuclearOption.MissionEditorScripts.Buttons;
using SetDressing;
using UnityEngine;

internal static class Tests
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    // ---- The list ----

    public static void Every_unit_gets_a_prop()
    {
        Encyclopedia game = Game();
        Equal(6, Catalog.AddAll(game, Prefab));
        Equal("Prop Aircraft: Jet (Desert) | Prop Aircraft: Jet (Navy) | Prop Aircraft: Plain | Prop Ship: Carrier | Prop Vehicle: Truck | Prop Vehicle: Type 12 | Rock",
            string.Join(" | ", game.scenery.Select(s => s.unitName).OrderBy(n => n, StringComparer.Ordinal)));
        Prop navy = Catalog.Find(Encyclopedia.Lookup["prop_jet_1"]);
        Equal(1, navy.Livery);
        Equal(game.aircraft[0], navy.Source);
        Equal(-1, Catalog.Find(Encyclopedia.Lookup["prop_truck"]).Livery);
        True(Catalog.Find(game.vehicles[0]) == null && Catalog.Find(game.scenery[0]) == null && Catalog.Find(null) == null, "real units and scenery aren't props");
    }

    public static void Doing_it_again_adds_nothing()
    {
        Encyclopedia game = Game();
        Catalog.AddAll(game, Prefab);
        Equal(0, Catalog.AddAll(game, Prefab));
    }

    public static void Removed_units_are_skipped()
    {
        Encyclopedia game = Game();
        typeof(UnitDefinition).GetField("disabled", Any).SetValue(game.vehicles[0], true);
        Equal(5, Catalog.AddAll(game, Prefab));
        True(!Encyclopedia.Lookup.ContainsKey("prop_truck"), "no prop of a unit the game disabled");
    }

    /// <summary>Missions and other players refer to units by these numbers.</summary>
    public static void The_games_own_numbers_stay()
    {
        Encyclopedia game = Game();
        List<INetworkDefinition> before = game.IndexLookup.ToList();
        Catalog.AddAll(game, Prefab);
        True(before.SequenceEqual(game.IndexLookup.Take(before.Count)), "order unchanged");
        for (int i = 0; i < game.IndexLookup.Count; i++) Equal((int?)i, game.IndexLookup[i].LookupIndex);
    }

    public static void The_editor_lists_them_as_scenery()
    {
        Encyclopedia game = Game();
        Catalog.AddAll(game, Prefab);
        Type provider = typeof(NewUnitPanel).GetNestedType("UnitOptionProvider", Any);
        object created = provider.GetMethod("Create").MakeGenericMethod(typeof(SceneryDefinition)).Invoke(null, new object[] { game.scenery, Enum.ToObject(provider.GetNestedType("SortMode", Any), 0) });
        Equal(7, ((UnitDefinition[])provider.GetMethod("GetUnits").Invoke(created, new object[] { false })).Length);
        True(game.TryGetPrefab("prop_truck", out GameObject prefab) && prefab != null && prefab != game.vehicles[0].unitPrefab, "missions find the prop's own prefab");
    }

    public static void Props_are_worthless()
    {
        Encyclopedia game = Game();
        VehicleDefinition truck = game.vehicles[0];
        truck.value = 5f;
        truck.captureStrength = 3f;
        truck.captureCapacity = 2;
        truck.radarSize = 1f;
        truck.mapIconSize = 1f;
        truck.length = 9f;
        truck.spawnOffset = new Vector3(0f, 1.5f, 0f);
        truck.CanSlingLoad = true;
        Catalog.AddAll(game, Prefab);
        UnitDefinition prop = Encyclopedia.Lookup["prop_truck"];
        Equal(0f, prop.value);
        Equal(0f, prop.captureStrength);
        Equal(0, prop.captureCapacity);
        Equal(0f, prop.radarSize);
        Equal(0f, prop.mapIconSize);
        True(!prop.CanSlingLoad && !prop.ShowInEncyclopedia, "can't be lifted or looked up");
        Equal(9f, prop.length);
        Equal(1.5f, prop.spawnOffset.y);
        Equal(5f, truck.value);
        Equal("truck", truck.jsonKey);
    }

    public static void Network_ids_are_fixed_and_unique()
    {
        // Changing this breaks games between different versions of the mod.
        Equal(-1756753875, Catalog.NetworkId("prop_truck"));
        var ids = new HashSet<int>();
        for (int i = 0; i < 20000; i++) True(ids.Add(Catalog.NetworkId("prop_unit" + i)), "unique");
    }

    // ---- The model ----

    [RequireComponent(typeof(Rigidbody))] private class NeedsBody : MonoBehaviour { }
    [RequireComponent(typeof(NeedsBody), typeof(ConstantForce))] private class NeedsBoth : MonoBehaviour { }

    public static void Parts_come_off_in_a_safe_order()
    {
        Type[] types = { typeof(Transform), typeof(Rigidbody), typeof(MeshRenderer), typeof(ConstantForce), typeof(NeedsBody), typeof(NeedsBoth), typeof(BoxCollider) };
        List<int> order = Strip.Order(types, i => Strip.Keep(types[i]));
        Equal("1 3 4 5", string.Join(" ", order.OrderBy(i => i)));
        True(order.IndexOf(5) < order.IndexOf(4) && order.IndexOf(4) < order.IndexOf(1) && order.IndexOf(5) < order.IndexOf(3), "needed parts go last: " + string.Join(" ", order));
    }

    public static void No_script_of_the_game_survives()
    {
        Type[] scripts = typeof(Unit).Assembly.GetTypes().Where(t => typeof(Component).IsAssignableFrom(t) && !t.IsAbstract).ToArray();
        True(scripts.Length > 300, "found the game's scripts");
        foreach (Type script in scripts) True(!Strip.Keep(script), script + " would stay on props");
        foreach (Type look in new[] { typeof(Transform), typeof(RectTransform), typeof(MeshFilter), typeof(MeshRenderer), typeof(SkinnedMeshRenderer), typeof(LODGroup), typeof(MeshCollider) })
            True(Strip.Keep(look), look + " should stay");
        foreach (Type rest in new[] { typeof(Rigidbody), typeof(Light), typeof(Camera), typeof(FixedJoint) }) True(!Strip.Keep(rest), rest + " should go");
    }

    public static void Wheels_reach_the_ground()
    {
        Equal(1.5f, RestPose.Reach(1.5f, 1f, 2f));
        Equal(null, RestPose.Reach(2.5f, 1f, 2f));
        Equal(null, RestPose.Reach(-0.5f, 1f, 2f));
        Equal(null, RestPose.Reach(1f, 0f, 2f));
    }

    public static void Everything_the_mod_reads_exists()
    {
        void Has(Type type, params string[] names)
        {
            foreach (string name in names) True(type.GetField(name, Any) != null || type.GetMethod(name, Any, null, new Type[0], null) != null, type.Name + "." + name);
        }
        Type Inner(Type type, string field)
        {
            Type list = type.GetField(field, Any).FieldType;
            return list.IsArray ? list.GetElementType() : list.GetGenericArguments()[0];
        }
        Has(typeof(Aircraft), "cockpitRenderers", "exteriorRenderers");
        Has(typeof(Pilot), "skinnedMeshRenderer");
        Has(typeof(LandingGear), "joints", "gearHinge", "hingeBaseAngles", "unsprung", "bumpStop", "strutRotationTransform", "gearDoors", "castPoint", "suspensionTravel", "wheelRadius", "UpdateMovingParts");
        Has(Inner(typeof(LandingGear), "joints"), "Initialize", "Update");
        Has(typeof(ConstantSpeedProp), "propDiscMeshes", "propDisc", "blades");
        Has(typeof(PropFan), "props");
        Has(Inner(typeof(PropFan), "props"), "propRenderer", "diskRenderer");
        Has(typeof(DuctedFan), "slowMaterial", "meshRenderer");
        Has(typeof(JetNozzle), "afterburners");
        Has(Inner(typeof(JetNozzle), "afterburners"), "flameRenderer", "nozzleGlowRenderer");
        True(typeof(Encyclopedia).GetMethod("AfterLoad", Any, null, new Type[0], null)?.IsStatic == false, "the hook at load");
        Equal("unitDefinition", typeof(UnitStorage).GetMethod("CanFit").GetParameters().Single().Name);
    }

    // ---- Helpers ----

    private static GameObject Prefab(SceneryDefinition definition) => Create<GameObject>();

    /// <summary>A small unit list, loaded by the game's own code.</summary>
    private static Encyclopedia Game()
    {
        World.ScriptableObject = Create;
        var game = Create<Encyclopedia>();
        AircraftDefinition jet = Unit<AircraftDefinition>("jet", "Jet"), plain = Unit<AircraftDefinition>("plain", "Plain");
        jet.aircraftParameters = Create<AircraftParameters>();
        jet.aircraftParameters.liveries = new List<AircraftParameters.Livery> { new AircraftParameters.Livery { name = "Desert" }, new AircraftParameters.Livery { name = "Navy" } };
        game.aircraft = new List<AircraftDefinition> { jet, plain };
        game.vehicles = new List<VehicleDefinition> { Unit<VehicleDefinition>("truck", "Truck"), Unit<VehicleDefinition>("type12", "Type 12") };
        game.ships = new List<ShipDefinition> { Unit<ShipDefinition>("carrier", "Carrier") };
        game.scenery = new List<SceneryDefinition> { Unit<SceneryDefinition>("rock", "Rock") };
        Encyclopedia.Lookup = new Dictionary<string, UnitDefinition>();
        game.IndexLookup = new List<INetworkDefinition>();
        foreach (UnitDefinition unit in game.aircraft.Cast<UnitDefinition>().Concat(game.vehicles).Concat(game.ships).Concat(game.scenery))
        {
            Encyclopedia.Lookup.Add(unit.jsonKey, unit);
            ((INetworkDefinition)unit).LookupIndex = game.IndexLookup.Count;
            game.IndexLookup.Add(unit);
        }
        return game;
    }

    private static T Unit<T>(string key, string name) where T : UnitDefinition
    {
        var unit = Create<T>();
        unit.jsonKey = key;
        unit.unitName = name;
        unit.unitPrefab = Create<GameObject>();
        return unit;
    }

    private static T Create<T>() where T : UnityEngine.Object => (T)Create(typeof(T));

    private static int lastId;

    private static object Create(Type type)
    {
        object value = RuntimeHelpers.GetUninitializedObject(type);
        typeof(UnityEngine.Object).GetField("m_CachedPtr", Any).SetValue(value, (IntPtr)1);
        // Unity compares and hashes objects by this.
        typeof(UnityEngine.Object).GetField("m_InstanceID", Any)?.SetValue(value, ++lastId);
        return value;
    }

    private static void True(bool condition, string what)
    {
        if (!condition) throw new Exception("Expected: " + what);
    }

    private static void Equal(object expected, object actual)
    {
        if (!Equals(expected, actual)) throw new Exception($"Expected {expected}, got {actual}");
    }
}
