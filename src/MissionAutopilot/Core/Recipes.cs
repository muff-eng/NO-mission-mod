using System;
using System.Collections.Generic;
using System.Linq;

namespace MissionAutopilot.Core
{
    public sealed class Stage
    {
        public string Name = "";
        public List<string> Units = new List<string>();
        public List<string> Airbases = new List<string>();
        public bool IsEmpty => Units.Count == 0 && Airbases.Count == 0;
    }

    /// <summary>Turns a few choices into a complete, wired-up <see cref="Plan"/>.</summary>
    public static class Recipes
    {
        public static Plan DestroyToWin(int id, string parent, IList<string> targets, string winner,
            float percent, string objectiveText, string message, bool hidden = false)
        {
            var plan = new Plan(id, "Destroy to win (" + winner + ")", parent);
            NeedFaction(plan, winner, "who wins");
            Need(plan, targets.Count > 0, "Pick the units that must be destroyed.");
            if (!plan.IsValid) return plan;

            ObjectiveSpec destroy = Destroy(plan, Text(objectiveText, "Destroy the targets"), targets, winner, percent, hidden);
            plan.StartFirst(destroy);
            plan.ThenSay(destroy, message);
            plan.ThenEndGame(destroy);
            plan.Summary.Add($"{winner} wins when {Amount(targets.Count, percent)} destroyed.");
            if (hidden) plan.Summary.Add("Players don't see this objective, but " + winner + " AI will attack the targets.");
            return plan;
        }

        public static Plan CaptureToWin(int id, string parent, IList<string> airbases, string winner, string message)
        {
            var plan = new Plan(id, "Capture to win (" + winner + ")", parent);
            NeedFaction(plan, winner, "who wins");
            Need(plan, airbases.Count > 0, "Pick the airbases that must be captured.");
            if (!plan.IsValid) return plan;

            ObjectiveSpec capture = Capture(plan, "Capture the airbases", airbases, winner);
            plan.StartFirst(capture);
            plan.ThenSay(capture, message);
            plan.ThenEndGame(capture);
            plan.Summary.Add($"{winner} wins when it holds {(airbases.Count == 1 ? "the airbase" : "all " + airbases.Count + " airbases")} at once.");
            return plan;
        }

        /// <summary>Escalation-style chain: clearing one stage unlocks the next.</summary>
        public static Plan FrontLine(int id, string parent, string attacker, IList<Stage> stages, float percent,
            bool lastStageWins, bool announce)
        {
            var plan = new Plan(id, "Front line (" + attacker + ")", parent);
            NeedFaction(plan, attacker, "who attacks");
            Need(plan, stages.Count > 0, "Add at least one stage.");
            for (int i = 0; i < stages.Count; i++)
                Need(plan, !stages[i].IsEmpty, $"Stage {i + 1} has no units or airbases.");
            if (!plan.IsValid) return plan;

            ObjectiveSpec previous = null;
            for (int i = 0; i < stages.Count; i++)
            {
                Stage stage = stages[i];
                string name = Text(stage.Name, "Stage " + (i + 1));
                var parts = new List<ObjectiveSpec>();
                if (stage.Units.Count > 0) parts.Add(Destroy(plan, "Destroy " + name, stage.Units, attacker, percent, false));
                if (stage.Airbases.Count > 0) parts.Add(Capture(plan, "Capture " + name, stage.Airbases, attacker));

                ObjectiveSpec done = parts[0];
                if (parts.Count > 1)
                {
                    done = plan.AddObjective(ObjectiveKind.AllOf, name + " cleared");
                    done.Faction = attacker;
                    done.Targets.AddRange(parts.Select(x => x.Name));
                    parts.Add(done);
                }

                if (previous == null) foreach (ObjectiveSpec part in parts) plan.StartFirst(part);
                else plan.ThenStart(previous, parts.ToArray());

                bool last = i == stages.Count - 1;
                if (announce) plan.ThenSay(done, last && lastStageWins ? $"{attacker} has broken through." : $"{attacker} cleared {name}.");
                plan.Summary.Add($"{i + 1}. {attacker}: {Describe(stage, percent)}");
                previous = done;
            }
            if (lastStageWins)
            {
                plan.ThenEndGame(previous);
                plan.Summary.Add($"Clearing the last stage wins the game for {attacker}.");
            }
            return plan;
        }

        /// <summary>Each wave spawns once enough of the wave before it is gone.</summary>
        public static Plan Waves(int id, string parent, string defender, IList<Stage> waves, float percent,
            float firstDelay, float gap, bool lastWaveWins, bool announce)
        {
            var plan = new Plan(id, "Waves (" + waves.Count + ")", parent);
            if (lastWaveWins) NeedFaction(plan, defender, "who fights the waves");
            Need(plan, waves.Count > 0, "Add at least one wave.");
            for (int i = 0; i < waves.Count; i++) Need(plan, waves[i].Units.Count > 0, $"Wave {i + 1} has no units.");
            var seen = new HashSet<string>();
            Need(plan, waves.SelectMany(x => x.Units).All(seen.Add), "A unit is in more than one wave. Units can only spawn once.");
            if (!plan.IsValid) return plan;

            ObjectiveSpec previous = null;
            for (int i = 0; i < waves.Count; i++)
            {
                float delay = Math.Max(1f, i == 0 ? firstDelay : gap);
                bool last = i == waves.Count - 1;
                ObjectiveSpec wait = plan.Wait("Wave " + (i + 1) + " timer", delay);
                ObjectiveSpec fight = Destroy(plan, "Destroy wave " + (i + 1), waves[i].Units, defender, percent, false);
                Spawn(plan, wait, "Spawn wave " + (i + 1), waves[i].Units, 0);
                if (announce) plan.ThenSay(wait, last ? "Final wave incoming." : $"Wave {i + 1} incoming.");
                plan.ThenStart(wait, fight);

                if (previous == null) plan.StartFirst(wait);
                else plan.ThenStart(previous, wait);
                plan.Summary.Add($"Wave {i + 1}: {Count(waves[i].Units.Count, "unit")} {(i == 0 ? "after" : "once " + PercentText(percent) + " of wave " + i + " is gone, plus")} {Time(delay)}.");
                previous = fight;
            }
            if (lastWaveWins)
            {
                plan.ThenEndGame(previous);
                plan.Summary.Add($"{defender} wins after the last wave.");
            }
            return plan;
        }

        /// <summary>
        /// Optional trigger, then a delay, then a spawn and/or a message.
        /// Destroying every unit in <paramref name="cancelTargets"/> first calls it off.
        /// </summary>
        public static Plan SpawnLater(int id, string parent, IList<string> triggerTargets, float triggerPercent,
            float delay, IList<string> spawn, int pickCount, string message, IList<string> cancelTargets)
        {
            var plan = new Plan(id, spawn.Count > 0 ? "Spawn later" : "Timed message", parent);
            Need(plan, spawn.Count > 0 || !string.IsNullOrWhiteSpace(message), "Pick units to spawn or write a message.");
            Need(plan, !triggerTargets.Intersect(spawn).Any(), "The trigger group can't include units that haven't spawned yet.");
            Need(plan, !cancelTargets.Intersect(spawn).Any(), "The cancel group can't include units that haven't spawned yet.");
            Need(plan, pickCount <= spawn.Count, "Can't pick more units than the group has.");
            if (!plan.IsValid) return plan;

            // These objectives have no faction on purpose. MissionRunner.StopObjective throws for an
            // objective whose faction has never had an active one, which would break the cancel group.
            ObjectiveSpec wait = plan.Wait("Spawn timer", Math.Max(1f, delay));
            var stoppable = new List<ObjectiveSpec> { wait };
            if (triggerTargets.Count > 0)
            {
                ObjectiveSpec trigger = Destroy(plan, "Trigger", triggerTargets, "", triggerPercent, true);
                plan.StartFirst(trigger);
                plan.ThenStart(trigger, wait);
                stoppable.Insert(0, trigger);
            }
            else plan.StartFirst(wait);

            string units = pickCount > 0 ? $"{pickCount} random of {spawn.Count} units" : Count(spawn.Count, "unit");
            string what = spawn.Count > 0 ? units + " spawn" + (pickCount == 0 && spawn.Count == 1 ? "s" : "") : "The message shows";
            string when = triggerTargets.Count > 0 ? $" after {Amount(triggerTargets.Count, triggerPercent)} destroyed" : "";
            plan.Summary.Add($"{what} {Time(wait.Seconds)}{when}{(plan.AtMissionStart ? "" : " (once \"" + parent + "\" completes)")}.");
            if (spawn.Count > 0) Spawn(plan, wait, "Spawn", spawn, pickCount);
            plan.ThenSay(wait, message);

            if (cancelTargets.Count > 0)
            {
                ObjectiveSpec cancel = Destroy(plan, "Call off", cancelTargets, "", 1f, true);
                OutcomeSpec stop = plan.AddOutcome(OutcomeKind.Stop, "Call off spawn");
                stop.Targets.AddRange(stoppable.Select(x => x.Name));
                plan.Then(cancel, stop);
                plan.StartFirst(cancel);
                plan.Summary.Add($"Called off if {Amount(cancelTargets.Count, 1f)} destroyed first.");
            }
            return plan;
        }

        public static Plan ScoreToWin(int id, string parent, IList<string> factions, float score)
        {
            var plan = new Plan(id, "Score to win", parent);
            Need(plan, factions.Count > 0, "Pick at least one faction.");
            Need(plan, score > 0, "The score must be above 0.");
            if (!plan.IsValid) return plan;
            foreach (string faction in factions)
            {
                ObjectiveSpec reach = plan.AddObjective(ObjectiveKind.Score, faction + " reach " + score + " points");
                reach.Faction = faction;
                reach.Score = score;
                reach.Hidden = false;
                plan.StartFirst(reach);
                plan.ThenSay(reach, faction + " reached the target score.");
                plan.ThenEndGame(reach);
            }
            plan.Summary.Add($"First of {string.Join(" / ", factions)} to pass {score} points wins.");
            return plan;
        }

        public static Plan TimeLimit(int id, string parent, float seconds, string winner, string message)
        {
            var plan = new Plan(id, "Time limit", parent);
            NeedFaction(plan, winner, "who wins when time runs out");
            Need(plan, seconds > 0, "The time must be above 0.");
            if (!plan.IsValid) return plan;
            ObjectiveSpec wait = plan.Wait("Time limit", seconds);
            wait.Faction = winner;
            plan.StartFirst(wait);
            plan.ThenSay(wait, message);
            plan.ThenEndGame(wait);
            plan.Summary.Add($"{winner} wins after {Time(seconds)}.");
            return plan;
        }

        private static ObjectiveSpec Destroy(Plan plan, string label, IEnumerable<string> targets, string faction, float percent, bool hidden)
        {
            ObjectiveSpec destroy = plan.AddObjective(ObjectiveKind.Destroy, label);
            destroy.Faction = faction ?? "";
            destroy.Hidden = hidden;
            destroy.Order = percent >= 0.999f ? Order.All : Order.Some;
            destroy.Percent = percent;
            destroy.Targets.AddRange(targets.Distinct());
            return destroy;
        }

        private static ObjectiveSpec Capture(Plan plan, string label, IEnumerable<string> airbases, string faction)
        {
            ObjectiveSpec capture = plan.AddObjective(ObjectiveKind.Capture, label);
            capture.Faction = faction;
            capture.Hidden = false;
            capture.Targets.AddRange(airbases.Distinct());
            return capture;
        }

        private static void Spawn(Plan plan, ObjectiveSpec after, string label, IEnumerable<string> units, int pickCount)
        {
            OutcomeSpec spawn = plan.AddOutcome(OutcomeKind.Spawn, label);
            spawn.Targets.AddRange(units.Distinct());
            spawn.PickCount = pickCount;
            plan.Then(after, spawn);
        }

        private static void Need(Plan plan, bool ok, string error)
        {
            if (!ok) plan.Errors.Add(error);
        }

        private static void NeedFaction(Plan plan, string faction, string what) =>
            Need(plan, !string.IsNullOrEmpty(faction) && faction != "None" && faction != "Neutral", "Pick " + what + ".");

        private static string Describe(Stage stage, float percent)
        {
            var parts = new List<string>();
            if (stage.Units.Count > 0) parts.Add($"destroy {PercentText(percent)} of {Count(stage.Units.Count, "unit")}");
            if (stage.Airbases.Count > 0) parts.Add("capture " + Count(stage.Airbases.Count, "airbase"));
            return string.Join(" and ", parts) + ".";
        }

        private static string Text(string value, string fallback) => string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();

        private static string PercentText(float percent) => percent >= 0.999f ? "all" : (int)Math.Round(percent * 100) + "%";

        private static string Amount(int count, float percent) =>
            count == 1 ? "the target is" : $"{PercentText(percent)} of {count} targets are";

        private static string Count(int count, string noun) => count + " " + noun + (count == 1 ? "" : "s");

        public static string Time(float seconds)
        {
            int total = (int)Math.Round(seconds);
            if (total < 60) return total + "s";
            return total % 60 == 0 ? total / 60 + " min" : total / 60 + " min " + total % 60 + "s";
        }
    }
}
