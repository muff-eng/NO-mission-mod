using System;
using System.Collections.Generic;
using System.Linq;
using NuclearOption.MissionEditorScripts;
using NuclearOption.SavedMission;
using TMPro;
using UnityEngine;

namespace SetDressing
{
    /// <summary>The editor's own panel for aircraft, shown for aircraft props with only the livery and weapons left on it.</summary>
    internal static class LookPanel
    {
        /// <summary>Everything on the game's panel that a prop has no use for.</summary>
        internal static readonly string[] Unused =
        {
            "playerControlledToggle", "playerControlledToggleDifferentValue", "priorityHolder", "priorityInput", "playerControlledWarning",
            "altitudeValue", "airspeedSlider", "airspeedHandleLabel", "airspeedDifferentValue", "skillSlider", "skillLabel", "braverySlider", "braveryLabel",
            "fuelSlider", "fuelLabel", "typeDifferentValueLivery", "liveryDifferentFactionWarning", "typeDifferentValueWeapons",
        };

        private static SceneryOptions owner;
        private static GameObject panel;

        public static void Close(SceneryOptions options)
        {
            if (!ReferenceEquals(owner, options)) return;
            owner = null;
            if (panel == null) return;
            panel.SetActive(false);
            UnityEngine.Object.Destroy(panel);
            panel = null;
        }

        public static void Open(SceneryOptions options, UnitPanel menu, IReadOnlyList<SavedUnit> selected)
        {
            Close(owner);
            Prop prop = selected.Count == 0 ? null : Find(selected[0]);
            if (!(prop?.Source is AircraftDefinition aircraft) || selected.Any(s => Find(s)?.Source != aircraft)) return;

            // The selection changes in place, and the callbacks below must keep to the units they were made for.
            List<SavedUnit> props = selected.ToList();
            AircraftOptions copy = UnityEngine.Object.Instantiate(RestPose.Get<AircraftOptions>(menu, "aircraftOptions"), options.transform.parent);
            owner = options;
            panel = copy.gameObject;
            var livery = RestPose.Get<TMP_Dropdown>(copy, "liverySelection");
            var loadout = RestPose.Get<RectTransform>(copy, "loadoutPanel");
            foreach (string field in Unused) Hide(RestPose.Get<object>(copy, field), copy.transform, livery.transform, loadout);
            FillLiveries(livery, props, aircraft);
            FillWeapons(RestPose.Get<WeaponSelector>(copy, "weaponSelectorPrefab"), loadout, props, aircraft);
        }

        private static Prop Find(SavedUnit saved) => saved.Unit == null ? null : Catalog.Find(saved.Unit.definition);

        /// <summary>Hides a field together with its row, as long as that row holds nothing that has to stay.</summary>
        private static void Hide(object field, Transform top, params Transform[] keep)
        {
            Transform part = field is GameObject thing ? (thing == null ? null : thing.transform) : field is Component component && component != null ? component.transform : null;
            if (part == null || !part.IsChildOf(top) || part == top || keep.Any(k => k.IsChildOf(part))) return;
            while (part.parent != top && !keep.Any(k => k.IsChildOf(part.parent))) part = part.parent;
            part.gameObject.SetActive(false);
        }

        private static void FillLiveries(TMP_Dropdown dropdown, List<SavedUnit> props, AircraftDefinition aircraft)
        {
            var options = new List<(LiveryKey key, string label)>();
            LoadoutSelector.GetLiveryOptions(options, aircraft, null, true);
            dropdown.ClearOptions();
            dropdown.AddOptions(options.Select(o => o.label).ToList());
            List<LiveryKey> current = props.Select(p => Look.Livery(p) ?? Find(p).DefaultLivery).Distinct().ToList();
            dropdown.SetValueWithoutNotify(current.Count == 1 ? options.FindIndex(o => o.key.Equals(current[0])) : -1);
            dropdown.RefreshShownValue();
            dropdown.onValueChanged.AddListener(index =>
            {
                if (index < 0 || index >= options.Count) return;
                foreach (SavedUnit prop in props) Look.SetLivery(prop, options[index].key);
                PropModel.Refresh(props);
            });
        }

        private static void FillWeapons(WeaponSelector prefab, Transform parent, List<SavedUnit> props, AircraftDefinition aircraft)
        {
            WeaponManager manager = aircraft.unitPrefab.GetComponent<Aircraft>().weaponManager;
            if (manager == null) return;
            var selectors = new List<WeaponSelector>();
            void Block()
            {
                // A weapon can be in the way of others.
                Loadout loadout = Loaded(props[0], manager.hardpointSets.Length);
                foreach (WeaponSelector selector in selectors) selector.SetInteractable(loadout);
            }
            for (int i = 0; i < manager.hardpointSets.Length; i++)
            {
                int set = i;
                HardpointSet choices = WithoutCargo(manager.hardpointSets[i]);
                if (choices.weaponOptions.All(w => w == null)) continue;
                List<string> current = props.Select(p => Look.Weapon(p, set)).Distinct().ToList();
                WeaponSelector selector = UnityEngine.Object.Instantiate(prefab, parent);
                selector.Initialize(choices, current.Count > 1 ? null : current[0] == null ? (SavedMount)SavedMount.Empty : new SavedWeaponMount(current[0]));
                selector.OnWeaponSelected += weapon =>
                {
                    foreach (SavedUnit prop in props) Look.SetWeapon(prop, set, weapon == null ? null : weapon.jsonKey);
                    Block();
                    PropModel.Refresh(props);
                };
                selectors.Add(selector);
            }
            Block();
        }

        /// <summary>Cargo is a vehicle or crate that drives and drops, not a weapon, and its menu needs a real aircraft.</summary>
        internal static HardpointSet WithoutCargo(HardpointSet set) => new HardpointSet
        {
            name = set.name,
            precludingHardpointSets = set.precludingHardpointSets,
            weaponOptions = set.weaponOptions.Where(w => w == null || !w.Cargo).ToList(),
            hardpoints = set.hardpoints,
        };

        internal static Loadout Loaded(SavedUnit prop, int sets) =>
            new Loadout(Enumerable.Range(0, sets).Select(i => new Loadout.Mount(PropModel.Weapon(prop, i))).ToList());
    }
}
