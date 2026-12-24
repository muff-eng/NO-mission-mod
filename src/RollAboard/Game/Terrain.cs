using RollAboard.Core;
using UnityEngine;

namespace RollAboard.Game
{
    /// <summary>The ground around a parked aircraft, in bay coordinates: origin at the bay floor, +y (z in 3D) towards the nose.</summary>
    internal sealed class Terrain
    {
        private const float StepHeight = 3f, SampleDistance = 3f, SteepestSlope = 0.7f;
        private static readonly int Solid = PhysicsLayers.StaticsMask.value | PhysicsLayers.ShipsMask.value;

        // Global, because the game moves the world around the player.
        private readonly GlobalPosition origin;
        private readonly Quaternion rotation;
        private readonly float parkedHeight;

        public Terrain(Transform floor)
        {
            origin = floor.position.ToGlobalPosition();
            rotation = Quaternion.Euler(0f, floor.eulerAngles.y, 0f);
            parkedHeight = TryGround(Vector2.zero, floor.position.y, out Vector3 ground, out _)
                ? ground.y - floor.position.y : float.NegativeInfinity;
        }

        /// <summary>How far the aircraft has moved since it was parked.</summary>
        public float Moved(Transform floor) => (floor.position - origin.ToLocalPosition()).magnitude;

        public Vector2 ToLocal(Vector3 world)
        {
            Vector3 local = Quaternion.Inverse(rotation) * (world - origin.ToLocalPosition());
            return new Vector2(local.x, local.z);
        }

        public float ToLocalHeading(Transform transform)
        {
            Vector3 forward = Quaternion.Inverse(rotation) * transform.forward;
            return Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;
        }

        private Vector3 ToWorld(Vector2 local, float worldHeight)
        {
            Vector3 world = origin.ToLocalPosition() + rotation * new Vector3(local.x, 0f, local.y);
            world.y = worldHeight;
            return world;
        }

        /// <param name="near">World height of the last known ground. Looking from there keeps roofs and bridges out of it.</param>
        public bool TryGround(Vector2 local, float near, out Vector3 point, out Vector3 normal)
        {
            Vector3 from = ToWorld(local, near + StepHeight);
            bool found = Physics.Raycast(from, Vector3.down, out RaycastHit hit, StepHeight * 4f, Solid, QueryTriggerInteraction.Ignore);
            point = found ? hit.point : ToWorld(local, near);
            normal = found ? hit.normal : Vector3.up;
            return found;
        }

        /// <summary>Height of the ground under the bay, relative to its floor. Negative, and infinite when there is none.</summary>
        public float ParkedHeight => parkedHeight;

        /// <summary>Whether a vehicle can drive straight from one point to the other without hitting a building, a cliff or water.</summary>
        public bool IsClear(Vector2 from, Vector2 to, float width, ref float height)
        {
            Vector2 way = to - from;
            int steps = Mathf.Max(1, Mathf.CeilToInt(way.magnitude / SampleDistance));
            Vector2 side = new Vector2(way.y, -way.x).normalized * (width * 0.5f);
            float near = height;
            Vector3 lastLeft = default, lastRight = default;
            for (int i = 0; i <= steps; i++)
            {
                Vector2 at = from + way * ((float)i / steps);
                if (!TryGround(at, near, out Vector3 ground, out _) || WaterManager.IsUnderWater(ground)) return false;
                if (i > 0 && Mathf.Abs(ground.y - near) > Mathf.Max(0.5f, way.magnitude / steps * SteepestSlope)) return false;
                near = ground.y;
                Vector3 left = ToWorld(at - side, near + 1.2f), right = ToWorld(at + side, near + 1.2f);
                if (i > 0 && (Physics.Linecast(lastLeft, left, Solid, QueryTriggerInteraction.Ignore)
                    || Physics.Linecast(lastRight, right, Solid, QueryTriggerInteraction.Ignore)
                    || Physics.Linecast(left, right, Solid, QueryTriggerInteraction.Ignore))) return false;
                lastLeft = left;
                lastRight = right;
            }
            height = near;
            return true;
        }
    }
}
