using System.Collections.Generic;
using System.Linq;
using MissionAutopilot.Core;
using NuclearOption.MissionEditorScripts;
using NuclearOption.NodeGraph;
using NuclearOption.SavedMission;
using UnityEngine;

namespace MissionAutopilot.Game
{
    /// <summary>Everything the window needs from the live editor.</summary>
    internal static class EditorBridge
    {
        public static bool Ready => MissionManager.CurrentMission?.RuntimeObjectives != null && GraphEditor.i == null;

        public static MissionObjectives Objectives => MissionManager.Objectives;

        public static List<SavedUnit> Units(bool includeMap)
        {
            var units = new List<SavedUnit>();
            MissionManager.GetAllSavedUnitsNonAlloc(units, includeMap);
            return units;
        }

        /// <summary>Airbases on ships are left out: the game can't target them for capture.</summary>
        public static List<SavedAirbase> Airbases()
        {
            var airbases = new List<SavedAirbase>();
            MissionManager.GetAllSavedAirbaseNonAlloc(airbases);
            airbases.RemoveAll(a => a == null || a.Airbase == null || a.Airbase.AttachedAirbase);
            return airbases;
        }

        public static List<string> Factions() => MissionManager.CurrentMission.factions.Select(f => f.factionName).ToList();

        /// <summary>The only faction players may join, or the first one.</summary>
        public static string LikelyPlayerFaction()
        {
            List<MissionFaction> factions = MissionManager.CurrentMission.factions;
            return (factions.FirstOrDefault(f => !f.preventJoin) ?? factions.FirstOrDefault())?.factionName ?? "";
        }

        public static List<SavedUnit> SelectedUnits() =>
            SceneSingleton<UnitSelection>.i.GetSelectedSavedUnits().Where(u => !(u is SavedScenery)).ToList();

        public static List<SavedAirbase> SelectedAirbases()
        {
            SelectionDetails selection = SceneSingleton<UnitSelection>.i.SelectionDetails;
            IEnumerable<SelectionDetails> items = selection is MultiSelectSelectionDetails multi
                ? multi.Items.Cast<SelectionDetails>()
                : new[] { selection };
            return items.OfType<AirbaseSelectionDetails>().Select(d => d.Airbase)
                .Where(a => a != null && !a.AttachedAirbase).Select(a => a.SavedAirbase).ToList();
        }

        public static void Select(IEnumerable<SavedUnit> units)
        {
            List<Unit> live = units.Select(u => u.Unit).Where(u => u != null).ToList();
            if (live.Count > 0) SceneSingleton<UnitSelection>.i.ReplaceSelection(live);
        }

        public static MissionSnapshot Snapshot()
        {
            var snapshot = new MissionSnapshot { Factions = Factions() };
            MissionGraph graph = GraphReader.Read(Objectives, Units(false));
            var late = new HashSet<string>(graph.Outcomes.SelectMany(o => o.Spawns));
            foreach (SavedUnit unit in Units(true))
            {
                UnitClass unitClass = ClassOf(unit);
                if (unitClass == UnitClass.None || unit.Unit == null) continue;
                Vector3 position = unit.Unit.transform.position - Datum.originPosition;
                snapshot.Units.Add(new UnitInfo
                {
                    Name = unit.UniqueName,
                    Faction = FactionOf(unit.Unit.NetworkHQ, unit.faction),
                    Class = unitClass,
                    X = position.x,
                    Z = position.z,
                    FromMap = unit.PlacementType == PlacementType.BuiltIn,
                    SpawnsLater = late.Contains(unit.UniqueName),
                });
            }
            foreach (SavedAirbase airbase in Airbases())
                snapshot.Airbases.Add(new AirbaseInfo
                {
                    Name = airbase.UniqueName,
                    Faction = FactionOf(airbase.Airbase.CurrentHQ, airbase.faction),
                    X = airbase.Center.x,
                    Z = airbase.Center.z,
                });
            return snapshot;
        }

        /// <returns>How many links to other outcomes were dropped. Always 0 unless replacing.</returns>
        public static int Apply(Plan plan, bool replace = false)
        {
            int dropped = PlanApplier.Apply(Objectives, Units(true), Airbases(), NetworkSceneSingleton<MissionManager>.i, plan, replace);
            RefreshObjectiveTab();
            return dropped;
        }

        /// <summary>Every airbase of the current map and mission, by name.</summary>
        public static List<Place> Places()
        {
            var places = new List<Place>();
            foreach (SavedAirbase saved in Airbases())
            {
                Airbase airbase = saved.Airbase;
                var place = At(saved.Center, string.IsNullOrWhiteSpace(saved.DisplayName) ? saved.UniqueName : saved.DisplayName);
                place.Airbase = saved.UniqueName;
                place.Faction = FactionOf(airbase.CurrentHQ, saved.faction);

                List<GlobalPosition> touchdowns = (airbase.runways ?? new Airbase.Runway[0]).SelectMany(r => new[] { r.Start, r.End })
                    .Concat((airbase.verticalLandingPoints ?? new Airbase.VerticalLandingPoint[0]).Select(p => p.point))
                    .Where(t => t != null).Select(t => t.GlobalPosition()).ToList();
                if (touchdowns.Count > 0)
                {
                    // The margin covers aprons and running off the end.
                    place.Radius = 200f + touchdowns.Max(t => Mathf.Sqrt((t.x - place.X) * (t.x - place.X) + (t.z - place.Z) * (t.z - place.Z)));
                    place.Rise = touchdowns.Max(t => t.y) - place.Y;
                }
                places.Add(place);
            }
            return places.OrderBy(p => p.Name, System.StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>The ground in the middle of the screen, or null.</summary>
        public static Place CameraSpot()
        {
            Camera camera = Camera.main;
            if (camera == null) return null;
            Ray ray = camera.ScreenPointToRay(new Vector3(Screen.width / 2f, Screen.height / 2f));
            return Physics.Raycast(ray, out RaycastHit hit, 100000f, PhysicsLayers.StaticsMask | PhysicsLayers.WaterMask)
                ? At(hit.point.ToGlobalPosition(), "the marked spot") : null;
        }

        /// <summary>Where the selected unit is now, or null. It doesn't follow the unit.</summary>
        public static Place SelectedSpot()
        {
            SavedUnit unit = SelectedUnits().FirstOrDefault();
            return unit?.Unit == null ? null : At(unit.Unit.transform.GlobalPosition(), "the marked spot");
        }

        private static Place At(GlobalPosition position, string name) =>
            new Place { Name = name, X = position.x, Y = position.y, Z = position.z };

        public static void Remove(int batchId)
        {
            PlanApplier.Remove(Objectives, batchId);
            RefreshObjectiveTab();
        }

        /// <returns>False when the game's objective tab isn't open.</returns>
        public static bool OpenObjective(string name)
        {
            ObjectiveEditorV2 tab = Object.FindAnyObjectByType<ObjectiveEditorV2>();
            Objective objective = Objectives.AllObjectives.FirstOrDefault(o => o.SavedObjective.UniqueName == name);
            if (tab == null || objective == null) return false;
            tab.ShowEditObjective(objective);
            return true;
        }

        /// <summary>Rebuilds the game's own list, which also closes panels showing something that was removed.</summary>
        private static void RefreshObjectiveTab()
        {
            ObjectiveEditorV2 tab = Object.FindAnyObjectByType<ObjectiveEditorV2>();
            if (tab != null) tab.ShowObjectiveList();
        }

        private static string FactionOf(FactionHQ hq, string saved) => hq != null ? hq.faction.factionName : saved ?? "";

        private static UnitClass ClassOf(SavedUnit unit)
        {
            switch (unit)
            {
                case SavedBuilding building:
                    // Houses and other civilian buildings make poor objectives.
                    return building.Unit != null && building.Unit.definition is BuildingDefinition definition
                        && definition.buildingType == BuildingType.CIV ? UnitClass.None : UnitClass.Building;
                case SavedShip _: return UnitClass.Ship;
                case SavedVehicle _: return UnitClass.Vehicle;
                case SavedAircraft _: return UnitClass.Aircraft;
                default: return UnitClass.None;
            }
        }
    }
}
