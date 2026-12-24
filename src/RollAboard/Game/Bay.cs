using System.Collections.Generic;
using System.Linq;
using NuclearOption.SavedMission;
using RollAboard.Core;
using UnityEngine;

namespace RollAboard.Game
{
    /// <summary>One cargo bay of an aircraft, and the only place that changes what the game thinks is in it.</summary>
    internal sealed class Bay
    {
        /// <summary>Aircraft.loadout in the list of synced fields.</summary>
        private const ulong LoadoutBit = 256;

        public readonly Aircraft Aircraft;
        public readonly UnitCargo Cargo;
        private readonly Hardpoint hardpoint;
        private readonly HardpointSet set;
        private readonly int setIndex;

        private Bay(Aircraft aircraft, UnitCargo cargo, Hardpoint hardpoint, HardpointSet set, int setIndex)
        {
            Aircraft = aircraft;
            Cargo = cargo;
            this.hardpoint = hardpoint;
            this.set = set;
            this.setIndex = setIndex;
        }

        /// <param name="couldHaveOne">The aircraft can carry cargo, but was sent out without its bay.</param>
        public static List<Bay> Find(Aircraft aircraft, out bool couldHaveOne)
        {
            var bays = new List<Bay>();
            couldHaveOne = false;
            HardpointSet[] sets = aircraft.weaponManager.hardpointSets;
            for (int i = 0; i < sets.Length; i++)
            {
                couldHaveOne |= sets[i].weaponOptions.Any(o => o != null && o.Cargo);
                foreach (Hardpoint point in sets[i].hardpoints)
                {
                    GameObject mounted = point.GetSpawnedPrefab();
                    if (mounted != null && mounted.TryGetComponent(out UnitCargo cargo) && cargo.IsAttached())
                        bays.Add(new Bay(aircraft, cargo, point, sets[i], i));
                }
            }
            return bays;
        }

        public Transform Floor => Cargo.transform;
        public Vector3 Size => Cargo.CargoLimits.dimensions;
        public float MassLimit => Cargo.CargoLimits.massLimit;
        /// <summary>The end of the floor, where the ramp starts.</summary>
        public float Edge => Size.z * -0.5f;
        public List<CarriedUnit> Carried => (List<CarriedUnit>)Hidden.CarriedUnits.GetValue(Cargo);

        public bool IsUnloading
        {
            get
            {
                var leaving = (CarriedUnit)Hidden.DeployingUnit.GetValue(Cargo);
                return (bool)Hidden.DropPending.GetValue(Cargo) || (leaving != null && leaving.gameObject.activeSelf);
            }
        }

        private BayDoor Door => hardpoint.bayDoors.Length == 0 ? null : hardpoint.bayDoors[0];
        public bool DoorOpen => Door == null || Door.IsOpen();

        public void OpenDoor(float seconds)
        {
            foreach (BayDoor door in hardpoint.bayDoors)
                if (door != null) door.OpenDoor(seconds);
        }

        /// <summary>Other players' games open the door for a fixed time, so this has to be repeated.</summary>
        public void KeepDoorOpenForOthers()
        {
            if (Hidden.CargoStation.GetValue(Cargo) is WeaponStation station)
                Aircraft.RpcSpringOpenBayDoors(station.Number, (byte)station.Weapons.IndexOf(Cargo));
        }

        /// <summary>How far back the open ramp reaches, in bay coordinates.</summary>
        public float FindRampFoot(float floorHeight)
        {
            float foot = Edge - Mathf.Max(3f, floorHeight * 2.5f);
            if (!(Door is CargoRamp ramp) || !(Hidden.RampPart.GetValue(ramp) is AeroPart part) || part == null) return foot;
            float furthest = float.MaxValue;
            foreach (MeshFilter filter in part.GetComponentsInChildren<MeshFilter>())
            {
                if (filter.sharedMesh == null || !filter.TryGetComponent(out MeshRenderer renderer) || !renderer.enabled) continue;
                Bounds bounds = filter.sharedMesh.bounds;
                for (int corner = 0; corner < 8; corner++)
                {
                    var side = new Vector3((corner & 1) == 0 ? -1f : 1f, (corner & 2) == 0 ? -1f : 1f, (corner & 4) == 0 ? -1f : 1f);
                    Vector3 point = Floor.InverseTransformPoint(filter.transform.TransformPoint(bounds.center + Vector3.Scale(bounds.extents, side)));
                    if (point.y < 0.3f) furthest = Mathf.Min(furthest, point.z);
                }
            }
            return furthest > Edge - 0.8f ? foot : Mathf.Max(furthest, Edge - 9f);
        }

        /// <summary>The same stand-in the game puts in the bay for vehicles loaded at an airfield.</summary>
        public CarriedUnit CreateStandIn(UnitDefinition definition, Vector2 slot)
        {
            var standIn = new GameObject(definition.unitName);
            standIn.transform.SetParent(Floor);
            standIn.transform.SetLocalPositionAndRotation(SlotPosition(definition, slot), Quaternion.identity);
            CarriedUnit carried = standIn.AddComponent<CarriedUnit>();
            carried.Initialize(definition, (UnitPart)Hidden.CargoPart.GetValue(Cargo), Cargo);
            return carried;
        }

        public static Vector3 SlotPosition(UnitDefinition definition, Vector2 slot) => new Vector3(slot.x, definition.spawnOffset.y, slot.y);

        /// <summary>Makes the game's records match <paramref name="aboard"/>, in packing order.</summary>
        public void SetContents(IReadOnlyList<Item> aboard)
        {
            Hidden.CarriedUnits.SetValue(Cargo, aboard.Select(i => (CarriedUnit)i.Tag).ToList());
            Hidden.CargoUnits.SetValue(Cargo, aboard.Select(i => ((CarriedUnit)i.Tag).GetDefinition()).ToList());
            Hidden.PlacedCargo.SetValue(Cargo, aboard.Select(i => i.Rect).ToList());
            Hidden.CurrentMass.SetValue(Cargo, aboard.Sum(i => i.Mass));
            Hidden.UnitCapacity.SetValue(Cargo, aboard.Count);
            Cargo.ammo = aboard.Count;
            if (aboard.Count > 0)
            {
                Cargo.centeringOffset = new Vector2(Size.x - aboard.Max(i => i.Rect.xMax), Size.z - aboard.Max(i => i.Rect.yMax)) * 0.5f;
                Cargo.shownDefinition = ((CarriedUnit)aboard.OrderBy(i => i.Slot.y).First().Tag).GetDefinition();
            }
            if (!(Hidden.CargoStation.GetValue(Cargo) is WeaponStation station)) return;
            // The game never looks back at a bay that was emptied before.
            Hidden.NextWeapon.SetValue(station, 0);
            station.AccountAmmo();
            station.Updated();
        }

        /// <summary>
        /// Writes the contents into the aircraft's loadout. That is what other players' games build the bay from.
        /// Set directly, because the property would make this game replace all weapons too.
        /// </summary>
        public void SyncLoadout(IReadOnlyList<Item> aboard)
        {
            // All bays in a set share one entry.
            if (set.hardpoints.Count != 1 || Aircraft.loadout == null || setIndex >= Aircraft.loadout.mounts.Count) return;
            Loadout.Mount mount = Aircraft.loadout.mounts[setIndex];
            if (mount.MountType != MountType.Cargo) return;
            // A copy, because the current one can be the aircraft type's shared default.
            Loadout loadout = Aircraft.loadout.Clone();
            loadout.mounts[setIndex] = new Loadout.Mount(mount.WeaponMount,
                new CargoLoad(aboard.Select(i => ((CarriedUnit)i.Tag).GetDefinition().jsonKey).ToList()));
            Aircraft.loadout = loadout;
            Aircraft.SetDirtyBit(LoadoutBit);

            // Drops from before are already missing from the new list.
            byte[] dropped = Aircraft.NetworkdroppedCargo.counts;
            if (dropped == null || !(Hidden.CargoStation.GetValue(Cargo) is WeaponStation station)) return;
            int index = station.Weapons.IndexOf(Cargo);
            if (index >= 0 && index < dropped.Length) dropped[index] = 0;
        }
    }
}
