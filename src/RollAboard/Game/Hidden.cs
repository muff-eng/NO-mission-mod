using System;
using System.Collections.Generic;
using System.Reflection;

namespace RollAboard.Game
{
    /// <summary>The game's private fields this mod needs. Looked up once, so a game update that renames one is noticed at start.</summary>
    internal static class Hidden
    {
        public static readonly FieldInfo CargoUnits = Field(typeof(UnitCargo), "cargoUnits");
        public static readonly FieldInfo PlacedCargo = Field(typeof(UnitCargo), "placedCargo");
        public static readonly FieldInfo CarriedUnits = Field(typeof(UnitCargo), "carriedUnits");
        public static readonly FieldInfo CargoPart = Field(typeof(UnitCargo), "part");
        public static readonly FieldInfo UnitCapacity = Field(typeof(UnitCargo), "unitCapacity");
        public static readonly FieldInfo DeployingUnit = Field(typeof(UnitCargo), "currentlyDeployingUnit");
        public static readonly FieldInfo DropPending = Field(typeof(UnitCargo), "serverDropPending");
        public static readonly PropertyInfo CurrentMass = Need(typeof(UnitCargo).GetProperty("currentMass"), "UnitCargo.currentMass");
        public static readonly FieldInfo CargoStation = Field(typeof(Weapon), "weaponStation");
        public static readonly FieldInfo NextWeapon = Field(typeof(WeaponStation), "weaponIndex");
        public static readonly FieldInfo RampPart = Field(typeof(CargoRamp), "rampPart");
        public static readonly FieldInfo Mobile = Field(typeof(GroundVehicle), "mobile");
        public static readonly FieldInfo Anchored = Field(typeof(GroundVehicle), "anchored");
        public static readonly FieldInfo ResetStationary = Field(typeof(GroundVehicle), "resetStationary");
        public static readonly FieldInfo NameLookup = Field(typeof(UnitRegistry), "uniqueNameLookup");

        public static Dictionary<string, Unit> Names => (Dictionary<string, Unit>)NameLookup.GetValue(null);

        private static FieldInfo Field(Type type, string name) =>
            Need(type.GetField(name, BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public), type.Name + "." + name);

        private static T Need<T>(T member, string name) where T : MemberInfo =>
            member ?? throw new MissingMemberException("The game no longer has " + name);
    }
}
