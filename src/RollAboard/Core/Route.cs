using System;
using System.Collections.Generic;
using UnityEngine;

namespace RollAboard.Core
{
    /// <summary>
    /// The aircraft seen from above. Origin is the middle of the bay, +y is towards the nose.
    /// Everything between <see cref="Foot"/> and <see cref="Front"/> is in the way.
    /// </summary>
    public struct Footprint
    {
        /// <summary>Where the ramp meets the ground.</summary>
        public float Foot;
        public float Front;
        /// <summary>Half the width including wings and rotors.</summary>
        public float HalfWidth;
        /// <summary>Half the width of the body, for vehicles that already stand under a wing.</summary>
        public float HalfHull;
    }

    public static class Route
    {
        /// <summary>Finds a way around the aircraft to <paramref name="entry"/>, behind the ramp. Null when there is none.</summary>
        public static List<Vector2> Plan(Vector2 start, Vector2 entry, float width, Footprint aircraft, Func<Vector2, Vector2, bool> isClear)
        {
            foreach (List<Vector2> route in Options(start, entry, width, aircraft))
            {
                Vector2 from = start;
                bool clear = true;
                foreach (Vector2 to in route)
                {
                    clear = isClear(from, to);
                    if (!clear) break;
                    from = to;
                }
                if (clear) return route;
            }
            return null;
        }

        private static IEnumerable<List<Vector2>> Options(Vector2 start, Vector2 entry, float width, Footprint aircraft)
        {
            float half = width * 0.5f;
            float near = start.x < 0f ? -1f : 1f;
            float wide = aircraft.HalfWidth + half + 1f;
            if (start.y < aircraft.Foot - 1f)
            {
                yield return new List<Vector2> { entry };
                foreach (float side in new[] { near, -near })
                    yield return new List<Vector2> { new Vector2(side * wide, (start.y + entry.y) * 0.5f), entry };
                yield break;
            }

            float clearFront = aircraft.Front + half + 2f;
            bool beside = start.y < clearFront;
            // Straight back along its own side.
            float column = Mathf.Max(Mathf.Abs(start.x), beside ? aircraft.HalfHull + half + 0.5f : wide);
            yield return Around(start, entry, near * column, start.y);
            if (column < wide) yield return Around(start, entry, near * wide, start.y);
            // Past the nose and down the other side.
            List<Vector2> other = Around(start, entry, -near * wide, Mathf.Max(start.y, clearFront));
            if (beside) other.Insert(0, new Vector2(start.x, clearFront));
            yield return other;
        }

        private static List<Vector2> Around(Vector2 start, Vector2 entry, float column, float level)
        {
            var route = new List<Vector2>();
            if (Mathf.Abs(column - start.x) > 0.5f) route.Add(new Vector2(column, level));
            route.Add(new Vector2(column, entry.y));
            route.Add(entry);
            return route;
        }
    }
}
