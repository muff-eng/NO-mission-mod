using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using NuclearOption.SavedMission;
using RollAboard.Core;
using RollAboard.Game;
using UnityEngine;

internal static class Tests
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly Vector3 SmallBay = new Vector3(2.6f, 2.5f, 7f), BigBay = new Vector3(4.5f, 4f, 20f);

    // ---- Who fits ----

    public static void Too_heavy_vehicles_are_refused()
    {
        List<Item> layout = Plan(SmallBay, 5000f, out var refused, New("Type 12", 47000f, 2.4f, 6f), New("Jeep", 2000f, 2f, 3f));
        Equal("Jeep", Names(layout));
        Equal("Type 12 TooHeavy", Names(refused));
    }

    public static void The_weight_limit_counts_everything_aboard()
    {
        List<Item> layout = Plan(BigBay, 10000f, out var refused, New("A", 6000f, 2f, 4f), New("B", 6000f, 2f, 4f), New("C", 4000f, 2f, 4f));
        Equal("A C", Names(layout));
        Equal("B OverWeightLimit", Names(refused));
    }

    public static void Tall_wide_and_long_vehicles_are_refused()
    {
        Item tall = New("Tall", 1000f, 2f, 3f);
        tall.Height = 3f;
        Plan(SmallBay, 5000f, out var refused, tall, New("Wide", 1000f, 2.7f, 3f), New("Long", 1000f, 2f, 7.5f));
        Equal("Tall TooBig, Wide TooBig, Long TooBig", Names(refused));
    }

    public static void A_full_bay_takes_no_more()
    {
        List<Item> layout = Plan(SmallBay, 50000f, out var refused, Enumerable.Range(1, 4).Select(i => New("J" + i, 1000f, 2f, 3f)).ToArray());
        Equal(2, layout.Count);
        Equal("J3 NoRoom, J4 NoRoom", Names(refused));
    }

    public static void New_arrivals_go_past_nobody()
    {
        Item aboard = New("Old", 1000f, 2f, 3f);
        aboard.Aboard = true;
        List<Item> layout = Loading.Plan(SmallBay, 50000f, new[] { aboard }, new[] { New("New", 1000f, 2f, 3f) }, new List<(Item, Refusal)>());
        True(layout.Single(i => i.Name == "New").Slot.y < aboard.Slot.y, "the new one ends up behind the old one");
    }

    /// <summary>Other players' games and rearming rebuild the bay from a list of names, with the game's packer.</summary>
    public static void The_game_rebuilds_the_same_layout()
    {
        var random = new System.Random(5);
        for (int round = 0; round < 300; round++)
        {
            List<Item> items = RandomItems(random);
            foreach (Item item in items) item.Aboard = random.Next(3) == 0;
            List<Item> aboard = items.Where(i => i.Aboard).ToList();
            var refused = new List<(Item, Refusal)>();
            // What is aboard has to fit by itself, like it did before.
            if (Loading.Plan(BigBay, 60000f, new Item[0], aboard, refused).Count != aboard.Count) continue;
            refused.Clear();
            List<Item> layout = Loading.Plan(BigBay, 60000f, aboard, items.Where(i => !i.Aboard), refused);
            Equal(items.Count, layout.Count + refused.Count);
            True(aboard.All(layout.Contains), "nobody aboard is thrown out");
            True(layout.Sum(i => i.Mass) <= 60000f, "within the weight limit");
            var packer = new RectPacker(BigBay.x, BigBay.z);
            foreach (Item item in layout) Equal(item.Rect, packer.Insert(item.Width, item.Length));
            foreach (Item item in layout)
            {
                True(Mathf.Abs(item.Slot.x) + item.Width / 2 <= BigBay.x / 2 + 0.01f && Mathf.Abs(item.Slot.y) + item.Length / 2 <= BigBay.z / 2 + 0.01f, "inside the bay");
                foreach (Item other in layout.Where(o => o != item)) True(!item.Rect.Overlaps(Shrink(other.Rect)), "no overlap");
            }
        }
    }

    // ---- Driving ----

    public static void Everybody_gets_in_without_touching()
    {
        var random = new System.Random(9);
        float longest = 0f;
        for (int round = 0; round < 200; round++)
        {
            List<Item> layout = Loading.Plan(BigBay, 60000f, new Item[0], RandomItems(random), new List<(Item, Refusal)>());
            longest = Mathf.Max(longest, Drive(layout, random));
        }
        Console.WriteLine($"      slowest of 200 random loads: {longest:0} s");
    }

    public static void Nobody_enters_while_the_door_is_closed()
    {
        Convoy convoy = Line(new[] { New("A", 1000f, 2f, 5f) }, new System.Random(1));
        for (int i = 0; i < 6000; i++) convoy.Step(0.02f);
        Mover mover = convoy.Movers[0];
        True(!mover.Arrived && mover.Nose < convoy.Foot, "waits outside");
        convoy.DoorOpen = true;
        for (int i = 0; i < 2000; i++) convoy.Step(0.02f);
        True(mover.Arrived, "gets in once it opens");
    }

    public static void Losing_a_vehicle_does_not_hold_up_the_rest()
    {
        Convoy convoy = Line(new[] { New("A", 1000f, 2f, 5f), New("B", 1000f, 2f, 5f), New("C", 1000f, 2f, 5f) }, new System.Random(3));
        convoy.DoorOpen = true;
        for (int i = 0; i < 300; i++) convoy.Step(0.02f);
        convoy.Movers.RemoveAt(0);
        for (int i = 0; i < 6000; i++) convoy.Step(0.02f);
        True(convoy.Movers.All(m => m.Arrived), "the others still get in");
    }

    // ---- Finding a way ----

    public static void Routes_go_around_the_aircraft()
    {
        var random = new System.Random(2);
        for (int i = 0; i < 2000; i++)
        {
            var start = new Vector2(Between(random, -80f, 80f), Between(random, -80f, 80f));
            if (InAircraft(start, 1.2f)) continue;
            var entry = new Vector2(0f, Aircraft.Foot - 12f);
            List<Vector2> route = Route.Plan(start, entry, 2.4f, Aircraft, (a, b) => true);
            Equal(entry, route[route.Count - 1]);
            foreach (Vector2 point in Walk(start, route)) True(!InAircraft(point, 1.2f), $"{start} drives through the aircraft at {point}");
        }
    }

    public static void Blocked_sides_are_avoided()
    {
        // A wall along the right side of the aircraft.
        bool Clear(Vector2 a, Vector2 b) => !Walk(a, new List<Vector2> { b }).Any(p => p.x > 11f && p.y > -20f && p.y < 0f);
        var start = new Vector2(5f, 40f);
        List<Vector2> route = Route.Plan(start, new Vector2(0f, -25f), 2.4f, Aircraft, Clear);
        True(route != null && route.Any(p => p.x < 0f), "takes the left side");
        True(Route.Plan(start, new Vector2(0f, -25f), 2.4f, Aircraft, (a, b) => false) == null, "gives up when boxed in");
    }

    // ---- The game's records ----

    public static void Everything_the_mod_hooks_into_exists()
    {
        RuntimeHelpers.RunClassConstructor(typeof(Hidden).TypeHandle);
        Equal("pilot", typeof(PilotPlayerState).GetMethod("UpdateState").GetParameters().Single().Name);
        True(typeof(Spawner).GetMethod("SpawnUnit").GetParameters().Any(p => p.Name == "owner"), "SpawnUnit has an owner");
        Equal(typeof(List<CarriedUnit>), Hidden.CarriedUnits.FieldType);
        Equal(typeof(List<UnitDefinition>), Hidden.CargoUnits.FieldType);
        Equal(typeof(List<Rect>), Hidden.PlacedCargo.FieldType);
        Equal(typeof(int), Hidden.UnitCapacity.FieldType);
        Equal(typeof(float), Hidden.CurrentMass.PropertyType);
        Equal(typeof(int), Hidden.NextWeapon.FieldType);
        Equal(typeof(bool), Hidden.Mobile.FieldType);
        Equal(typeof(bool), Hidden.DropPending.FieldType);
    }

    public static void The_loadout_bit_is_the_one_the_game_uses()
    {
        var aircraft = Create<Aircraft>();
        ulong Dirty() => (ulong)typeof(Mirage.NetworkBehaviour).GetProperty("SyncVarDirtyBits", Any).GetValue(aircraft);
        aircraft.Networkloadout = new Loadout();
        Equal((ulong)typeof(Bay).GetField("LoadoutBit", Any).GetRawConstantValue(), Dirty());
    }

    public static void The_game_centres_the_load_where_vehicles_were_sent()
    {
        var setup = new Setup(BigBay, 60000f);
        List<Item> layout = setup.Load("Truck", "Tank", "Jeep", "Jeep");
        typeof(UnitCargo).GetMethod("RecalcCentering", Any).Invoke(setup.Cargo, null);
        foreach (Item item in layout)
        {
            var position = (Vector3)World.LocalPositions[((CarriedUnit)item.Tag).transform];
            True((new Vector2(position.x, position.z) - item.Slot).magnitude < 0.001f, $"{item.Name}: game {position}, mod {item.Slot}");
        }
        Equal(layout.Sum(i => i.Mass), setup.Cargo.currentMass);
        Equal(4, setup.Station.Ammo);
        Equal(4, setup.Station.FullAmmo);
    }

    public static void An_emptied_bay_can_be_used_again()
    {
        var setup = new Setup(BigBay, 60000f);
        // The game moves past a bay once it is empty, and never comes back.
        Hidden.NextWeapon.SetValue(setup.Station, 1);
        setup.Load("Jeep");
        Equal(0, Hidden.NextWeapon.GetValue(setup.Station));
        Equal(setup.Cargo, setup.Station.GetNextCargo());
    }

    public static void Others_are_told_what_is_aboard()
    {
        var setup = new Setup(BigBay, 60000f);
        Loadout shared = setup.Aircraft.loadout;
        setup.Aircraft.NetworkdroppedCargo = new DroppedCargo { counts = new byte[] { 2 } };
        List<Item> layout = setup.Load("Truck", "Jeep");
        setup.Bay.SyncLoadout(layout);
        Equal(string.Join(" ", layout.Select(i => i.Name)), string.Join(" ", setup.Aircraft.loadout.mounts[0].CargoLoad.CarriedUnits));
        Equal(0, shared.mounts[0].CargoLoad.CarriedUnits.Count);
        Equal((byte)0, setup.Aircraft.NetworkdroppedCargo.counts[0]);
    }

    // ---- Missions ----

    public static void A_vehicle_aboard_is_not_destroyed()
    {
        var trip = new Trip();
        True(!trip.CountsAsDestroyed, "on the ground");
        trip.Board();
        True(!trip.CountsAsDestroyed, "aboard");
        Equal(Unit.UnitState.Returned, trip.Vehicle.unitState);
        GroundVehicle back = trip.Unload();
        Equal("APC-1", back.UniqueName);
        Equal(trip.Saved, back.SavedUnit);
        True(UnitRegistry.TryGetUnit("APC-1", out Unit found) && found == back, "the mission finds it again");
        Equal(0.7f, back.skill);
        Equal(40f, back.partLookup[0].hitPoints);
        Equal(3, back.weaponStations[0].Weapons[0].ammo);
        Equal(3, back.weaponStations[0].Ammo);
        True(!trip.CountsAsDestroyed, "unloaded");
        back.disabled = true;
        True(trip.CountsAsDestroyed, "really destroyed");
    }

    public static void Passengers_die_with_the_aircraft()
    {
        var trip = new Trip();
        trip.Board();
        trip.End(Unit.UnitState.Destroyed);
        True(trip.CountsAsDestroyed, "lost in the crash");
    }

    public static void Passengers_survive_a_return_to_the_hangar()
    {
        var trip = new Trip();
        trip.Board();
        trip.End(Unit.UnitState.Returned);
        True(!trip.CountsAsDestroyed, "exfiltrated");
    }

    // ---- Helpers ----

    private static readonly Footprint Aircraft = new Footprint { Foot = -8f, Front = 12f, HalfWidth = 9f, HalfHull = 2.5f };

    private static bool InAircraft(Vector2 point, float halfWidth) =>
        point.y > Aircraft.Foot && point.y < Aircraft.Front && Mathf.Abs(point.x) < Aircraft.HalfHull + halfWidth - 0.01f;

    private static IEnumerable<Vector2> Walk(Vector2 from, IEnumerable<Vector2> route)
    {
        foreach (Vector2 to in route)
        {
            for (float t = 0f; t <= 1f; t += 0.01f) yield return from + (to - from) * t;
            from = to;
        }
    }

    private static Convoy Line(IEnumerable<Item> order, System.Random random)
    {
        var convoy = new Convoy { Foot = Aircraft.Foot };
        foreach (Item item in order)
        {
            float line = Convoy.WaitingLine(convoy.Foot, item.Length, convoy.Movers.Select(m => m.Item.Length));
            Vector2 start;
            do start = new Vector2(Between(random, -60f, 60f), Between(random, -60f, 60f));
            while (InAircraft(start, item.Width / 2f));
            var mover = new Mover { Item = item, Position = start, Heading = Between(random, -180f, 180f) };
            var entry = new Vector2(item.Slot.x, Mathf.Clamp(start.y - 3f, line - 12f, line - 3f));
            if (start.y > convoy.Foot) entry.y = line - 8f;
            foreach (Vector2 point in Route.Plan(start, entry, item.Width, Aircraft, (a, b) => true)) mover.Route.Enqueue(point);
            convoy.Movers.Add(mover);
        }
        return convoy;
    }

    /// <summary>Returns how long it took.</summary>
    private static float Drive(List<Item> layout, System.Random random)
    {
        const float Step = 0.02f;
        Convoy convoy = Line(Loading.BoardingOrder(layout), random);
        for (float time = 0f; time < 400f; time += Step)
        {
            convoy.DoorOpen = time > 8f;
            Dictionary<Mover, Vector2> before = convoy.Movers.ToDictionary(m => m, m => m.Position);
            convoy.Step(Step);
            foreach (Mover mover in convoy.Movers)
                True((mover.Position - before[mover]).magnitude <= convoy.CruiseSpeed * Step + 0.02f, "no jumps");
            // On the ramp and inside nobody may touch anybody or the walls.
            List<Mover> inside = convoy.Movers.Where(m => m.InLine && m.Nose > convoy.Foot + 0.5f).ToList();
            foreach (Mover a in inside)
            {
                True(convoy.DoorOpen, "door open");
                True(Mathf.Abs(a.Position.x) + a.Item.Width * 0.5f <= BigBay.x * 0.5f + 0.15f, "stays between the walls");
                True(Mathf.Abs(a.Heading) < 12f, $"drives in straight, not at {a.Heading}");
                foreach (Mover b in inside.Where(b => b != a))
                    True(Mathf.Abs(a.Position.x - b.Position.x) > (a.Item.Width + b.Item.Width) * 0.5f - 0.05f
                        || Mathf.Abs(a.Position.y - b.Position.y) > (a.Item.Length + b.Item.Length) * 0.5f - 0.05f, $"{a.Item.Name} touches {b.Item.Name}");
            }
            if (!convoy.Movers.All(m => m.Arrived)) continue;
            foreach (Mover mover in convoy.Movers) True((mover.Position - mover.Item.Slot).magnitude < 0.03f && mover.Heading == 0f, "in its slot");
            return time;
        }
        throw new Exception("Stuck: " + string.Join(", ", convoy.Movers.Where(m => !m.Arrived).Select(m => $"{m.Item.Name} {m.Position} heading {m.Heading} in line {m.InLine}")));
    }

    private static List<Item> RandomItems(System.Random random) => Enumerable.Range(1, random.Next(1, 9)).Select(i =>
        New("V" + i, Between(random, 1000f, 20000f), Between(random, 1.5f, 3.5f), Between(random, 3f, 9f))).ToList();

    private static float Between(System.Random random, float min, float max) => min + (float)random.NextDouble() * (max - min);
    private static Rect Shrink(Rect r) => new Rect(r.x + 0.01f, r.y + 0.01f, r.width - 0.02f, r.height - 0.02f);
    private static Item New(string name, float mass, float width, float length) =>
        new Item { Name = name, Mass = mass, Width = width, Length = length, Height = 2f };

    private static List<Item> Plan(Vector3 bay, float limit, out List<(Item, Refusal)> refused, params Item[] wanted) =>
        Loading.Plan(bay, limit, new Item[0], wanted, refused = new List<(Item, Refusal)>());

    private static string Names(IEnumerable<Item> items) => string.Join(" ", items.Select(i => i.Name).OrderBy(n => n));
    private static string Names(IEnumerable<(Item Item, Refusal Why)> items) => string.Join(", ", items.Select(i => i.Item.Name + " " + i.Why));

    private static T Create<T>() where T : UnityEngine.Object
    {
        var value = (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
        typeof(UnityEngine.Object).GetField("m_CachedPtr", Any).SetValue(value, (IntPtr)1);
        if (value is Mirage.NetworkBehaviour)
            typeof(Mirage.NetworkBehaviour).GetField("_identity", Any).SetValue(value, Create<Mirage.NetworkIdentity>());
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

    /// <summary>A parked aircraft with one empty bay, made of the game's own classes.</summary>
    private sealed class Setup
    {
        private static readonly Dictionary<string, (float Mass, float Width, float Length)> Types = new Dictionary<string, (float, float, float)>
        {
            ["Jeep"] = (2000f, 2f, 3.5f), ["Truck"] = (9000f, 2.5f, 7f), ["Tank"] = (30000f, 3.4f, 8f)
        };

        public readonly Aircraft Aircraft = Create<Aircraft>();
        public readonly UnitCargo Cargo = Create<UnitCargo>();
        public readonly WeaponStation Station;
        public readonly Bay Bay;

        public Setup(Vector3 size, float massLimit)
        {
            var transforms = new Dictionary<object, object>();
            World.Transform = owner =>
            {
                if (transforms.TryGetValue(owner, out object known)) return known;
                World.LocalPositions[transforms[owner] = Create<Transform>()] = Vector3.zero;
                return transforms[owner];
            };
            Aircraft.weaponStations = new List<WeaponStation>();
            Station = new WeaponStation(Aircraft, cargo: true, gearSafety: false, groundSafety: false, sortWeapons: false);
            Station.Weapons.Add(Cargo);
            Hidden.CargoStation.SetValue(Cargo, Station);
            Cargo.SetLimits(new CargoLimits(size, massLimit), Create<UnitPart>());
            var mount = Create<WeaponMount>();
            mount.Cargo = true;
            Aircraft.loadout = new Loadout(new List<Loadout.Mount> { new Loadout.Mount(mount, new CargoLoad()) });
            var set = new HardpointSet();
            var point = new Hardpoint();
            set.hardpoints.Add(point);
            Bay = (Bay)typeof(Bay).GetConstructors(Any).Single().Invoke(new object[] { Aircraft, Cargo, point, set, 0 });
        }

        public List<Item> Load(params string[] names)
        {
            List<Item> layout = Plan(Bay.Size, Bay.MassLimit, out _, names.Select(n => New(n, Types[n].Mass, Types[n].Width, Types[n].Length)).ToArray());
            Equal(names.Length, layout.Count);
            foreach (Item item in layout)
            {
                var definition = Create<VehicleDefinition>();
                definition.jsonKey = item.Name;
                var carried = Create<CarriedUnit>();
                typeof(CarriedUnit).GetField("definition", Any).SetValue(carried, definition);
                item.Tag = carried;
                item.Aboard = true;
            }
            Bay.SetContents(layout);
            return layout;
        }
    }

    /// <summary>One named mission vehicle and one aircraft, watched by the game's own destroy objective.</summary>
    private sealed class Trip
    {
        public readonly SavedVehicle Saved = new SavedVehicle { private_uniqueName = "APC-1", type = "APC" };
        public readonly GroundVehicle Vehicle;
        private readonly Aircraft aircraft = Create<Aircraft>();
        private readonly Manifest manifest = Create<Manifest>();
        private readonly CarriedUnit standIn = Create<CarriedUnit>();
        private readonly VehicleDefinition definition = Create<VehicleDefinition>();

        public Trip()
        {
            Hidden.Names.Clear();
            var thing = Create<GameObject>();
            World.GameObject = _ => thing;
            Vehicle = Spawn();
            Vehicle.UniqueName = "APC-1";
            Vehicle.skill = 0.7f;
            Vehicle.partLookup[0].hitPoints = 40f;
            Vehicle.weaponStations[0].Weapons[0].ammo = 3;
            typeof(Unit).GetProperty("SavedUnit").SetValue(Vehicle, Saved);
            Hidden.Names["APC-1"] = Vehicle;
            typeof(CarriedUnit).GetField("definition", Any).SetValue(standIn, definition);
            typeof(Manifest).GetField("aircraft", Any).SetValue(manifest, aircraft);
            Type passengers = typeof(Manifest).GetField("passengers", Any).FieldType;
            typeof(Manifest).GetField("passengers", Any).SetValue(manifest, Activator.CreateInstance(passengers));
        }

        public bool CountsAsDestroyed => (bool)typeof(NuclearOption.SavedMission.Objectives.DestroyUnitObjective).GetMethod("CheckComplete", Any)
            .Invoke(RuntimeHelpers.GetUninitializedObject(typeof(NuclearOption.SavedMission.Objectives.DestroyUnitObjective)), new object[] { Saved });

        public void Board()
        {
            manifest.Board(Vehicle, standIn);
            // What Unity's Destroy does to references.
            typeof(UnityEngine.Object).GetField("m_CachedPtr", Any).SetValue(Vehicle, IntPtr.Zero);
        }

        public GroundVehicle Unload()
        {
            GroundVehicle spawned = Spawn();
            Mirage.Serialization.Writer<int>.Write = (writer, value) => { };
            World.Coroutine = routine =>
            {
                while (((IEnumerator)routine).MoveNext()) { }
            };
            manifest.Disembark(spawned);
            return spawned;
        }

        public void End(Unit.UnitState state)
        {
            aircraft.unitState = state;
            typeof(Manifest).GetMethod("OnAircraftGone", Any).Invoke(manifest, new object[] { aircraft });
        }

        private GroundVehicle Spawn()
        {
            var vehicle = Create<GroundVehicle>();
            vehicle.definition = definition;
            vehicle.partLookup = new List<UnitPart>();
            vehicle.weaponStations = new List<WeaponStation>();
            vehicle.damageables = new List<DamageablePart>();
            var part = Create<UnitPart>();
            part.parentUnit = vehicle;
            part.hitPoints = 100f;
            foreach (string list in new[] { "damageMaterial", "damageEffects" })
            {
                FieldInfo field = typeof(UnitPart).GetField(list, Any);
                field.SetValue(part, Activator.CreateInstance(field.FieldType));
            }
            part.id = vehicle.RegisterDamageable(part);
            vehicle.partLookup.Add(part);
            var station = new WeaponStation(vehicle, false, false, false, false);
            var weapon = Create<Weapon>();
            weapon.ammo = 8;
            station.Weapons.Add(weapon);
            vehicle.weaponStations.Add(station);
            return vehicle;
        }
    }
}
