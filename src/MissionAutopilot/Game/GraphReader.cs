using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using MissionAutopilot.Core;
using NuclearOption.SavedMission;
using NuclearOption.SavedMission.Objectives;
using NuclearOption.SavedMission.Outcomes;

namespace MissionAutopilot.Game
{
    /// <summary>Reads the mission's logic into a plain graph for <see cref="Checker"/>.</summary>
    public static class GraphReader
    {
        public static MissionGraph Read(MissionObjectives mission, IReadOnlyCollection<SavedUnit> units)
        {
            var graph = new MissionGraph();
            foreach (Objective objective in mission.AllObjectives)
            {
                var node = new ObjectiveNode
                {
                    Name = objective.SavedObjective.UniqueName,
                    HasFaction = !FactionHelper.EmptyOrNoFactionOrNeutral(objective.FactionWrapper.Value),
                    NeedsFaction = objective.NeedsFaction,
                    Outcomes = objective.Outcomes.Select(o => o.SavedOutcome.UniqueName).ToList(),
                };
                // The target list is protected, and its element type depends on the objective.
                object items = GetField(objective, "allItems");
                if (items is ICollection list)
                {
                    node.UsesTargets = true;
                    node.TargetCount = list.Count;
                    if (objective is DestroyUnitObjective)
                        node.TargetUnits = list.OfType<SavedUnit>().Select(u => u.UniqueName).ToList();
                    if (objective is CompleteOtherObjectiveObjective other)
                        node.TargetObjectives = other.TargetObjectives.Select(o => o.SavedObjective.UniqueName).ToList();
                }
                if (objective is ReachUnitsObjective)
                    node.TargetUnits = ((List<ReachUnitsObjective.TargetUnit>)GetField(objective, "targets"))
                        .Where(t => t.Unit != null).Select(t => t.Unit.UniqueName).ToList();
                graph.Objectives.Add(node);
            }

            foreach (Outcome outcome in mission.AllOutcomes)
            {
                var node = new OutcomeNode { Name = outcome.SavedOutcome.UniqueName };
                switch (outcome)
                {
                    case StartObjectiveOutcome start:
                        node.Runs = Names(start.objectivesToStart);
                        break;
                    case CompleteObjectiveOutcome complete:
                        // "Stop" never runs anything. "Complete" runs the objective's outcomes even if it never started.
                        var mode = (ValueWrapperEnum<CompleteObjectiveOutcome.Options>)GetField(complete, "options");
                        if (mode.Value == CompleteObjectiveOutcome.Options.Complete) node.Runs = Names(complete.objectivesToStart);
                        break;
                    case SpawnUnitOutcome spawn:
                        node.IsSpawn = true;
                        var groups = new HashSet<string>(spawn.GroupsToSpawn.Select(g => g.UniqueName));
                        node.Spawns = spawn.UnitsToSpawn
                            .Concat(units.Where(u => !string.IsNullOrEmpty(u.groupUniqueName) && groups.Contains(u.groupUniqueName)))
                            .Select(u => u.UniqueName).Distinct().ToList();
                        break;
                    case EndGameOutcome _:
                        node.EndsGame = true;
                        break;
                }
                graph.Outcomes.Add(node);
            }
            return graph;
        }

        private static object GetField(object instance, string name)
        {
            // Private fields are only visible on the type that declares them.
            for (Type type = instance.GetType(); type != null; type = type.BaseType)
            {
                FieldInfo field = type.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                if (field != null) return field.GetValue(instance);
            }
            return null;
        }

        private static List<string> Names(IEnumerable<Objective> objectives) =>
            (objectives ?? Enumerable.Empty<Objective>()).Select(o => o.SavedObjective.UniqueName).ToList();
    }
}
