using System;
using System.Collections.Generic;
using NuclearOption.SavedMission;

namespace SetDressing
{
    /// <summary>
    /// The livery and weapons picked for an aircraft prop. They are kept in the unit's inventory: scenery never uses it,
    /// and the game already saves it, copies it and sends it to other players.
    /// </summary>
    internal static class Look
    {
        // Saved in missions, so these must never change.
        private const string LiveryTag = "SetDressing.livery:", WeaponTag = "SetDressing.weapon:";

        /// <summary>Null if none was picked.</summary>
        public static LiveryKey? Livery(SavedUnit saved)
        {
            UnitCount entry = Entries(saved)?.Find(IsLivery);
            if (entry == null) return null;
            string[] parts = entry.UnitType.Substring(LiveryTag.Length).Split(new[] { ':' }, 2);
            if (parts.Length != 2 || !Enum.TryParse(parts[0], out LiveryKey.KeyType type) || !Enum.IsDefined(typeof(LiveryKey.KeyType), type)) return null;
            if (type == LiveryKey.KeyType.Workshop && !ulong.TryParse(parts[1], out _)) return null;
            return new LiveryKey(type, entry.Count, parts[1]);
        }

        public static void SetLivery(SavedUnit saved, LiveryKey livery)
        {
            livery.Save(out LiveryKey.KeyType type, out int index, out string name);
            Replace(saved, IsLivery, LiveryTag + type + ":" + name, index);
        }

        /// <summary>The key of the weapon on one of the aircraft's hardpoint sets, or null if it's empty.</summary>
        public static string Weapon(SavedUnit saved, int set) => Entries(saved)?.Find(e => IsWeapon(e, set))?.UnitType.Substring(WeaponTag.Length);

        public static void SetWeapon(SavedUnit saved, int set, string weapon) =>
            Replace(saved, e => IsWeapon(e, set), string.IsNullOrEmpty(weapon) ? null : WeaponTag + weapon, set);

        private static List<UnitCount> Entries(SavedUnit saved) => saved?.inventory?.StoredList;

        private static bool IsLivery(UnitCount entry) => Is(entry, LiveryTag);

        private static bool IsWeapon(UnitCount entry, int set) => Is(entry, WeaponTag) && entry.Count == set;

        private static bool Is(UnitCount entry, string tag) => entry?.UnitType != null && entry.UnitType.StartsWith(tag, StringComparison.Ordinal);

        private static void Replace(SavedUnit saved, Predicate<UnitCount> old, string text, int number)
        {
            List<UnitCount> entries = Entries(saved) ?? new List<UnitCount>();
            entries.RemoveAll(old);
            if (text != null) entries.Add(new UnitCount(text, number));
            saved.inventory = entries.Count == 0 ? null : new SavedInventory { StoredList = entries };
        }
    }
}
