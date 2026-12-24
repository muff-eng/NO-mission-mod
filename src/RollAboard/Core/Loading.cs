using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace RollAboard.Core
{
    public enum Refusal { TooHeavy, OverWeightLimit, TooBig, NoRoom, NoPath }

    /// <summary>One vehicle in, or on its way to, the bay.</summary>
    public sealed class Item
    {
        public string Name;
        public float Mass, Width, Length, Height;
        public bool Aboard;
        public object Tag;
        /// <summary>Where the game's packer puts it. x is across the bay, y runs from the ramp to the front.</summary>
        public Rect Rect;
        /// <summary>The middle of <see cref="Rect"/>, measured from the middle of the bay.</summary>
        public Vector2 Slot;
    }

    /// <summary>
    /// Decides who fits and where. It uses the game's own packer and rules, and returns vehicles in the order the
    /// packer needs, so the game rebuilds the exact same layout from the loadout.
    /// </summary>
    public static class Loading
    {
        private const int Shuffles = 40;

        /// <param name="wanted">Most wanted first.</param>
        /// <returns>Everything that will be aboard, in packing order.</returns>
        public static List<Item> Plan(Vector3 bay, float massLimit, IEnumerable<Item> aboard, IEnumerable<Item> wanted,
            List<(Item Item, Refusal Why)> refused)
        {
            List<Item> accepted = aboard.ToList();
            float mass = accepted.Sum(i => i.Mass);
            List<Item> layout = Pack(bay, accepted) ?? accepted;
            foreach (Item item in wanted)
            {
                if (item.Mass > massLimit) refused.Add((item, Refusal.TooHeavy));
                else if (item.Height > bay.y || item.Width > bay.x || item.Length > bay.z) refused.Add((item, Refusal.TooBig));
                else if (mass + item.Mass > massLimit) refused.Add((item, Refusal.OverWeightLimit));
                else
                {
                    List<Item> next = Pack(bay, accepted.Append(item).ToList());
                    if (next == null)
                    {
                        refused.Add((item, Refusal.NoRoom));
                        // A failed attempt leaves other rectangles behind.
                        continue;
                    }
                    accepted.Add(item);
                    mass += item.Mass;
                    layout = next;
                }
            }
            Pack(bay, layout, layout);
            return layout;
        }

        /// <summary>New arrivals, deepest first, so nobody has to drive through anybody.</summary>
        public static List<Item> BoardingOrder(IEnumerable<Item> layout) =>
            layout.Where(i => !i.Aboard).OrderByDescending(i => i.Rect.y).ToList();

        private static List<Item> Pack(Vector3 bay, List<Item> items)
        {
            List<Item> best = null;
            int fewest = int.MaxValue;
            foreach (List<Item> order in Orders(items))
            {
                if (!Pack(bay, order, order)) continue;
                int inTheWay = CountInTheWay(order);
                if (inTheWay >= fewest) continue;
                best = order;
                fewest = inTheWay;
                if (fewest == 0) break;
            }
            return best;
        }

        private static bool Pack(Vector3 bay, List<Item> order, List<Item> target)
        {
            var packer = new RectPacker(bay.x, bay.z);
            foreach (Item item in order)
            {
                Rect? rect = packer.Insert(item.Width, item.Length);
                if (!rect.HasValue) return false;
                item.Rect = rect.Value;
            }
            if (target.Count == 0) return true;
            // The game centres the whole load the same way.
            var middle = new Vector2(target.Max(i => i.Rect.xMax), target.Max(i => i.Rect.yMax)) * 0.5f;
            foreach (Item item in target) item.Slot = item.Rect.center - middle;
            return true;
        }

        /// <summary>The packer fills from the ramp forward, so new arrivals go in the list before those already aboard.</summary>
        private static IEnumerable<List<Item>> Orders(List<Item> items)
        {
            var sorts = new Func<Item, float>[] { i => -i.Length, i => -i.Width, i => -i.Width * i.Length, i => i.Length };
            foreach (Func<Item, float> sort in sorts) yield return items.OrderBy(i => i.Aboard).ThenBy(sort).ToList();
            foreach (Func<Item, float> sort in sorts) yield return items.OrderBy(sort).ToList();
            var random = new System.Random(1);
            for (int i = 0; i < Shuffles && items.Count > 2; i++) yield return items.OrderBy(_ => random.Next()).ToList();
        }

        private static int CountInTheWay(List<Item> items) => items.Where(i => !i.Aboard).Sum(n => items.Count(a =>
            a.Aboard && a.Rect.y < n.Rect.y && a.Rect.x < n.Rect.xMax - 0.01f && n.Rect.x < a.Rect.xMax - 0.01f));
    }
}
