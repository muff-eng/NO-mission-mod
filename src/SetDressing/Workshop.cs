using System;
using System.Collections.Generic;
using System.Linq;
using Mirage;
using NuclearOption.MissionEditorScripts;
using NuclearOption.SavedMission;
using UnityEngine;

namespace SetDressing
{
    /// <summary>
    /// Makes the objects. A prop's prefab is an empty piece of the game's scenery, which gets its model when it is placed.
    /// Models are made once per unit and weapon, the first time one is needed.
    /// </summary>
    internal static class Workshop
    {
        private static readonly Dictionary<UnitDefinition, Model> Models = new Dictionary<UnitDefinition, Model>();
        private static readonly Dictionary<WeaponMount, WeaponModel> Weapons = new Dictionary<WeaponMount, WeaponModel>();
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

        public static Model Model(UnitDefinition source)
        {
            if (Models.TryGetValue(source, out Model model) && model.Object != null) return model;
            GameObject copy = UnityEngine.Object.Instantiate(source.unitPrefab, Shelf, false);
            copy.name = "Model";
            copy.transform.localPosition = Vector3.zero;
            copy.transform.localRotation = source is AircraftDefinition aircraft ? Quaternion.Euler(aircraft.restRotation) : Quaternion.identity;
            RestPose.Apply(copy, source.spawnOffset.y);
            model = new Model { Object = copy, Racks = Rack.Find(copy) };
            Strip.Apply(copy);
            copy.SetActive(true);
            return Models[source] = model;
        }

        public static WeaponModel Model(WeaponMount weapon)
        {
            if (Weapons.TryGetValue(weapon, out WeaponModel model) && model.Object != null) return model;
            GameObject copy = UnityEngine.Object.Instantiate(weapon.prefab, Shelf, false);
            RestPose.Apply(copy, 0f);
            model = new WeaponModel { Object = copy };
            if (copy.TryGetComponent(out ColorableMount paint))
            {
                Transform[] parts = Rack.Parts(copy);
                model.Skins = RestPose.Get<Renderer[]>(paint, "skinnableRenderers").Select(r => Rack.Number(parts, r)).ToArray();
                model.Tinted = RestPose.Get<Renderer[]>(paint, "colorableRenderers").Select(r => Rack.Number(parts, r)).ToArray();
            }
            Strip.Apply(copy);
            return Weapons[weapon] = model;
        }
    }

    internal sealed class Model
    {
        public GameObject Object;
        public List<Rack> Racks;
    }

    internal sealed class WeaponModel
    {
        public GameObject Object;
        public int[] Skins = Array.Empty<int>(), Tinted = Array.Empty<int>();
    }

    /// <summary>Puts the model on a prop the moment it appears, and dresses it as picked in the mission editor.</summary>
    internal sealed class PropModel : MonoBehaviour
    {
        private readonly List<GameObject> weapons = new List<GameObject>();
        private Prop prop;
        private List<Rack> racks;
        private Transform[] parts;
        private Renderer[] body;
        private int changes;

        private void Awake()
        {
            Prop found = Catalog.Find(GetComponent<Unit>().definition);
            if (found == null) return;
            try
            {
                Model model = Workshop.Model(found.Source);
                GameObject copy = Instantiate(model.Object, transform, false);
                racks = model.Racks;
                parts = Rack.Parts(copy);
                body = copy.GetComponentsInChildren<Renderer>(true);
                prop = found;
            }
            catch (Exception exception)
            {
                Plugin.Log.LogError($"Couldn't make a prop of {found.Source.unitName}. {exception}");
            }
        }

        /// <summary>By now the game has said which unit of the mission this is.</summary>
        private void Start()
        {
            // The editor's ghosts of other spawn points have their own paint.
            if (!TryGetComponent<AlternativeSpawnPointHandle>(out _)) Refresh();
        }

        public static void Refresh(IEnumerable<SavedUnit> props)
        {
            foreach (SavedUnit saved in props)
                if (saved.Unit != null && saved.Unit.TryGetComponent(out PropModel model)) model.Refresh();
        }

        /// <summary>The weapon picked for a hardpoint set, or null if there is none or the mission can't have it.</summary>
        public static WeaponMount Weapon(SavedUnit saved, int set)
        {
            string key = Look.Weapon(saved, set);
            return key != null && Encyclopedia.WeaponLookup.TryGetValue(key, out WeaponMount weapon) && !weapon.Cargo && weapon.IsAllowed(MissionManager.AllowEventContent) ? weapon : null;
        }

        private void Refresh()
        {
            if (!(prop?.Source is AircraftDefinition aircraft)) return;
            try
            {
                SavedUnit saved = Saved(GetComponent<Unit>());
                var skins = new List<Renderer>(body);
                var tinted = new List<Renderer>();
                foreach (GameObject weapon in weapons)
                {
                    weapon.SetActive(false);
                    Destroy(weapon);
                }
                weapons.Clear();
                foreach (Rack rack in racks) Arm(rack, Weapon(saved, rack.Set), skins, tinted);

                int change = ++changes;
                if (prop.Livery < 0 || GameManager.IsHeadless) return;
                Paint.Apply(aircraft, Look.Livery(saved) ?? prop.DefaultLivery, prop.DefaultLivery, () => this != null && change == changes, skins, tinted).Forget();
            }
            catch (Exception exception)
            {
                Plugin.Log.LogError($"Couldn't dress a prop of {aircraft.unitName}. {exception}");
            }
        }

        private void Arm(Rack rack, WeaponMount weapon, List<Renderer> skins, List<Renderer> tinted)
        {
            Show(rack.Plug, weapon == null);
            int pylon = Rack.Pick(rack.Pylons, weapon);
            for (int i = 0; i < rack.Pylons.Length; i++) if (i != pylon) Show(rack.Pylons[i].Part, false);
            if (pylon >= 0) Show(rack.Pylons[pylon].Part, true);
            if (weapon == null || weapon.prefab == null || rack.Point < 0) return;

            WeaponModel model = Workshop.Model(weapon);
            GameObject copy = Instantiate(model.Object, parts[rack.Point], false);
            weapons.Add(copy);
            Transform[] pieces = Rack.Parts(copy);
            skins.AddRange(model.Skins.Where(i => i >= 0).Select(i => pieces[i].GetComponent<Renderer>()));
            tinted.AddRange(model.Tinted.Where(i => i >= 0).Select(i => pieces[i].GetComponent<Renderer>()));
        }

        private void Show(int part, bool visible)
        {
            if (part >= 0 && parts[part].TryGetComponent(out Renderer renderer)) renderer.enabled = visible;
        }

        /// <summary>Other players' games don't link the two, but they have the mission and the unit's name.</summary>
        private static SavedUnit Saved(Unit unit)
        {
            if (unit.SavedUnit != null) return unit.SavedUnit;
            return string.IsNullOrEmpty(unit.UniqueName) ? null : MissionManager.CurrentMission?.scenery.Find(s => s.UniqueName == unit.UniqueName);
        }
    }
}
