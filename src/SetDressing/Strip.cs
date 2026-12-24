using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;

namespace SetDressing
{
    /// <summary>Takes everything off a unit that isn't looks or shape: scripts, physics, sounds, lights and effects.</summary>
    internal static class Strip
    {
        public static void Apply(GameObject model)
        {
            foreach (Transform part in model.GetComponentsInChildren<Transform>(true))
            {
                // Missing scripts show up as null.
                List<Component> components = part.GetComponents<Component>().Where(c => c != null).ToList();
                foreach (int i in Order(components.Select(c => c.GetType()).ToList(), i => Keep(components[i])))
                    if (components[i] != null) UnityEngine.Object.DestroyImmediate(components[i]);
            }
        }

        private static bool Keep(Component component)
        {
            if (!(component is Collider collider)) return Keep(component.GetType());
            int layer = collider.gameObject.layer;
            return Keep(component.GetType()) && !collider.isTrigger && layer != PhysicsLayers.ExclusionZones && layer != PhysicsLayers.MusicArea;
        }

        internal static bool Keep(Type type)
        {
            if (typeof(Collider).IsAssignableFrom(type)) return type.Name != "WheelCollider" && type.Name != "CharacterController";
            return typeof(Transform).IsAssignableFrom(type) || type == typeof(MeshFilter) || type == typeof(MeshRenderer)
                || type == typeof(SkinnedMeshRenderer) || type == typeof(LODGroup) || type == typeof(TextMeshPro) || type == typeof(TMP_SubMesh)
                || type.Name == "DecalProjector"
                // These belong to an effect and leave together with it.
                || type.Name == "ParticleSystemRenderer" || type.Name == "VFXRenderer";
        }

        /// <summary>Which components to remove, in an order Unity accepts: nothing goes while something else on the object needs it.</summary>
        internal static List<int> Order(IReadOnlyList<Type> types, Func<int, bool> keep)
        {
            var order = new List<int>();
            List<int> left = Enumerable.Range(0, types.Count).ToList();
            List<int> unwanted = left.Where(i => !keep(i)).ToList();
            while (true)
            {
                int next = unwanted.FindIndex(i => !left.Any(other => other != i && Needs(types[other], types[i])));
                if (next < 0) return order;
                order.Add(unwanted[next]);
                left.Remove(unwanted[next]);
                unwanted.RemoveAt(next);
            }
        }

        private static bool Needs(Type user, Type used) =>
            user.GetCustomAttributes(typeof(RequireComponent), true).Cast<RequireComponent>()
                .SelectMany(r => new[] { r.m_Type0, r.m_Type1, r.m_Type2 })
                .Any(needed => needed != null && needed.IsAssignableFrom(used));
    }
}
