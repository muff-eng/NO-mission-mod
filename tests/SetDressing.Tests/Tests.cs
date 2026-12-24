using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Mirage;
using Mirage.Serialization;
using NuclearOption.MissionEditorScripts;
using NuclearOption.MissionEditorScripts.Buttons;
using NuclearOption.SavedMission;
using SetDressing;
using UnityEngine;

internal static class Tests
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    // ---- The list ----

    public static void Every_unit_gets_a_prop()
    {
        Encyclopedia game = Game();
        Equal(5, Catalog.AddAll(game, Prefab));
        Equal("Prop Aircraft: Jet | Prop Aircraft: Plain | Prop Ship: Carrier | Prop Vehicle: Truck | Prop Vehicle: Type 12 | Rock",
            string.Join(" | ", game.scenery.Select(s => s.unitName).OrderBy(n => n, StringComparer.Ordinal)));
        Prop jet = Catalog.Find(Encyclopedia.Lookup["prop_jet"]);
        Equal(0, jet.Livery);
        Equal(game.aircraft[0], jet.Source);
        Equal(-1, Catalog.Find(Encyclopedia.Lookup["prop_truck"]).Livery);
        True(Catalog.Find(game.vehicles[0]) == null && Catalog.Find(game.scenery[0]) == null && Catalog.Find(null) == null, "real units and scenery aren't props");
    }

    public static void Doing_it_again_adds_nothing()
    {
        Encyclopedia game = Game();
        Catalog.AddAll(game, Prefab);
        Equal(0, Catalog.AddAll(game, Prefab));
    }

    /// <summary>Version 0.1.0 listed a prop for each livery.</summary>
    public static void Older_missions_keep_their_liveries()
    {
        Encyclopedia game = Game();
        Catalog.AddAll(game, Prefab);
        True(game.TryGetPrefab("prop_jet_1", out GameObject prefab) && prefab != null, "still loads");
        UnitDefinition navy = Encyclopedia.Lookup["prop_jet_1"];
        Equal(1, Catalog.Find(navy).Livery);
        Equal(1, Catalog.Find(navy).DefaultLivery.Index);
        True(!game.scenery.Contains(navy) && Catalog.Retired["prop_jet_1"] == navy, "but isn't listed");
        // The game may build its lists again.
        Encyclopedia.Lookup.Remove("prop_jet_1");
        Equal(0, Catalog.AddAll(game, Prefab));
        Equal(navy, Encyclopedia.Lookup["prop_jet_1"]);
    }

    public static void Removed_units_are_skipped()
    {
        Encyclopedia game = Game();
        typeof(UnitDefinition).GetField("disabled", Any).SetValue(game.vehicles[0], true);
        Equal(4, Catalog.AddAll(game, Prefab));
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
        Equal(6, ((UnitDefinition[])provider.GetMethod("GetUnits").Invoke(created, new object[] { false })).Length);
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

    // ---- Livery and weapons ----

    private static SavedScenery Dressed()
    {
        var saved = new SavedScenery("jet 1") { type = "prop_jet" };
        Look.SetLivery(saved, new LiveryKey(2));
        Look.SetWeapon(saved, 0, "missile");
        Look.SetWeapon(saved, 3, "bomb");
        return saved;
    }

    private static string Picked(SavedUnit saved) => Look.Livery(saved) + " " + string.Join(",", Enumerable.Range(0, 5).Select(i => Look.Weapon(saved, i) ?? "-"));

    public static void Choices_replace_each_other()
    {
        SavedScenery saved = Dressed();
        Equal("(Builtin,2) missile,-,-,bomb,-", Picked(saved));
        Look.SetWeapon(saved, 0, "gun");
        Look.SetWeapon(saved, 3, null);
        Look.SetLivery(saved, new LiveryKey(LiveryKey.KeyType.Workshop, 0, "1234567890123"));
        Equal("(Workshop,1234567890123) gun,-,-,-,-", Picked(saved));
        Look.SetLivery(saved, new LiveryKey(LiveryKey.KeyType.AppData, 0, "My skin: red"));
        Equal("(AppData,My skin: red)", Look.Livery(saved).ToString());
        Equal(2, saved.inventory.StoredList.Count);
    }

    public static void Nothing_picked_saves_nothing()
    {
        var saved = new SavedScenery("jet 1");
        Equal(null, Look.Livery(saved));
        Equal(null, Look.Livery(null));
        Equal(null, Look.Weapon(null, 0));
        Look.SetWeapon(saved, 1, "gun");
        Look.SetWeapon(saved, 1, null);
        Equal(null, saved.inventory);
    }

    public static void Broken_choices_are_ignored()
    {
        foreach (string text in new[] { null, "", "truck", "SetDressing.livery:", "SetDressing.livery:Gold:1", "SetDressing.livery:9:1", "SetDressing.livery:Workshop:abc" })
        {
            var saved = new SavedScenery("x") { inventory = new SavedInventory { StoredList = new List<UnitCount> { null, new UnitCount(text, 0) } } };
            Equal(" -,-,-,-,-", Picked(saved));
        }
    }

    public static void Choices_survive_saving()
    {
        string json = NewtonsoftHelper.ToJson(Dressed());
        True(json.Contains("SetDressing.livery:Builtin:") && json.Contains("SetDressing.weapon:missile"), "saved as before: " + json);
        Equal(Picked(Dressed()), Picked(NewtonsoftHelper.FromJson<SavedScenery>(json)));
    }

    public static void Choices_reach_other_players()
    {
        // One of the many that InitReadWriters sets when the game starts. All of them at once don't work outside Unity.
        const string item = "NuclearOption.SavedMission.UnitCount";
        Writer<UnitCount>.Write = typeof(GeneratedNetworkCode).GetMethod("_Write_" + item, Any).CreateDelegate<Action<NetworkWriter, UnitCount>>();
        Reader<UnitCount>.Read = typeof(GeneratedNetworkCode).GetMethod("_Read_" + item, Any).CreateDelegate<Func<NetworkReader, UnitCount>>();
        var writer = new NetworkWriter(1100);
        const string name = "NuclearOption.SavedMission.SavedScenery";
        typeof(GeneratedNetworkCode).GetMethod("_Write_" + name, Any).Invoke(null, new object[] { writer, Dressed() });
        using PooledNetworkReader reader = NetworkReaderPool.GetReader(writer.ToArraySegment(), null);
        Equal(Picked(Dressed()), Picked((SavedUnit)typeof(GeneratedNetworkCode).GetMethod("_Read_" + name, Any).Invoke(null, new object[] { reader })));
    }

    public static void Choices_are_pasted_onto_the_same_aircraft_only()
    {
        SavedScenery from = Dressed(), same = new SavedScenery("jet 2") { type = "prop_jet" }, other = new SavedScenery("plain 1") { type = "prop_plain" };
        UnitCopyPaste.CopyPaste(null, from, null, same);
        UnitCopyPaste.CopyPaste(null, from, null, other);
        Equal(Picked(from), Picked(same));
        Equal(null, other.inventory);
        Look.SetWeapon(same, 0, "gun");
        Equal("missile", Look.Weapon(from, 0));
    }

    /// <summary>Compares with the game's own choice of pylon.</summary>
    public static void The_same_pylon_shows_as_in_the_game()
    {
        WeaponMount missile = Mount("missile"), bomb = Mount("bomb"), crate = Mount("crate"), troops = Mount("troops");
        crate.Cargo = troops.Troops = true;
        Type type = typeof(Hardpoint).GetNestedType("HardpointPylon", Any);
        int compared = 0;
        foreach (WeaponMount weapon in new[] { missile, bomb, crate, troops, null })
            foreach (WeaponMount only in new[] { missile, bomb, null })
                foreach (bool cargo in new[] { true, false })
                {
                    object game = Activator.CreateInstance(type, true);
                    type.GetField("cargo", Any).SetValue(game, cargo);
                    type.GetField("mount", Any).SetValue(game, only);
                    bool expected = (bool)type.GetMethod("MatchesMount").Invoke(game, new object[] { Loadout.Mount.FromWeaponMountSafe(weapon) });
                    Equal(expected ? 0 : -1, Rack.Pick(new[] { new Rack.Pylon { Cargo = cargo, Mount = only } }, weapon));
                    compared++;
                }
        Equal(30, compared);
        Equal(1, Rack.Pick(new[] { new Rack.Pylon { Mount = bomb }, new Rack.Pylon { Mount = missile }, new Rack.Pylon() }, missile));
    }

    public static void Only_weapons_are_offered()
    {
        WeaponMount missile = Mount("missile"), crate = Mount("crate");
        crate.Cargo = true;
        var set = new HardpointSet { name = "Bay", weaponOptions = new List<WeaponMount> { null, missile, crate }, precludingHardpointSets = new List<byte> { 1 } };
        HardpointSet offered = LookPanel.WithoutCargo(set);
        True(offered.weaponOptions.SequenceEqual(new[] { null, missile }) && offered.name == "Bay", "no cargo");
        Equal(3, set.weaponOptions.Count);

        Encyclopedia.WeaponLookup = new Dictionary<string, WeaponMount> { ["missile"] = missile, ["crate"] = crate };
        var saved = new SavedScenery("x");
        Look.SetWeapon(saved, 0, "crate");
        Look.SetWeapon(saved, 2, "gone");
        True(!offered.BlockedByOtherHardpoint(LookPanel.Loaded(saved, 3)), "nothing in the way");
        Look.SetWeapon(saved, 1, "missile");
        True(offered.BlockedByOtherHardpoint(LookPanel.Loaded(saved, 3)), "something in the way");
        Equal(null, PropModel.Weapon(saved, 0));
        Equal(null, PropModel.Weapon(saved, 2));
        Equal(missile, PropModel.Weapon(saved, 1));
    }

    private static WeaponMount Mount(string key)
    {
        var mount = Create<WeaponMount>();
        mount.jsonKey = key;
        return mount;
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
        Has(typeof(Laser), "beamRenderer");
        Has(typeof(Hardpoint), "pylonOptions");
        Has(Inner(typeof(Hardpoint), "pylonOptions"), "cargo", "mount", "renderer");
        Has(typeof(ColorableMount), "skinnableRenderers", "colorableRenderers");
        Has(typeof(SceneryOptions), "unitMenu", "targets");
        Has(typeof(UnitPanel), "aircraftOptions");
        Has(typeof(AircraftOptions), "liverySelection", "loadoutPanel", "weaponSelectorPrefab");
        Has(typeof(AircraftOptions), LookPanel.Unused);
        // Every other control on the panel has to be on the list too, or it would show up without doing anything.
        string[] kept = { "liverySelection", "loadoutPanel", "weaponSelectorPrefab" };
        foreach (FieldInfo field in typeof(AircraftOptions).GetFields(Any).Where(f => f.IsDefined(typeof(SerializeField))))
            True(kept.Contains(field.Name) != LookPanel.Unused.Contains(field.Name), field.Name + " is either kept or hidden");
        foreach (Type patch in typeof(Plugin).Assembly.GetTypes())
            foreach (HarmonyPatch target in patch.GetCustomAttributes<HarmonyPatch>())
            {
                HarmonyMethod info = target.info;
                MethodInfo method = info.argumentTypes == null ? info.declaringType.GetMethod(info.methodName, Any) : info.declaringType.GetMethod(info.methodName, Any, null, info.argumentTypes, null);
                True(method != null && method.DeclaringType == info.declaringType, patch.Name + " has something to hook");
                foreach (ParameterInfo p in patch.GetMethod("Postfix", Any).GetParameters().Where(p => !p.Name.StartsWith("__")))
                    True(method.GetParameters().Any(g => g.Name == p.Name), patch.Name + "." + p.Name);
            }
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
