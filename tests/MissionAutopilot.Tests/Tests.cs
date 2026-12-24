using System;
using System.Collections.Generic;
using System.Linq;
using MissionAutopilot.Core;
using MissionAutopilot.Game;
using NuclearOption.SavedMission;

internal static class Tests
{
    private const string Blue = "Boscali", Red = "Primeva";
    private static readonly string[] None = new string[0];

    private static void Expect(bool condition, string what)
    {
        if (!condition) throw new Exception("Expected: " + what);
    }

    private static void Equal<T>(T expected, T actual, string what) => Expect(Equals(expected, actual), $"{what} = {expected}, got {actual}");

    private static Stage Units(params string[] units) => new Stage { Units = units.ToList() };

    public static void DestroyingEverythingWins()
    {
        var sim = new Simulation("a", "b", "c");
        sim.Apply(Recipes.DestroyToWin(1, null, new[] { "a", "b" }, Blue, 1f, "", "Well done"));
        sim.Start();
        Equal(3, sim.Alive.Count, "units at start");
        sim.Kill("a");
        Equal(null, sim.Winner, "winner after one kill");
        sim.Kill("b");
        Equal("Boscali Victory", sim.Winner, "winner");
        Expect(sim.Said("Well done"), "the message shows");
    }

    public static void PercentIsRoundedUp()
    {
        var sim = new Simulation("a", "b", "c", "d", "e");
        sim.Apply(Recipes.DestroyToWin(1, null, new[] { "a", "b", "c", "d", "e" }, Blue, 0.5f, "", ""));
        sim.Start();
        sim.Kill("e", "b");
        Equal(null, sim.Winner, "winner at 2 of 5");
        sim.Kill("c");
        Equal("Boscali Victory", sim.Winner, "winner at 3 of 5");
    }

    public static void ProtectedUnitsDyingLosesTheGame()
    {
        var sim = new Simulation("base");
        sim.Apply(Recipes.DestroyToWin(1, null, new[] { "base" }, Red, 1f, "Attack", "Base lost", hidden: true));
        Expect(sim.Objectives.AllObjectives.Last().SavedObjective.Hidden, "the objective is hidden");
        sim.Start();
        sim.Kill("base");
        Equal("Primeva Victory", sim.Winner, "winner");
    }

    public static void CapturingAllAirbasesWins()
    {
        var sim = new Simulation();
        sim.AddAirbase("North", Red);
        sim.AddAirbase("South", Red);
        sim.Apply(Recipes.CaptureToWin(1, null, new[] { "North", "South" }, Blue, ""));
        sim.Start();
        sim.Capture("North", Blue);
        sim.Run(2);
        Equal(null, sim.Winner, "winner with one base");
        sim.Capture("South", Blue);
        sim.Run(2);
        Equal("Boscali Victory", sim.Winner, "winner");
    }

    public static void FrontLineUnlocksOneStageAtATime()
    {
        var sim = new Simulation("a", "b", "c");
        sim.AddAirbase("Main", Red);
        var last = new Stage { Name = "HQ", Units = { "c" }, Airbases = { "Main" } };
        sim.Apply(Recipes.FrontLine(1, null, Blue, new[] { Units("a"), Units("b"), last }, 1f, true, true));
        sim.Start();
        Equal("Destroy Stage 1", string.Join(",", sim.Active), "active at start");
        sim.Kill("a");
        Equal("Destroy Stage 2", string.Join(",", sim.Active), "active after stage 1");
        sim.Kill("b");
        Expect(sim.Active.Contains("Destroy HQ") && sim.Active.Contains("Capture HQ"), "stage 3 needs both");
        sim.Kill("c");
        Equal(null, sim.Winner, "winner before the capture");
        sim.Capture("Main", Blue);
        sim.Run(2);
        Equal("Boscali Victory", sim.Winner, "winner");
    }

    public static void StageDestroyedEarlyIsSkippedNotStuck()
    {
        var sim = new Simulation("a", "b");
        sim.Apply(Recipes.FrontLine(1, null, Blue, new[] { Units("a"), Units("b") }, 1f, true, false));
        sim.Start();
        sim.Kill("b");
        Equal(null, sim.Winner, "winner with stage 1 standing");
        sim.Kill("a");
        Equal("Boscali Victory", sim.Winner, "winner");
    }

    public static void WavesSpawnInTurn()
    {
        var sim = new Simulation("a1", "a2", "b1", "c1");
        sim.Apply(Recipes.Waves(1, null, Blue, new[] { Units("a1", "a2"), Units("b1"), Units("c1") }, 0.5f, 10, 20, true, true));
        sim.Start();
        Equal(0, sim.Alive.Count, "units at start");
        sim.Run(11);
        Equal(2, sim.Alive.Count, "units after the first delay");
        sim.Run(60);
        Equal(2, sim.Alive.Count, "units while wave 1 stands");
        sim.Kill("a1");
        sim.Run(18);
        Expect(!sim.Alive.Contains("b1"), "wave 2 waits for the break");
        sim.Run(3);
        Expect(sim.Alive.Contains("b1"), "wave 2 is here");
        sim.Kill("b1");
        sim.Run(21);
        Expect(sim.Said("Final wave"), "the last wave is announced");
        sim.Kill("c1");
        Equal("Boscali Victory", sim.Winner, "winner");
    }

    public static void ReinforcementsArriveWhenTriggered()
    {
        var sim = new Simulation("outpost", "convoy", "depot");
        sim.Apply(Recipes.SpawnLater(1, null, new[] { "outpost" }, 1f, 30, new[] { "convoy" }, 0, "Convoy inbound", new[] { "depot" }));
        sim.Start();
        sim.Run(100);
        Expect(!sim.Alive.Contains("convoy"), "nothing comes before the trigger");
        sim.Kill("outpost");
        sim.Run(31);
        Expect(sim.Alive.Contains("convoy") && sim.Said("Convoy inbound"), "the convoy arrives");
    }

    public static void ReinforcementsCanBeCalledOffDuringTheDelay()
    {
        var sim = new Simulation("outpost", "convoy", "depot");
        sim.Apply(Recipes.SpawnLater(1, null, new[] { "outpost" }, 1f, 30, new[] { "convoy" }, 0, "", new[] { "depot" }));
        sim.Start();
        sim.Kill("outpost");
        sim.Kill("depot");
        sim.Run(100);
        Expect(!sim.Alive.Contains("convoy"), "the convoy never comes");
    }

    public static void ReinforcementsCanBeCalledOffBeforeTheTrigger()
    {
        var sim = new Simulation("outpost", "convoy", "depot");
        sim.Apply(Recipes.SpawnLater(1, null, new[] { "outpost" }, 1f, 30, new[] { "convoy" }, 0, "", new[] { "depot" }));
        sim.Start();
        sim.Kill("depot");
        sim.Kill("outpost");
        sim.Run(100);
        Expect(!sim.Alive.Contains("convoy"), "the convoy never comes");
    }

    public static void RandomPickSpawnsOnlyThatMany()
    {
        var sim = new Simulation("a", "b", "c", "d");
        sim.Apply(Recipes.SpawnLater(1, null, None, 1f, 5, new[] { "a", "b", "c", "d" }, 2, "", None));
        sim.Start();
        sim.Run(10);
        Equal(2, sim.Alive.Count, "units spawned");
    }

    public static void ScoreAndTimeLimitEndTheGame()
    {
        var score = new Simulation();
        score.Apply(Recipes.ScoreToWin(1, null, new[] { Blue, Red }, 100));
        score.Start();
        score.Run(5);
        Equal(null, score.Winner, "winner at 0 points");
        score.SetScore(Red, 101);
        score.Run(1);
        Equal("Primeva Victory", score.Winner, "winner on points");

        var time = new Simulation();
        time.Apply(Recipes.TimeLimit(1, null, 60, Blue, "Time"));
        time.Start();
        time.Run(59);
        Equal(null, time.Winner, "winner before time");
        time.Run(3);
        Equal("Boscali Victory", time.Winner, "winner on time");
    }

    public static void RecipesCanFollowAnExistingObjective()
    {
        var sim = new Simulation("a", "b");
        Plan first = Recipes.SpawnLater(1, null, new[] { "a" }, 1f, 5, None, 0, "Now kill b", None);
        sim.Apply(first);
        sim.Apply(Recipes.DestroyToWin(2, first.Objectives.First(o => o.Kind == ObjectiveKind.Wait).Name, new[] { "b" }, Blue, 1f, "", ""));
        Expect(sim.Check().All(p => !p.IsError), "no errors");
        sim.Start();
        sim.Run(5);
        Expect(!sim.Active.Contains("Destroy the targets"), "it hasn't started yet");
        sim.Kill("a");
        sim.Run(7);
        sim.Kill("b");
        Equal("Boscali Victory", sim.Winner, "winner");
    }

    private static MissionSnapshot TwoSides()
    {
        var snapshot = new MissionSnapshot { Factions = { Blue, Red } };
        void Add(string name, string faction, float z, bool late = false) => snapshot.Units.Add(new UnitInfo
            { Name = name, Faction = faction, Class = UnitClass.Vehicle, Z = z, SpawnsLater = late });
        Add("b1", Blue, 0); Add("b2", Blue, 100); Add("b3", Blue, 5000);
        Add("r3", Red, 60000); Add("r1", Red, 20000); Add("r2", Red, 21000); Add("r4", Red, 61000);
        Add("late", Red, 30000, late: true);
        return snapshot;
    }

    public static void StrikeDraftCanBeWonAndLost()
    {
        foreach (bool win in new[] { true, false })
        {
            var sim = new Simulation("b1", "b2", "b3", "r1", "r2", "r3", "r4", "late");
            var notes = new List<string>();
            List<Plan> plans = AutoDraft.Create(1, TwoSides(), new DraftOptions { Player = Blue, Percent = 1f }, notes);
            sim.Apply(plans.ToArray());
            Equal(0, sim.Check().Count, "problems");
            sim.Start();
            sim.Run(6);
            Expect(sim.Said("You are fighting for Boscali"), "the briefing shows");
            if (win) sim.Kill("r1", "r2", "r3", "r4");
            else sim.Kill("b1", "b2", "b3");
            Equal(win ? "Boscali Victory" : "Primeva Victory", sim.Winner, "winner");
        }
    }

    public static void EscalationDraftGoesNearestFirstForBothSides()
    {
        List<Stage> stages = AutoDraft.BuildStages(TwoSides(), Blue, TwoSides().Units.Where(u => u.Faction == Red && !u.SpawnsLater).ToList(), new List<AirbaseInfo>(), 2);
        Equal("r1,r2|r3,r4", string.Join("|", stages.Select(s => string.Join(",", s.Units))), "Boscali's stages");

        var sim = new Simulation("b1", "b2", "b3", "r1", "r2", "r3", "r4", "late");
        sim.Apply(AutoDraft.Create(1, TwoSides(), new DraftOptions { Player = Blue, Style = DraftStyle.Escalation, Stages = 2, Percent = 1f }, new List<string>()).ToArray());
        Equal(0, sim.Check().Count, "problems");
        sim.Start();
        sim.Kill("b3");
        sim.Kill("r1", "r2");
        Equal(null, sim.Winner, "winner after the first stages");
        sim.Kill("b1", "b2");
        Equal("Primeva Victory", sim.Winner, "winner");
    }

    public static void StagesNeverLoseOrRepeatATarget()
    {
        var random = new Random(1);
        for (int round = 0; round < 500; round++)
        {
            var snapshot = new MissionSnapshot { Factions = { Blue, Red } };
            int count = random.Next(1, 40), wanted = random.Next(1, 9);
            for (int i = 0; i < count; i++)
                snapshot.Units.Add(new UnitInfo { Name = "r" + i, Faction = Red, Class = UnitClass.Ship, X = random.Next(3) * 1000, Z = random.Next(5) * 1000 });
            List<Stage> stages = AutoDraft.BuildStages(snapshot, Blue, snapshot.Units, new List<AirbaseInfo>(), wanted);
            Expect(stages.Count >= 1 && stages.Count <= Math.Min(wanted, count) && stages.All(s => !s.IsEmpty), "1 to " + wanted + " filled stages");
            Expect(stages.SelectMany(s => s.Units).OrderBy(x => x).SequenceEqual(snapshot.Units.Select(u => u.Name).OrderBy(x => x)), "every target once");
        }
    }

    public static void RemovingABatchLeavesTheRest()
    {
        var sim = new Simulation("a", "b");
        sim.Apply(Recipes.DestroyToWin(1, null, new[] { "a" }, Blue, 1f, "", ""), Recipes.DestroyToWin(11, null, new[] { "b" }, Red, 1f, "", ""));
        sim.Objectives.AddNewObjective(SavedObjective.Create(SavedObjective.CreateSavedObjective(ObjectiveType.DestroyUnits, "Mine")));
        PlanApplier.Remove(sim.Objectives, 1);
        List<string> left = sim.Objectives.AllObjectives.Select(o => o.SavedObjective.UniqueName).ToList();
        Expect(left.Count == 3 && left.Contains("Mine") && left.Any(n => n.StartsWith("AUTO11 ")), "Mission Start, Mine and AUTO11 are left");
        Equal(1, sim.Objectives.StartObjective.Outcomes.Count, "outcomes on Mission Start");
        Equal(12, PlanApplier.NextId(sim.Objectives), "next id");
        sim.Start();
        sim.Kill("a");
        Equal(null, sim.Winner, "winner from the removed recipe");
        sim.Kill("b");
        Equal("Primeva Victory", sim.Winner, "winner");
    }

    public static void AFailedApplyChangesNothing()
    {
        var sim = new Simulation("a");
        int before = sim.Objectives.AllObjectives.Count + sim.Objectives.AllOutcomes.Count;
        bool threw = false;
        try { sim.Apply(Recipes.DestroyToWin(1, null, new[] { "a", "missing" }, Blue, 1f, "", "")); }
        catch (InvalidOperationException) { threw = true; }
        Expect(threw, "a missing unit is refused");
        Equal(before, sim.Objectives.AllObjectives.Count + sim.Objectives.AllOutcomes.Count, "items in the mission");
        Equal(0, sim.Objectives.StartObjective.Outcomes.Count, "outcomes on Mission Start");
    }

    public static void BadInputIsExplainedNotApplied()
    {
        Expect(!Recipes.DestroyToWin(1, null, None, Blue, 1f, "", "").IsValid, "no targets");
        Expect(!Recipes.DestroyToWin(1, null, new[] { "a" }, "None", 1f, "", "").IsValid, "no faction");
        Expect(!Recipes.Waves(1, null, Blue, new[] { Units("a"), Units("a") }, 1f, 0, 0, true, true).IsValid, "one unit in two waves");
        Expect(!Recipes.SpawnLater(1, null, new[] { "a" }, 1f, 0, new[] { "a" }, 0, "", None).IsValid, "a unit triggering itself");
        Expect(!Recipes.SpawnLater(1, null, None, 1f, 0, new[] { "a" }, 3, "", None).IsValid, "picking 3 of 1");
    }

    public static void CheckerFindsBrokenMissions()
    {
        var sim = new Simulation("a", "b");
        Expect(sim.Check().Any(p => p.Text.Contains("Nothing can end")), "a missing win condition");

        // The parent is removed, so the second batch can no longer start.
        Plan first = Recipes.SpawnLater(1, null, None, 1f, 5, None, 0, "hi", None);
        sim.Apply(first);
        sim.Apply(Recipes.SpawnLater(2, first.Objectives[0].Name, None, 1f, 5, new[] { "b" }, 0, "", None));
        Expect(sim.Check().All(p => !p.IsError), "no errors while the parent exists");
        PlanApplier.Remove(sim.Objectives, 1);
        Expect(sim.Check().Any(p => p.IsError && p.Text.Contains("never starts")), "an objective that never starts");
        Expect(sim.Check().Any(p => p.IsError && p.Text.Contains("never appear")), "units that never appear");

        // Deleting the last target makes the game complete the objective at once.
        sim.Apply(Recipes.DestroyToWin(3, null, new[] { "a" }, Blue, 1f, "", ""));
        sim.Objectives.ReferenceDestroyed(sim.Mission.vehicles[0]);
        Expect(sim.Check().Any(p => p.Text.Contains("completes instantly and ends the game")), "an instant win");
        sim.Start();
        sim.Run(1);
        Equal("Boscali Victory", sim.Winner, "the winner without firing a shot");
    }
}
