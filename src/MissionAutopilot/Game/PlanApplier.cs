using System;
using System.Collections.Generic;
using System.Linq;
using MissionAutopilot.Core;
using NuclearOption.SavedMission;
using NuclearOption.SavedMission.Objectives;
using NuclearOption.SavedMission.Outcomes;
using UnityEngine;

namespace MissionAutopilot.Game
{
    /// <summary>
    /// Writes plans into the open mission as ordinary objectives and outcomes.
    /// Builds the game's own save objects and loads them the way the game does,
    /// so the result is the same as a mission made by hand.
    /// </summary>
    public static class PlanApplier
    {
        /// <param name="replace">Swap out the batch with the same id. What other objectives start from it is kept.</param>
        /// <returns>How many links from the old batch to other outcomes had to be dropped.</returns>
        public static int Apply(MissionObjectives mission, IEnumerable<SavedUnit> units, IEnumerable<SavedAirbase> airbases,
            MissionManager manager, Plan plan, bool replace = false)
        {
            if (!plan.IsValid) throw new InvalidOperationException(string.Join(" ", plan.Errors));
            if (replace && Plan.TryParseId(plan.Parent, out int parentId) && parentId == plan.Id)
                throw new InvalidOperationException("It can't start after one of its own objectives.");
            Objective parent = mission.AllObjectives.FirstOrDefault(o => o.SavedObjective.UniqueName == plan.Parent)
                ?? throw new InvalidOperationException("Objective \"" + plan.Parent + "\" is gone.");

            var errors = new LoadErrors();
            var lookups = new MissionLookups(errors);
            foreach (SavedUnit unit in units) if (!string.IsNullOrEmpty(unit.UniqueName)) lookups.SavedUnits.TryAdd(unit.UniqueName, unit);
            foreach (SavedAirbase airbase in airbases) if (!string.IsNullOrEmpty(airbase.UniqueName)) lookups.Airbases.TryAdd(airbase.UniqueName, airbase);
            foreach (Objective objective in mission.AllObjectives.Where(o => !replace || !InBatch(o.SavedObjective.UniqueName, plan.Id))) lookups.Objectives.TryAdd(objective.SavedObjective.UniqueName, objective);
            foreach (Outcome outcome in mission.AllOutcomes.Where(o => !replace || !InBatch(o.SavedOutcome.UniqueName, plan.Id))) lookups.Outcomes.TryAdd(outcome.SavedOutcome.UniqueName, outcome);

            var newObjectives = new List<Objective>();
            var newOutcomes = new List<Outcome>();
            foreach (ObjectiveSpec spec in plan.Objectives)
            {
                Objective objective = SavedObjective.Create(ToSaved(spec));
                objective.MissionManager = manager;
                lookups.Objectives.Add(spec.Name, objective);
                newObjectives.Add(objective);
            }
            foreach (OutcomeSpec spec in plan.Outcomes)
            {
                Outcome outcome = SavedOutcome.Create(ToSaved(spec));
                lookups.Outcomes.Add(spec.Name, outcome);
                newOutcomes.Add(outcome);
            }
            foreach (Objective objective in newObjectives) objective.Load(lookups);
            foreach (Outcome outcome in newOutcomes) outcome.Load(lookups);
            // Nothing has touched the mission yet, so a bad reference leaves it unchanged.
            if (errors.AnyMessages()) throw new InvalidOperationException(string.Join(" ", errors.Warnings.Concat(errors.Errors)));

            // Outcomes from elsewhere that hang off the old batch, such as a recipe that starts after one of its events.
            var links = new List<(string Objective, Outcome Outcome)>();
            if (replace)
            {
                foreach (Objective objective in mission.AllObjectives.Where(o => InBatch(o.SavedObjective.UniqueName, plan.Id)))
                    links.AddRange(objective.Outcomes.Where(o => !InBatch(o.SavedOutcome.UniqueName, plan.Id))
                        .Select(o => (objective.SavedObjective.UniqueName, o)));
                Remove(mission, plan.Id);
            }

            foreach (Objective objective in newObjectives) mission.AddNewObjective(objective);
            foreach (Outcome outcome in newOutcomes) mission.AddNewOutcome(outcome);
            parent.Outcomes.Add(lookups.Outcomes[plan.Begin.Name]);

            int dropped = 0;
            foreach ((string name, Outcome outcome) in links)
            {
                Objective same = newObjectives.FirstOrDefault(o => o.SavedObjective.UniqueName == name);
                if (same != null) same.Outcomes.Add(outcome);
                else dropped++;
            }
            return dropped;
        }

        public static int Remove(MissionObjectives mission, int batchId)
        {
            List<Objective> objectives = mission.AllObjectives.Where(o => InBatch(o.SavedObjective.UniqueName, batchId)).ToList();
            List<Outcome> outcomes = mission.AllOutcomes.Where(o => InBatch(o.SavedOutcome.UniqueName, batchId)).ToList();
            foreach (Objective objective in objectives) mission.RemoveObjective(objective);
            foreach (Outcome outcome in outcomes) mission.RemoveOutcome(outcome);
            return objectives.Count + outcomes.Count;
        }

        public static int NextId(MissionObjectives mission) => Plan.NextId(
            mission.AllObjectives.Select(o => o.SavedObjective.UniqueName).Concat(mission.AllOutcomes.Select(o => o.SavedOutcome.UniqueName)));

        private static bool InBatch(string name, int batchId) => Plan.TryParseId(name, out int id) && id == batchId;

        private static SavedObjective ToSaved(ObjectiveSpec spec)
        {
            CompleteOrder order = (CompleteOrder)(int)spec.Order;
            SavedObjective saved;
            switch (spec.Kind)
            {
                case ObjectiveKind.Destroy:
                    saved = new DestroyUnitSavedObjective(spec.Name)
                        { completeOrder = order, completeSomePercent = spec.Percent, targetUnits = spec.Targets.ToList() };
                    break;
                case ObjectiveKind.Capture:
                    saved = new CaptureAirbaseSavedObjective(spec.Name)
                        { completeOrder = order, completeSomePercent = spec.Percent, targetAirbases = spec.Targets.ToList() };
                    break;
                case ObjectiveKind.AllOf:
                    saved = new CompleteOtherObjectiveSavedObjective(spec.Name)
                        { completeOrder = order, completeSomePercent = spec.Percent, targetObjectives = spec.Targets.ToList() };
                    break;
                case ObjectiveKind.Wait:
                    saved = new WaitTimeSavedObjective(spec.Name) { seconds = spec.Seconds };
                    break;
                case ObjectiveKind.Score:
                    saved = new FactionScoreSavedObjective(spec.Name) { score = spec.Score };
                    break;
                case ObjectiveKind.Reach:
                    saved = new ReachWaypointsSavedObjective(spec.Name)
                    {
                        completeOrder = order,
                        completeOnEnterRange = true,
                        waypoints = spec.Points.Select(p => new SavedWaypoint { Position = new Vector3(p.X, p.Y, p.Z), Range = p.Range }).ToList(),
                    };
                    break;
                case ObjectiveKind.Meet:
                    saved = new ReachUnitsSavedObjective(spec.Name)
                    {
                        completeOrder = order,
                        targets = spec.Targets.Select(t => new SavedReachUnitData { TargetUnit = t, Range = spec.Range }).ToList(),
                    };
                    break;
                default: throw new ArgumentOutOfRangeException(nameof(spec), spec.Kind, null);
            }
            saved.Faction = spec.Faction;
            saved.DisplayName = spec.Display;
            saved.Hidden = spec.Hidden;
            saved.Outcomes = spec.Outcomes.ToList();
            return saved;
        }

        private static SavedOutcome ToSaved(OutcomeSpec spec)
        {
            SavedOutcome saved;
            switch (spec.Kind)
            {
                case OutcomeKind.Start:
                    saved = new StartObjectiveSavedOutcome { objectivesToStart = spec.Targets.ToList() };
                    break;
                case OutcomeKind.Stop:
                    saved = new CompleteObjectiveSavedOutcome
                        { options = CompleteObjectiveOutcome.Options.Stop, objectivesToStart = spec.Targets.ToList() };
                    break;
                case OutcomeKind.Message:
                    saved = new ShowMessageSavedOutcome { Message = spec.Text, PlaySound = true };
                    break;
                case OutcomeKind.Spawn:
                    saved = new SpawnUnitSavedOutcome { UnitsToSpawn = spec.Targets.ToList() };
                    if (spec.PickCount > 0)
                        saved.executionSettings = new RandomExecutionSettings
                        {
                            executionMode = ExecutionMode.FixedCount,
                            minCount = spec.PickCount,
                            maxCount = spec.PickCount,
                            itemWeights = Enumerable.Repeat(1f, spec.Targets.Count).ToList(),
                        };
                    break;
                case OutcomeKind.Remove:
                    saved = new RemoveUnitSavedOutcome { UnitsToRemove = spec.Targets.ToList() };
                    break;
                case OutcomeKind.EndGame:
                    saved = new EndGameSavedOutcome { endType = EndType.Victory, endDelay = spec.Delay };
                    break;
                default: throw new ArgumentOutOfRangeException(nameof(spec), spec.Kind, null);
            }
            saved.UniqueName = spec.Name;
            return saved;
        }
    }
}
