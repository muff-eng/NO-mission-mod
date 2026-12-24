using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace SetDressing
{
    /// <summary>
    /// Parks an aircraft: gear down, wheels on the ground, propellers and engines off, nobody inside.
    /// Normally its scripts do this, but a prop has none.
    /// </summary>
    internal static class RestPose
    {
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        public static Action<string> Warn = _ => { };

        public static void Apply(GameObject model, float height)
        {
            Each<Aircraft>(model, aircraft =>
            {
                Show(Get<Renderer[]>(aircraft, "cockpitRenderers"), false);
                Show(Get<Renderer[]>(aircraft, "exteriorRenderers"), true);
            });
            Each<WeaponManager>(model, manager =>
            {
                foreach (HardpointSet set in manager.hardpointSets)
                    foreach (Hardpoint hardpoint in set.hardpoints) hardpoint.ShowPylon(false);
            });
            Each<Pilot>(model, pilot => Show(Get<Renderer>(pilot, "skinnedMeshRenderer"), false));
            Each<LandingGear>(model, gear => Lower(gear, height));
            Each<ConstantSpeedProp>(model, Stop);
            Each<PropFan>(model, fan =>
            {
                foreach (object prop in Get<Array>(fan, "props"))
                {
                    Show(Get<Renderer>(prop, "propRenderer"), true);
                    Show(Get<Renderer>(prop, "diskRenderer"), false);
                }
            });
            Each<Laser>(model, laser => Show(Get<Renderer>(laser, "beamRenderer"), false));
            Each<DuctedFan>(model, fan =>
            {
                var slow = Get<Material>(fan, "slowMaterial");
                if (slow != null) Get<MeshRenderer>(fan, "meshRenderer").sharedMaterial = slow;
            });
            Each<JetNozzle>(model, nozzle =>
            {
                foreach (object burner in Get<Array>(nozzle, "afterburners"))
                {
                    Show(Get<Renderer>(burner, "flameRenderer"), false);
                    var glow = Get<Renderer>(burner, "nozzleGlowRenderer");
                    if (glow == null || glow.sharedMaterial == null) continue;
                    var cold = new Material(glow.sharedMaterial);
                    cold.SetColor("_EmissionColor", Color.black);
                    glow.sharedMaterial = cold;
                }
            });
        }

        /// <summary>One part that can't be posed shouldn't spoil the rest.</summary>
        private static void Each<T>(GameObject model, Action<T> pose) where T : Component
        {
            foreach (T part in model.GetComponentsInChildren<T>(true))
            {
                try
                {
                    pose(part);
                }
                catch (Exception exception)
                {
                    Warn($"{part.name} ({typeof(T).Name}) may look odd: {exception}");
                }
            }
        }

        /// <summary>What LandingGear does for "locked down", and then with the aircraft's weight on the wheels.</summary>
        private static void Lower(LandingGear gear, float height)
        {
            var joints = Get<Array>(gear, "joints");
            foreach (object joint in joints) Call(joint, "Initialize");

            var hinge = Get<Transform>(gear, "gearHinge");
            var angles = Get<Vector3>(gear, "hingeBaseAngles");
            if (angles != Vector3.zero) hinge.localEulerAngles = angles;
            Transform unsprung = Get<GameObject>(gear, "unsprung").transform, bumpStop = Get<GameObject>(gear, "bumpStop").transform;
            var strut = Get<Transform>(gear, "strutRotationTransform");
            (strut != null ? strut : unsprung).localEulerAngles = Vector3.zero;
            foreach (LandingGear.GearDoor door in Get<List<LandingGear.GearDoor>>(gear, "gearDoors")) door.Animate(1f);

            var cast = Get<Transform>(gear, "castPoint");
            if (cast == null) cast = bumpStop;
            float? reach = Reach(cast.position.y + height, cast.up.y, Get<float>(gear, "suspensionTravel"));
            if (reach.HasValue) unsprung.position = bumpStop.position - bumpStop.up * (reach.Value - Get<float>(gear, "wheelRadius"));

            foreach (object joint in joints) Call(joint, "Update");
            Call(gear, "UpdateMovingParts");
        }

        /// <summary>How far the leg stretches before its wheel touches the ground, or null if it doesn't get there.</summary>
        internal static float? Reach(float heightAboveGround, float up, float travel)
        {
            if (up < 0.1f) return null;
            float distance = heightAboveGround / up;
            return distance < 0f || distance > travel ? (float?)null : distance;
        }

        private static void Stop(ConstantSpeedProp prop)
        {
            var discs = Get<List<Mesh>>(prop, "propDiscMeshes");
            if (discs.Count == 0) return;
            // The game's own pick for a propeller that stands still.
            int disc = Mathf.FloorToInt(Mathf.Clamp(discs.Count * 0.25f, 0f, discs.Count - 1));
            Get<MeshFilter>(prop, "propDisc").sharedMesh = discs[disc];
            foreach (ConstantSpeedProp.PropBlade blade in Get<List<ConstantSpeedProp.PropBlade>>(prop, "blades")) Show(blade.renderer, disc == 0);
        }

        private static void Show(IEnumerable<Renderer> renderers, bool visible)
        {
            foreach (Renderer renderer in renderers) Show(renderer, visible);
        }

        private static void Show(Renderer renderer, bool visible)
        {
            if (renderer != null) renderer.enabled = visible;
        }

        internal static T Get<T>(object owner, string field) =>
            (T)(owner.GetType().GetField(field, Any) ?? throw new MissingFieldException(owner.GetType().Name, field)).GetValue(owner);

        internal static void Call(object owner, string method) =>
            (owner.GetType().GetMethod(method, Any) ?? throw new MissingMethodException(owner.GetType().Name, method)).Invoke(owner, null);
    }
}
