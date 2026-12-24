using System;
using System.Collections.Generic;
using System.Linq;

namespace MissionAutopilot.Core
{
    [Flags]
    public enum UnitClass { None = 0, Building = 1, Ship = 2, Vehicle = 4, Aircraft = 8 }

    public sealed class UnitInfo
    {
        public string Name;
        public string Faction = "";
        public UnitClass Class;
        public float X, Z;
        /// <summary>Part of the map and not edited in this mission.</summary>
        public bool FromMap;
        /// <summary>Already in a Spawn Unit outcome, so it may never exist.</summary>
        public bool SpawnsLater;
    }

    public sealed class AirbaseInfo
    {
        public string Name;
        public string Faction = "";
        public float X, Z;
    }

    public sealed class MissionSnapshot
    {
        public List<string> Factions = new List<string>();
        public List<UnitInfo> Units = new List<UnitInfo>();
        public List<AirbaseInfo> Airbases = new List<AirbaseInfo>();
    }

    public enum DraftStyle { Strike, Escalation }

    public sealed class DraftOptions
    {
        public DraftStyle Style;
        public string Player = "";
        public UnitClass Targets = UnitClass.Building | UnitClass.Ship | UnitClass.Vehicle;
        public bool IncludeMapUnits;
        public bool CaptureAirbases;
        public int Stages = 3;
        public float Percent = 0.7f;
    }

    /// <summary>Writes a whole mission's logic from what has been placed.</summary>
    public static class AutoDraft
    {
        public static List<Plan> Create(int firstId, MissionSnapshot mission, DraftOptions options, List<string> notes)
        {
            var plans = new List<Plan>();
            string player = options.Player;
            if (string.IsNullOrEmpty(player))
            {
                notes.Add("Pick your faction first.");
                return plans;
            }
            List<UnitInfo> usable = mission.Units.Where(u =>
                (options.Targets & u.Class) != 0 && !u.SpawnsLater && (options.IncludeMapUnits || !u.FromMap)).ToList();

            foreach (string attacker in mission.Factions.OrderBy(f => f == player ? 0 : 1))
            {
                bool isPlayer = attacker == player;
                // The other side only has to beat the player.
                List<UnitInfo> targets = usable.Where(u => mission.Factions.Contains(u.Faction)
                    && u.Faction != attacker && (isPlayer || u.Faction == player)).ToList();
                List<AirbaseInfo> airbases = options.CaptureAirbases
                    ? mission.Airbases.Where(a => mission.Factions.Contains(a.Faction)
                        && a.Faction != attacker && (isPlayer || a.Faction == player)).ToList()
                    : new List<AirbaseInfo>();
                if (targets.Count == 0 && airbases.Count == 0)
                {
                    notes.Add(isPlayer
                        ? "No enemy targets found. Place some enemy units, or turn on more target types."
                        : $"{attacker} has nothing to attack, so you can't lose to it.");
                    continue;
                }

                int id = firstId + plans.Count;
                if (options.Style == DraftStyle.Strike)
                {
                    if (targets.Count > 0)
                        plans.Add(Recipes.DestroyToWin(id, null, Names(targets), attacker,
                            isPlayer ? options.Percent : 1f, isPlayer ? "Destroy enemy forces" : "Attack",
                            isPlayer ? "Enemy forces destroyed. Mission accomplished." : "Our forces have been destroyed.",
                            hidden: !isPlayer));
                    else
                        plans.Add(Recipes.CaptureToWin(id, null, airbases.Select(a => a.Name).ToList(), attacker, "All airbases captured."));
                    if (targets.Count > 0 && airbases.Count > 0)
                        plans.Add(Recipes.CaptureToWin(id + 1, null, airbases.Select(a => a.Name).ToList(), attacker, "All airbases captured."));
                }
                else
                {
                    List<Stage> stages = BuildStages(mission, attacker, targets, airbases, options.Stages);
                    plans.Add(Recipes.FrontLine(id, null, attacker, stages, options.Percent, lastStageWins: true, announce: true));
                }
            }

            if (plans.Count > 0)
            {
                string briefing = options.Style == DraftStyle.Strike
                    ? $"You are fighting for {player}. Check the map for your targets."
                    : $"You are fighting for {player}. Push the front line and break through.";
                plans.Add(Recipes.SpawnLater(firstId + plans.Count, null, new string[0], 1f, 5f, new string[0], 0, briefing, new string[0]));
            }
            return plans;
        }

        /// <summary>
        /// Orders targets from the attacker's side outward and cuts them at the widest gaps,
        /// so each stage is a natural cluster and the nearest one comes first.
        /// </summary>
        public static List<Stage> BuildStages(MissionSnapshot mission, string attacker,
            IList<UnitInfo> targets, IList<AirbaseInfo> airbases, int count)
        {
            List<Site> sites = targets.Select(u => new Site { Unit = u, X = u.X, Z = u.Z })
                .Concat(airbases.Select(a => new Site { Airbase = a, X = a.X, Z = a.Z })).ToList();
            if (sites.Count == 0) return new List<Stage>();

            List<Site> home = mission.Units.Where(u => u.Faction == attacker && u.Class != UnitClass.None)
                .Select(u => new Site { X = u.X, Z = u.Z })
                .Concat(mission.Airbases.Where(a => a.Faction == attacker).Select(a => new Site { X = a.X, Z = a.Z })).ToList();
            float dx = 0f, dz = 1f;
            if (home.Count > 0)
            {
                dx = sites.Average(s => s.X) - home.Average(s => s.X);
                dz = sites.Average(s => s.Z) - home.Average(s => s.Z);
            }
            foreach (Site site in sites) site.Depth = site.X * dx + site.Z * dz;
            sites = sites.OrderBy(s => s.Depth).ThenBy(s => s.Name, StringComparer.Ordinal).ToList();

            count = Math.Max(1, Math.Min(count, sites.Count));
            int minimum = Math.Max(1, sites.Count / (count * 2));
            var cuts = new List<int>();
            foreach (int i in Enumerable.Range(1, sites.Count - 1).OrderByDescending(i => sites[i].Depth - sites[i - 1].Depth).ThenBy(i => i))
            {
                if (cuts.Count == count - 1) break;
                // A cut may not leave a stage smaller than the minimum.
                if (cuts.Concat(new[] { 0, sites.Count }).All(c => Math.Abs(c - i) >= minimum)) cuts.Add(i);
            }
            cuts.Add(sites.Count);
            cuts.Sort();

            var stages = new List<Stage>();
            int from = 0;
            foreach (int cut in cuts)
            {
                List<Site> part = sites.GetRange(from, cut - from);
                stages.Add(new Stage
                {
                    Name = StageName(stages.Count, cuts.Count),
                    Units = part.Where(s => s.Unit != null).Select(s => s.Unit.Name).ToList(),
                    Airbases = part.Where(s => s.Airbase != null).Select(s => s.Airbase.Name).ToList(),
                });
                from = cut;
            }
            return stages;
        }

        private static string StageName(int index, int count)
        {
            if (count > 1 && index == count - 1) return "the enemy heartland";
            return index == 0 ? "the front line" : "defence line " + (index + 1);
        }

        private static List<string> Names(IEnumerable<UnitInfo> units) => units.Select(u => u.Name).ToList();

        private sealed class Site
        {
            public UnitInfo Unit;
            public AirbaseInfo Airbase;
            public float X, Z, Depth;
            public string Name => Unit?.Name ?? Airbase?.Name ?? "";
        }
    }
}
