using System.Collections.Generic;
using System.Linq;
using RollAboard.Core;
using UnityEngine;

namespace RollAboard.Game
{
    /// <summary>One loading run, from opening the door to closing it. Lives on the aircraft while it lasts.</summary>
    internal sealed class Boarding : MonoBehaviour
    {
        private const float MaxSpeed = 1.5f, MaxFloorHeight = 4f, MaxDrift = 2.5f, SelectedRange = 400f;
        private const float DoorTimeout = 20f, DoorSettleTime = 1.5f, ShiftSpeed = 1.2f;

        private Bay bay;
        private Terrain terrain;
        private readonly Convoy convoy = new Convoy();
        private readonly Dictionary<Mover, Handover> vehicles = new Dictionary<Mover, Handover>();
        private readonly Dictionary<Mover, float> heights = new Dictionary<Mover, float>();
        /// <summary>Everybody who is or will be aboard, in packing order.</summary>
        private List<Item> layout;
        private int expected, boarded;
        private float started, doorOpened = -1f, doorReminder;
        private bool stopping, settled;

        private Aircraft Aircraft => bay.Aircraft;

        /// <summary>The key was pressed: start loading, or call it off.</summary>
        public static void Toggle(Aircraft aircraft)
        {
            if (aircraft.TryGetComponent(out Boarding running))
            {
                running.Stop("Loading stopped");
                return;
            }
            string problem = TryStart(aircraft);
            if (problem != null) Say(problem);
        }

        private static string TryStart(Aircraft aircraft)
        {
            if (!aircraft.IsServer) return "Loading vehicles only works in single player or as host";
            List<Bay> bays = Bay.Find(aircraft, out bool couldHaveOne);
            if (bays.Count == 0)
                return couldHaveOne ? "Pick the cargo bay in your loadout first. It can be empty" : "This aircraft has no cargo bay";
            if (!aircraft.IsLanded() || aircraft.speed > MaxSpeed) return "Land and stop to load vehicles";
            if (bays.Any(b => b.IsUnloading)) return "Still unloading";

            List<GroundVehicle> wanted = FindVehicles(aircraft, out bool selected);
            if (wanted.Count == 0) return $"No friendly vehicles within {Plugin.SearchRadius.Value:0} m";

            var refused = new List<(Item, Refusal)>();
            foreach (Bay bay in bays)
            {
                refused.Clear();
                var terrain = new Terrain(bay.Floor);
                if (-terrain.ParkedHeight > MaxFloorHeight) return "Land and stop to load vehicles";
                if (!TryPlan(bay, terrain, wanted, refused, out List<Item> layout, out List<Mover> movers)) continue;
                aircraft.gameObject.AddComponent<Boarding>().Begin(bay, terrain, layout, movers);
                if (selected) foreach ((Item item, Refusal why) in refused.Take(3)) Say(Explain(item, why, bay));
                return null;
            }
            Bay last = bays[bays.Count - 1];
            foreach ((Item item, Refusal why) in refused.Take(3).Skip(1)) Say(Explain(item, why, last));
            return Explain(refused[0].Item1, refused[0].Item2, last);
        }

        /// <summary>The selected friendly vehicles, or everything nearby when none are selected. Closest first.</summary>
        private static List<GroundVehicle> FindVehicles(Aircraft aircraft, out bool selected)
        {
            Vector3 here = aircraft.transform.position;
            float Distance(GroundVehicle v) => (v.transform.position - here).magnitude;
            bool Usable(GroundVehicle v) => !v.disabled && v.NetworkHQ == aircraft.NetworkHQ && v.definition.mass > 0f
                && !v.IsSlung() && (bool)Hidden.Mobile.GetValue(v);

            List<GroundVehicle> found = aircraft.weaponManager.GetTargetList().OfType<GroundVehicle>()
                .Where(v => v != null && Usable(v) && Distance(v) < SelectedRange).ToList();
            selected = found.Count > 0;
            if (!selected)
                found = UnitRegistry.allUnits.OfType<GroundVehicle>()
                    .Where(v => v != null && Usable(v) && Distance(v) < Plugin.SearchRadius.Value).ToList();
            return found.OrderBy(Distance).ToList();
        }

        private static bool TryPlan(Bay bay, Terrain terrain, List<GroundVehicle> wanted, List<(Item, Refusal)> refused,
            out List<Item> layout, out List<Mover> movers)
        {
            List<Item> aboard = ItemsAboard(bay);
            List<Item> candidates = wanted.Select(v => Describe(v.definition, v)).ToList();
            var noPath = new List<Item>();
            float foot = bay.FindRampFoot(-terrain.ParkedHeight);
            Footprint footprint = Measure(bay, terrain, foot);
            while (true)
            {
                refused.Clear();
                refused.AddRange(noPath.Select(i => (i, Refusal.NoPath)));
                layout = Loading.Plan(bay.Size, bay.MassLimit, aboard, candidates.Except(noPath), refused);
                movers = new List<Mover>();
                Item stuck = null;
                foreach (Item item in Loading.BoardingOrder(layout))
                {
                    var vehicle = (GroundVehicle)item.Tag;
                    var mover = new Mover
                    {
                        Item = item,
                        Position = terrain.ToLocal(vehicle.transform.position),
                        Heading = terrain.ToLocalHeading(vehicle.transform)
                    };
                    float line = Convoy.WaitingLine(foot, item.Length, movers.Select(m => m.Item.Length));
                    // Join the line close to where it already is.
                    var entry = new Vector2(item.Slot.x, Mathf.Clamp(mover.Position.y - 3f, line - 12f, line - 3f));
                    if (mover.Position.y > foot) entry.y = line - 8f;
                    float height = vehicle.transform.position.y - vehicle.definition.spawnOffset.y;
                    var groundAt = new Dictionary<Vector2, float> { [mover.Position] = height };
                    List<Vector2> route = Route.Plan(mover.Position, entry, item.Width, footprint, (from, to) =>
                    {
                        float ground = groundAt[from];
                        bool clear = terrain.IsClear(from, to, item.Width, ref ground);
                        groundAt[to] = ground;
                        return clear;
                    });
                    if (route == null)
                    {
                        stuck = item;
                        break;
                    }
                    foreach (Vector2 point in route) mover.Route.Enqueue(point);
                    movers.Add(mover);
                }
                if (stuck == null) break;
                noPath.Add(stuck);
            }
            return movers.Count > 0;
        }

        private static List<Item> ItemsAboard(Bay bay) => bay.Carried.Where(c => c != null)
            .OrderByDescending(c => c.transform.localPosition.z).Select(c =>
            {
                Item item = Describe(c.GetDefinition(), c);
                item.Aboard = true;
                return item;
            }).ToList();

        private static Item Describe(UnitDefinition definition, object tag) => new Item
        {
            Name = definition.unitName,
            Mass = definition.mass,
            Width = definition.width,
            Length = definition.length,
            Height = definition.height,
            Tag = tag
        };

        private static Footprint Measure(Bay bay, Terrain terrain, float foot)
        {
            UnitDefinition definition = bay.Aircraft.definition;
            Vector2 middle = terrain.ToLocal(bay.Aircraft.transform.position);
            return new Footprint
            {
                Foot = foot,
                Front = middle.y + definition.length * 0.5f,
                HalfWidth = definition.width * 0.5f,
                HalfHull = bay.Size.x * 0.5f + 1.5f
            };
        }

        private static string Explain(Item item, Refusal why, Bay bay)
        {
            switch (why)
            {
                case Refusal.TooHeavy:
                    return $"{item.Name} is too heavy: {UnitConverter.WeightReading(item.Mass)}, limit {UnitConverter.WeightReading(bay.MassLimit)}";
                case Refusal.OverWeightLimit: return $"{item.Name} would put us over the {UnitConverter.WeightReading(bay.MassLimit)} limit";
                case Refusal.TooBig: return $"{item.Name} is too big for the bay";
                case Refusal.NoRoom: return $"No room left for {item.Name}";
                default: return $"{item.Name} has no clear way to the ramp";
            }
        }

        private static void Say(string text, float seconds = 5f)
        {
            if (SceneSingleton<AircraftActionsReport>.i != null) SceneSingleton<AircraftActionsReport>.i.ReportText(text, seconds);
        }

        private void Begin(Bay bay, Terrain terrain, List<Item> layout, List<Mover> movers)
        {
            this.bay = bay;
            this.terrain = terrain;
            this.layout = layout;
            expected = bay.Carried.Count;
            started = Time.time;
            convoy.CruiseSpeed = Plugin.DriveSpeed.Value / 3.6f;
            convoy.Foot = bay.FindRampFoot(-terrain.ParkedHeight);
            convoy.Movers.AddRange(movers);
            foreach (Mover mover in movers)
            {
                var vehicle = (GroundVehicle)mover.Item.Tag;
                heights[mover] = vehicle.transform.position.y - vehicle.definition.spawnOffset.y;
                vehicles[mover] = new Handover(vehicle);
            }
            bay.OpenDoor(3600f);
            Say(movers.Count == 1 ? $"{movers[0].Item.Name} coming aboard" : $"{movers.Count} vehicles coming aboard");
        }

        private void Update()
        {
            if (bay == null) return;
            if (bay.Cargo == null || Aircraft == null || Aircraft.disabled || !bay.Cargo.IsAttached())
            {
                Destroy(this);
                return;
            }
            if (!stopping)
            {
                if (bay.Carried.Count != expected || bay.IsUnloading) Stop("Loading stopped");
                else if (!Aircraft.IsLanded() || terrain.Moved(bay.Floor) > MaxDrift) Stop("Loading stopped: the aircraft moved");
            }
            // Destroyed on the way, or not inside yet when the aircraft lifts off.
            bool flying = !Aircraft.IsLanded();
            foreach (Mover lost in convoy.Movers.Where(m => !m.Arrived && (vehicles[m].Lost || (flying && m.Position.y < bay.Edge))).ToList()) Remove(lost);

            WatchDoor();
            convoy.Step(Mathf.Min(Time.deltaTime, 0.1f));
            foreach (Mover mover in convoy.Movers.Where(m => !m.Item.Aboard).ToList())
            {
                Place(mover);
                if (mover.Arrived) Stow(mover);
            }
            if (!settled && convoy.Movers.All(m => m.Item.Aboard)) Settle();
            if (ShiftCargo() && settled) Destroy(this);
        }

        private void WatchDoor()
        {
            if (settled) return;
            if (Time.time > doorReminder)
            {
                doorReminder = Time.time + 4f;
                bay.KeepDoorOpenForOthers();
            }
            if (convoy.DoorOpen) return;
            if (!bay.DoorOpen)
            {
                if (Time.time - started > DoorTimeout && !stopping) Stop("The cargo door won't open");
                return;
            }
            if (doorOpened < 0f) doorOpened = Time.time;
            if (Time.time - doorOpened < DoorSettleTime) return;
            convoy.Foot = bay.FindRampFoot(-terrain.ParkedHeight);
            convoy.DoorOpen = true;
        }

        /// <summary>Puts the vehicle on the ground, the ramp or the bay floor, tilted to match.</summary>
        private void Place(Mover mover)
        {
            Handover handover = vehicles[mover];
            Vector2 reach = mover.Forward * (mover.Item.Length * 0.35f);
            Vector3 front = Surface(mover, mover.Position + reach, out Vector3 frontUp);
            Vector3 rear = Surface(mover, mover.Position - reach, out Vector3 rearUp);
            Vector3 up = (frontUp + rearUp).normalized;
            Quaternion rotation = Quaternion.LookRotation(front - rear, up);
            Vector3 position = (front + rear) * 0.5f;
            heights[mover] = position.y;
            position += rotation * Vector3.up * handover.Vehicle.definition.spawnOffset.y;

            // Takes the edge off bumps, and off the moment of taking over.
            float blend = 1f - Mathf.Exp(-12f * Time.deltaTime);
            Transform current = handover.Vehicle.transform;
            position.y = Mathf.Lerp(current.position.y, position.y, blend);
            handover.Move(position, Quaternion.Slerp(current.rotation, rotation, blend), mover.Speed);
        }

        private Vector3 Surface(Mover mover, Vector2 at, out Vector3 up)
        {
            float foot = convoy.Foot;
            // Still driving around, or not at the ramp yet: ordinary ground.
            if (!mover.InLine || at.y <= foot)
            {
                terrain.TryGround(at, heights[mover], out Vector3 ground, out up);
                return ground;
            }
            up = bay.Floor.up;
            if (at.y >= bay.Edge) return bay.Floor.TransformPoint(at.x, 0f, at.y);
            terrain.TryGround(new Vector2(at.x, foot), heights[mover], out Vector3 bottom, out _);
            return Vector3.Lerp(bottom, bay.Floor.TransformPoint(at.x, 0f, bay.Edge), (at.y - foot) / (bay.Edge - foot));
        }

        private void Stow(Mover mover)
        {
            GroundVehicle vehicle = vehicles[mover].Vehicle;
            // Whatever was dropped in the meantime is gone.
            layout.RemoveAll(i => i.Aboard && !bay.Carried.Contains((CarriedUnit)i.Tag));
            CarriedUnit standIn = bay.CreateStandIn(vehicle.definition, mover.Item.Slot);
            Manifest.Of(Aircraft).Board(vehicle, standIn);
            mover.Item.Tag = standIn;
            mover.Item.Aboard = true;
            boarded++;
            bay.SetContents(layout.Where(i => i.Aboard).ToList());
            expected = bay.Carried.Count;
        }

        /// <summary>Those not on the ramp yet stay behind. The rest finishes getting in.</summary>
        private void Stop(string reason)
        {
            if (stopping || settled) return;
            stopping = true;
            Say(reason);
            foreach (Mover mover in convoy.Movers.Where(m => !m.Arrived && !(m.InLine && m.Nose > convoy.Foot)).ToList()) Remove(mover);
        }

        private void Remove(Mover mover)
        {
            vehicles[mover].Release();
            vehicles.Remove(mover);
            convoy.Movers.Remove(mover);
        }

        private void Settle()
        {
            settled = true;
            List<Item> aboard = bay.Carried.Count == expected && layout.All(i => i.Aboard)
                ? layout
                : Loading.Plan(bay.Size, bay.MassLimit, ItemsAboard(bay), Enumerable.Empty<Item>(), new List<(Item, Refusal)>());
            layout = aboard;
            bay.SetContents(aboard);
            if (boarded > 0)
            {
                bay.SyncLoadout(aboard);
                Aircraft.StartCoroutine(ResendAmmo(Aircraft));
                Say($"{boarded} loaded, {UnitConverter.WeightReading(bay.Cargo.currentMass)} of {UnitConverter.WeightReading(bay.MassLimit)}");
            }
            bay.OpenDoor(3f);
        }

        /// <summary>Other players' games refill all weapons when the loadout changes, so tell them the real numbers.</summary>
        private static System.Collections.IEnumerator ResendAmmo(Aircraft aircraft)
        {
            yield return new WaitForSeconds(1.5f);
            for (int i = 0; i < aircraft.weaponStations.Count; i++) aircraft.SendRpcSyncAmmoCount(i);
        }

        /// <summary>Slides those already aboard to their new places. Returns true when all are there.</summary>
        private bool ShiftCargo()
        {
            bool done = true;
            foreach (Item item in layout)
            {
                if (!item.Aboard || !(item.Tag is CarriedUnit carried) || carried == null || !bay.Carried.Contains(carried)) continue;
                Vector3 goal = Bay.SlotPosition(carried.GetDefinition(), item.Slot);
                carried.transform.localPosition = Vector3.MoveTowards(carried.transform.localPosition, goal, ShiftSpeed * Time.deltaTime);
                done &= carried.transform.localPosition == goal;
            }
            return done;
        }

        private void OnDestroy()
        {
            foreach (Handover handover in vehicles.Values) handover.Release();
            if (bay != null && bay.Cargo != null && !settled) bay.OpenDoor(3f);
        }
    }
}
