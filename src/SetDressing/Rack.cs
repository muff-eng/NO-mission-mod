using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace SetDressing
{
    /// <summary>
    /// A place on an aircraft where a weapon hangs. Noted before the scripts that know it are taken off the model.
    /// Parts are numbered in the order GetComponentsInChildren lists them, which is the same in every copy.
    /// </summary>
    internal sealed class Rack
    {
        internal struct Pylon
        {
            public bool Cargo;
            public WeaponMount Mount;
            public int Part;
        }

        /// <summary>Which of the aircraft's hardpoint sets it belongs to.</summary>
        public int Set;
        public int Point;
        /// <summary>Covers the hole when nothing hangs there.</summary>
        public int Plug;
        public Pylon[] Pylons;

        public static List<Rack> Find(GameObject model)
        {
            var racks = new List<Rack>();
            Aircraft aircraft = model.GetComponent<Aircraft>();
            HardpointSet[] sets = aircraft == null || aircraft.weaponManager == null ? null : aircraft.weaponManager.hardpointSets;
            if (sets == null) return racks;
            Transform[] parts = Parts(model);
            for (int i = 0; i < sets.Length; i++)
            {
                foreach (Hardpoint hardpoint in sets[i].hardpoints)
                {
                    if (hardpoint.transform == null) continue;
                    racks.Add(new Rack
                    {
                        Set = i,
                        Point = Array.IndexOf(parts, hardpoint.transform),
                        Plug = Number(parts, hardpoint.Plug),
                        Pylons = RestPose.Get<Array>(hardpoint, "pylonOptions").Cast<object>().Select(option => new Pylon
                        {
                            Cargo = RestPose.Get<bool>(option, "cargo"),
                            Mount = RestPose.Get<WeaponMount>(option, "mount"),
                            Part = Number(parts, RestPose.Get<Renderer>(option, "renderer")),
                        }).ToArray(),
                    });
                }
            }
            return racks;
        }

        public static Transform[] Parts(GameObject model) => model.GetComponentsInChildren<Transform>(true);

        public static int Number(Transform[] parts, Component part) => part == null ? -1 : Array.IndexOf(parts, part.transform);

        /// <summary>Which pylon the game shows for a weapon, or -1 for none.</summary>
        internal static int Pick(Pylon[] pylons, WeaponMount weapon) =>
            weapon == null ? -1 : Array.FindIndex(pylons, p => p.Cargo ? weapon.Cargo || weapon.Troops : p.Mount == null || p.Mount == weapon);
    }
}
