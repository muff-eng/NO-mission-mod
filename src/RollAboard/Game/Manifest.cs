using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NuclearOption.SavedMission;
using UnityEngine;

namespace RollAboard.Game
{
    /// <summary>
    /// Remembers who the vehicles aboard are. The game only stores their type, so without this
    /// they would drive out as new vehicles: repaired, rearmed and unknown to the mission.
    /// </summary>
    internal sealed class Manifest : MonoBehaviour
    {
        private sealed class Passenger
        {
            public CarriedUnit StandIn;
            public Unit Original;
            public string Name;
            public SavedUnit Saved;
            public Condition Condition;
        }

        private readonly List<Passenger> passengers = new List<Passenger>();
        private Aircraft aircraft;

        public static Manifest Of(Aircraft aircraft)
        {
            if (aircraft.TryGetComponent(out Manifest manifest)) return manifest;
            manifest = aircraft.gameObject.AddComponent<Manifest>();
            manifest.aircraft = aircraft;
            aircraft.onDisableUnit += manifest.OnAircraftGone;
            return manifest;
        }

        /// <summary>Takes a vehicle off the map. The mission sees it as away, not as destroyed.</summary>
        public void Board(GroundVehicle vehicle, CarriedUnit standIn)
        {
            string name = vehicle.UniqueName;
            passengers.Add(new Passenger
            {
                StandIn = standIn,
                Original = vehicle,
                Name = name,
                Saved = vehicle.SavedUnit,
                Condition = new Condition(vehicle)
            });
            if (!string.IsNullOrEmpty(name)) Hidden.Names.Remove(name);

            // The same steps the game takes when a ship stores a vehicle.
            vehicle.NetworkunitState = Unit.UnitState.Returned;
            vehicle.Networkdisabled = true;
            foreach (Renderer renderer in vehicle.GetComponentsInChildren<Renderer>()) renderer.enabled = false;
            Destroy(vehicle.gameObject, 0.5f);
        }

        /// <summary>Called when the game has unloaded a vehicle from this aircraft.</summary>
        public void Disembark(Unit unit)
        {
            // The game switches the stand-in off right before it spawns the real one.
            Passenger passenger = passengers.FirstOrDefault(p =>
                p.StandIn != null && !p.StandIn.gameObject.activeSelf && p.StandIn.GetDefinition() == unit.definition);
            if (passenger == null) return;
            passengers.Remove(passenger);
            if (!string.IsNullOrEmpty(passenger.Name))
            {
                unit.NetworkUniqueName = passenger.Name;
                Hidden.Names[passenger.Name] = unit;
            }
            if (passenger.Saved != null) unit.LinkSavedUnit(passenger.Saved);
            unit.StartCoroutine(passenger.Condition.Restore(unit));
        }

        private void OnAircraftGone(Unit _)
        {
            aircraft.onDisableUnit -= OnAircraftGone;
            // Back in the hangar: they got out. Anything else: they went down with the aircraft.
            if (aircraft.unitState != Unit.UnitState.Returned)
                foreach (Passenger lost in passengers.Where(p => !string.IsNullOrEmpty(p.Name))) Hidden.Names[lost.Name] = lost.Original;
            passengers.Clear();
        }
    }

    /// <summary>Damage and ammunition of a vehicle.</summary>
    internal sealed class Condition
    {
        private readonly float[] hitPoints;
        private readonly int[][] ammo;
        private readonly float? skill;

        public Condition(Unit unit)
        {
            hitPoints = unit.partLookup.Select(p => p.hitPoints).ToArray();
            ammo = unit.weaponStations.Select(s => s.Weapons.Select(w => w == null ? 0 : w.ammo).ToArray()).ToArray();
            skill = (unit as GroundVehicle)?.skill;
        }

        public IEnumerator Restore(Unit unit)
        {
            if (skill.HasValue && unit is GroundVehicle vehicle) vehicle.skill = skill.Value;
            // Turrets need a moment to report their weapons.
            for (float waited = 0f; waited < 3f && unit.weaponStations.Count < ammo.Length; waited += Time.deltaTime) yield return null;
            yield return new WaitForSeconds(0.5f);
            if (unit.disabled) yield break;

            for (int i = 0; i < hitPoints.Length && i < unit.partLookup.Count; i++)
            {
                float damage = unit.partLookup[i].hitPoints - hitPoints[i];
                if (damage > 0.5f) unit.RpcDamage(unit.partLookup[i].id, new DamageInfo(damage, 0f, 0f, 0f));
            }
            for (int i = 0; i < ammo.Length && i < unit.weaponStations.Count; i++)
            {
                WeaponStation station = unit.weaponStations[i];
                if (station.Weapons.Count != ammo[i].Length) continue;
                for (int j = 0; j < ammo[i].Length; j++)
                {
                    if (station.Weapons[j] is Gun gun) gun.RebuildAmmoState(ammo[i][j]);
                    else if (station.Weapons[j] != null) station.Weapons[j].ammo = ammo[i][j];
                }
                station.AccountAmmo();
                station.Updated();
                unit.SendRpcSyncAmmoCount(i);
            }
        }
    }
}
