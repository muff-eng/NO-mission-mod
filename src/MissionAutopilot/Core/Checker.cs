using System.Collections.Generic;
using System.Linq;

namespace MissionAutopilot.Core
{
    public sealed class ObjectiveNode
    {
        public string Name;
        public bool HasFaction;
        public bool NeedsFaction;
        /// <summary>The objective works from a target list, so an empty one completes at once.</summary>
        public bool UsesTargets;
        public int TargetCount;
        public List<string> TargetUnits = new List<string>();
        public List<string> TargetObjectives = new List<string>();
        public List<string> Outcomes = new List<string>();
    }

    public sealed class OutcomeNode
    {
        public string Name;
        public bool EndsGame;
        /// <summary>Objectives this starts, or completes on the spot.</summary>
        public List<string> Runs = new List<string>();
        public List<string> Spawns = new List<string>();
        public bool IsSpawn;
    }

    public sealed class MissionGraph
    {
        public List<ObjectiveNode> Objectives = new List<ObjectiveNode>();
        public List<OutcomeNode> Outcomes = new List<OutcomeNode>();
    }

    public sealed class Problem
    {
        public bool IsError;
        public string Text;
        /// <summary>Objective to open when the problem is clicked, if any.</summary>
        public string Objective;
    }

    /// <summary>Finds logic that loads fine but silently does nothing, or ends the mission by accident.</summary>
    public static class Checker
    {
        public static List<Problem> Check(MissionGraph graph)
        {
            var problems = new List<Problem>();
            void Add(bool error, string text, string objective = null) =>
                problems.Add(new Problem { IsError = error, Text = text, Objective = objective });

            Dictionary<string, ObjectiveNode> objectives = graph.Objectives.GroupBy(o => o.Name).ToDictionary(g => g.Key, g => g.First());
            Dictionary<string, OutcomeNode> outcomes = graph.Outcomes.GroupBy(o => o.Name).ToDictionary(g => g.Key, g => g.First());

            var live = new HashSet<string>();
            var liveOutcomes = new HashSet<string>();
            var queue = new Queue<string>();
            queue.Enqueue(Plan.MissionStart);
            while (queue.Count > 0)
            {
                string name = queue.Dequeue();
                if (!live.Add(name) || !objectives.TryGetValue(name, out ObjectiveNode node)) continue;
                foreach (string outcomeName in node.Outcomes)
                    if (liveOutcomes.Add(outcomeName) && outcomes.TryGetValue(outcomeName, out OutcomeNode outcome))
                        foreach (string next in outcome.Runs) queue.Enqueue(next);
            }

            HashSet<string> neverSpawns = new HashSet<string>(graph.Outcomes.Where(o => !liveOutcomes.Contains(o.Name)).SelectMany(o => o.Spawns));
            neverSpawns.ExceptWith(graph.Outcomes.Where(o => liveOutcomes.Contains(o.Name)).SelectMany(o => o.Spawns));

            foreach (ObjectiveNode node in graph.Objectives.Where(o => o.Name != Plan.MissionStart))
            {
                if (!live.Contains(node.Name))
                {
                    Add(true, $"\"{node.Name}\" never starts. Nothing runs it.", node.Name);
                    continue;
                }
                bool ends = node.Outcomes.Any(o => outcomes.TryGetValue(o, out OutcomeNode x) && x.EndsGame);
                if (node.UsesTargets && node.TargetCount == 0)
                    Add(true, $"\"{node.Name}\" has no targets, so it completes instantly{(ends ? " and ends the game" : "")}.", node.Name);
                if (node.NeedsFaction && !node.HasFaction)
                    Add(true, $"\"{node.Name}\" needs a faction or it won't run.", node.Name);
                else if (ends && !node.HasFaction)
                    Add(true, $"\"{node.Name}\" should end the game but has no faction, so nothing happens.", node.Name);
                int missing = node.TargetUnits.Count(neverSpawns.Contains);
                if (missing > 0)
                    Add(true, $"\"{node.Name}\" has {missing} target(s) that never spawn.", node.Name);
                int dead = node.TargetObjectives.Count(o => !live.Contains(o));
                if (dead > 0)
                    Add(true, $"\"{node.Name}\" waits for {dead} objective(s) that never start.", node.Name);
            }

            foreach (OutcomeNode node in graph.Outcomes.Where(o => o.IsSpawn))
            {
                if (node.Spawns.Count == 0) Add(false, $"Spawn outcome \"{node.Name}\" has no units.");
                else if (!liveOutcomes.Contains(node.Name))
                    Add(true, $"\"{node.Name}\" never runs, so its {node.Spawns.Count} unit(s) never appear.");
            }
            foreach (OutcomeNode node in graph.Outcomes.Where(o => !o.IsSpawn && !graph.Objectives.Any(x => x.Outcomes.Contains(o.Name))))
                Add(false, $"Outcome \"{node.Name}\" isn't attached to any objective.");

            bool canEnd = graph.Objectives.Any(o => live.Contains(o.Name) && o.HasFaction
                && o.Outcomes.Any(x => outcomes.TryGetValue(x, out OutcomeNode outcome) && outcome.EndsGame));
            if (!canEnd) Add(false, "Nothing can end this mission. Add a win condition.");
            return problems.OrderBy(p => p.IsError ? 0 : 1).ToList();
        }
    }
}
