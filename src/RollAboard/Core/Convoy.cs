using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace RollAboard.Core
{
    public sealed class Mover
    {
        public Item Item;
        public Vector2 Position;
        /// <summary>Degrees. 0 faces into the bay, 90 to the right.</summary>
        public float Heading;
        public float Speed;
        public Queue<Vector2> Route = new Queue<Vector2>();
        /// <summary>Lined up behind the ramp, only going straight in from here.</summary>
        public bool InLine => Route.Count == 0;
        public bool Arrived;

        public float Nose => Position.y + Item.Length * 0.5f;
        public float Tail => Position.y - Item.Length * 0.5f;
        public Vector2 Forward => new Vector2(Mathf.Sin(Heading * Mathf.Deg2Rad), Mathf.Cos(Heading * Mathf.Deg2Rad));
    }

    /// <summary>
    /// Drives everybody to their slot: around the aircraft, into a line behind the ramp, then up one after another.
    /// Whoever is later in the list waits for those before it, never the other way round, so it can't deadlock.
    /// </summary>
    public sealed class Convoy
    {
        private const float Gap = 2f, RampGap = 0.8f, WaitDistance = 3f, Acceleration = 2.5f, Braking = 3f, RampSpeed = 2.2f;

        public readonly List<Mover> Movers = new List<Mover>();
        public float Foot;
        public float CruiseSpeed = 7f;
        public bool DoorOpen;

        /// <summary>Where a vehicle with these ahead of it waits for its turn.</summary>
        public static float WaitingLine(float foot, float length, IEnumerable<float> lengthsAhead) =>
            foot - WaitDistance - length * 0.5f - lengthsAhead.Sum(l => l + Gap);

        public void Step(float time)
        {
            for (int i = 0; i < Movers.Count; i++)
            {
                Mover mover = Movers[i];
                if (mover.Arrived) continue;
                if (mover.InLine) FollowLine(mover, FurthestAllowed(i), time);
                else FollowRoute(mover, i, time);
            }
        }

        private float FurthestAllowed(int index)
        {
            Mover mover = Movers[index];
            float furthest = mover.Item.Slot.y;
            if (!DoorOpen) furthest = Mathf.Min(furthest, WaitingLine(Foot, mover.Item.Length, Enumerable.Empty<float>()));
            // Those still driving around get their place in the line kept free.
            List<Mover> ahead = Movers.Take(index).Where(m => !m.Arrived).ToList();
            if (ahead.Any(m => !m.InLine))
                furthest = Mathf.Min(furthest, WaitingLine(Foot, mover.Item.Length, ahead.Where(m => !m.InLine).Select(m => m.Item.Length)));
            foreach (Mover other in ahead.Where(m => m.InLine && Overlaps(m, mover)))
                furthest = Mathf.Min(furthest, other.Tail - RampGap - mover.Item.Length * 0.5f);
            return furthest;
        }

        /// <summary>Outside the bay everybody shares one lane. Inside, two can stand side by side.</summary>
        private bool Overlaps(Mover a, Mover b) =>
            a.Tail < Foot || Mathf.Abs(a.Item.Slot.x - b.Item.Slot.x) < (a.Item.Width + b.Item.Width) * 0.5f - 0.01f;

        private void FollowRoute(Mover mover, int index, float time)
        {
            Vector2 target = mover.Route.Peek();
            Vector2 way = target - mover.Position;
            float distance = way.magnitude;
            if (distance < 1f)
            {
                mover.Route.Dequeue();
                return;
            }
            float wanted = Mathf.Min(CruiseSpeed, Mathf.Max(1.5f, distance));
            if (Movers.Take(index).Any(other => !other.Arrived && IsInFront(mover, other))) wanted = 0f;
            Drive(mover, Mathf.Atan2(way.x, way.y) * Mathf.Rad2Deg, wanted, time);
        }

        private static bool IsInFront(Mover mover, Mover other)
        {
            Vector2 way = other.Position - mover.Position;
            float distance = way.magnitude;
            return distance < (mover.Item.Length + other.Item.Length) * 0.5f + 1.5f && Vector2.Dot(way, mover.Forward) > distance * 0.7f;
        }

        private void FollowLine(Mover mover, float furthest, float time)
        {
            float distance = furthest - mover.Position.y;
            if (distance <= 0.01f)
            {
                mover.Speed = 0f;
                if (!DoorOpen || Mathf.Abs(mover.Item.Slot.y - mover.Position.y) > 0.02f) return;
                if (mover.Position.x != mover.Item.Slot.x || mover.Heading != 0f)
                {
                    Straighten(mover, time);
                    return;
                }
                mover.Arrived = true;
                return;
            }

            bool nearRamp = mover.Nose > Foot - 1.5f;
            float sideways = mover.Item.Slot.x - mover.Position.x;
            bool straight = Mathf.Abs(sideways) < 0.15f && Mathf.Abs(mover.Heading) < 5f;
            // Slow enough to stop in time, and slower on the ramp.
            float wanted = Mathf.Min(CruiseSpeed, Mathf.Sqrt(2f * Braking * distance) * 0.9f, distance * 2f + 0.1f);
            if (mover.Nose > Foot - 6f) wanted = Mathf.Min(wanted, RampSpeed);
            if (nearRamp)
            {
                Straighten(mover, time);
                mover.Speed = Mathf.MoveTowards(mover.Speed, straight ? wanted : Mathf.Min(wanted, 0.4f), Acceleration * time);
                mover.Position.y = Mathf.Min(furthest, mover.Position.y + mover.Speed * time);
                return;
            }
            Drive(mover, Mathf.Atan2(sideways, 4f) * Mathf.Rad2Deg, wanted, time);
            if (mover.Position.y > furthest) mover.Position.y = furthest;
        }

        private static void Straighten(Mover mover, float time)
        {
            mover.Position.x = Mathf.MoveTowards(mover.Position.x, mover.Item.Slot.x, 0.6f * time);
            mover.Heading = Mathf.MoveTowardsAngle(mover.Heading, 0f, 25f * time);
        }

        private static void Drive(Mover mover, float heading, float wanted, float time)
        {
            float off = Mathf.Abs(Mathf.DeltaAngle(mover.Heading, heading));
            // Sharp turns are made almost on the spot.
            wanted = Mathf.Min(wanted, off > 40f ? 1f : Mathf.Lerp(CornerSpeed, wanted, 1f - off / 40f));
            mover.Speed = Mathf.MoveTowards(mover.Speed, wanted, (wanted < mover.Speed ? Braking : Acceleration) * time);
            if (mover.Speed > 0.05f) mover.Heading = Mathf.MoveTowardsAngle(mover.Heading, heading, 55f * time);
            mover.Position += mover.Forward * (mover.Speed * time);
        }

        private const float CornerSpeed = 1.5f;
    }
}
