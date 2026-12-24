using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using MissionAutopilot.Core;
using MissionAutopilot.Game;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using NuclearOption.SavedMission.Outcomes;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// Applies plans to a real mission object, saves it to JSON and loads it back with the game's code,
/// then plays it with the game's MissionRunner.
/// </summary>
internal sealed class Simulation
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    public readonly List<string> Log = new List<string>();
    public readonly HashSet<string> Alive = new HashSet<string>();
    public string Winner;
    public Mission Mission = new Mission("Test", skipAfterLoad: true);
    private MissionRunner runner;
    private readonly Dictionary<object, Vector3> positions = new Dictionary<object, Vector3>();
    private readonly Dictionary<string, List<Player>> players = new Dictionary<string, List<Player>>();
    private Vector3 velocity;
    private readonly MissionManager manager = Create<MissionManager>();
    private static Dictionary<string, FactionHQ> hqs;

    public Simulation(params string[] units)
    {
        World.Now = 0f;
        typeof(GameManager).GetProperty("gameState").SetValue(null, GameState.SinglePlayer);
        FactionRegistry.Clear();
        UnitRegistry.allUnits.Clear();
        ((System.Collections.IDictionary)typeof(UnitRegistry).GetField("uniqueNameLookup", Any).GetValue(null)).Clear();
        hqs = new Dictionary<string, FactionHQ>();
        foreach (string name in new[] { "Boscali", "Primeva" })
        {
            var faction = Create<Faction>();
            faction.factionName = name;
            var hq = Create<FactionHQ>();
            hq.faction = faction;
            hqs[name] = hq;
            FactionRegistry.RegisterFaction(faction, hq);
            Mission.factions.Add(new MissionFaction(name));
        }
        NetworkSceneSingleton<Spawner>.i = Create<Spawner>();
        typeof(MissionManager).GetProperty("CurrentMission").SetValue(null, Mission);
        foreach (string unit in units)
            Mission.vehicles.Add(new SavedVehicle { private_uniqueName = unit, type = "Truck", PlacementType = PlacementType.Custom });
        Mission.LoadErrors = new LoadErrors();
        Mission.RuntimeObjectives = MissionObjectivesFactory.Load(Mission);

        World.Players = hq => players.TryGetValue(((FactionHQ)hq).faction.factionName, out List<Player> list) ? list : new List<Player>();
        World.Position = unit => new GlobalPosition(positions.TryGetValue(unit, out Vector3 position) ? position : Vector3.zero);
        World.Velocity = _ => velocity;
        World.Message = text => Note("say " + text);
        World.EndGame = (hq, type) =>
        {
            Winner ??= ((FactionHQ)hq).faction.factionName + " " + (EndType)type;
            Note("end " + Winner);
        };
        World.Spawn = (_, saved) => SpawnUnit((SavedUnit)saved);
    }

    /// <summary>Puts the player's aircraft somewhere and lets the mission notice.</summary>
    public void FlyTo(float x, float y, float z, string faction = "Boscali")
    {
        if (!players.TryGetValue(faction, out List<Player> list))
        {
            var aircraft = Create<Aircraft>();
            typeof(Unit).GetProperty("rb").SetValue(aircraft, Create<Rigidbody>());
            var player = Create<Player>();
            typeof(Player).GetProperty("Aircraft").SetValue(player, aircraft);
            players[faction] = list = new List<Player> { player };
        }
        var target = new Vector3(x, y, z);
        positions.TryGetValue(list[0].Aircraft, out Vector3 before);
        velocity = target - before;
        positions[list[0].Aircraft] = target;
        Run(1f);
    }

    public void Place(string unit, float x, float y, float z)
    {
        UnitRegistry.TryGetUnit(unit, out Unit live);
        positions[live] = new Vector3(x, y, z);
    }

    public MissionObjectives Objectives => Mission.RuntimeObjectives;

    public int Replace(Plan plan)
    {
        foreach (OutcomeSpec outcome in plan.Outcomes) outcome.Delay = 0f;
        return PlanApplier.Apply(Objectives, Mission.vehicles, FactionRegistry.airbaseLookup.Values.Select(a => a.SavedAirbase), manager, plan, replace: true);
    }

    public void Apply(params Plan[] plans)
    {
        foreach (Plan plan in plans)
        {
            // Delays use Unity's player loop, which doesn't exist here.
            foreach (OutcomeSpec outcome in plan.Outcomes) outcome.Delay = 0f;
            PlanApplier.Apply(Objectives, Mission.vehicles, FactionRegistry.airbaseLookup.Values.Select(a => a.SavedAirbase), manager, plan);
        }
    }

    public void AddAirbase(string name, string owner)
    {
        var airbase = Create<Airbase>();
        typeof(Airbase).GetProperty(nameof(Airbase.SavedAirbase)).SetValue(airbase, new SavedAirbase { UniqueName = name });
        FactionRegistry.airbaseLookup[name] = airbase;
        Capture(name, owner);
    }

    public void Capture(string name, string owner) =>
        typeof(Airbase).GetProperty(nameof(Airbase.CurrentHQ)).SetValue(FactionRegistry.airbaseLookup[name], hqs[owner]);

    public void SetScore(string faction, float score) => hqs[faction].factionScore = score;

    public List<Problem> Check() => Checker.Check(GraphReader.Read(Objectives, Mission.vehicles));

    /// <summary>Save, reload from JSON, and start.</summary>
    public string Start()
    {
        MissionObjectivesFactory.Save(Mission, Objectives);
        if (Mission.SaveErrors.AnyMessages()) throw new Exception("Save errors: " + string.Join("; ", Mission.SaveErrors.Errors));
        string json = NewtonsoftHelper.ToJson(Mission, true);
        Mission = NewtonsoftHelper.FromJson<Mission>(json);
        foreach (SavedVehicle vehicle in Mission.vehicles) vehicle.PlacementType = PlacementType.Custom;
        typeof(MissionManager).GetProperty("CurrentMission").SetValue(null, Mission);
        Mission.LoadErrors = new LoadErrors();
        Mission.RuntimeObjectives = MissionObjectivesFactory.Load(Mission);
        if (Mission.LoadErrors.AnyMessages()) throw new Exception("Load warnings: " + string.Join("; ", Mission.LoadErrors.Warnings));
        foreach (Objective objective in Objectives.AllObjectives) objective.MissionManager = manager;

        MissionObjectivesFactory.AddStartingUnits(Objectives, Mission.vehicles.Cast<SavedUnit>().ToList(), Mission.unitGroups);
        runner = new MissionRunner(Objectives);
        typeof(MissionManager).GetProperty("Runner").SetValue(null, runner);
        runner.OnMissionStart();
        Run(0);
        return json;
    }

    /// <summary>Runs four updates a second. Stops at the end of the game, like the real one.</summary>
    public void Run(float seconds)
    {
        for (float end = World.Now + seconds; Winner == null;)
        {
            runner.Update();
            if (World.Now >= end) break;
            World.Now += 0.25f;
        }
    }

    public void Kill(params string[] units)
    {
        foreach (string name in units)
        {
            if (!Alive.Remove(name)) throw new Exception(name + " isn't alive");
            UnitRegistry.TryGetUnit(name, out Unit unit);
            unit.disabled = true;
        }
        Run(1f);
    }

    /// <summary>What players see in their objective list and on their HUD.</summary>
    public string Visible => string.Join(",", runner.ActiveObjectives.Where(o => !o.SavedObjective.Hidden).Select(o => o.SavedObjective.DisplayName));

    public List<string> Active => runner.ActiveObjectives.Select(o => o.SavedObjective.DisplayName).ToList();

    public bool Said(string part) => Log.Any(l => l.Contains("say") && l.Contains(part));

    private void SpawnUnit(SavedUnit saved)
    {
        Unit unit = Create<GroundVehicle>();
        saved.Unit = unit;
        UnitRegistry.RegisterUniqueName(saved.UniqueName, unit);
        Alive.Add(saved.UniqueName);
        Note("spawn " + saved.UniqueName);
    }

    private void Note(string text) => Log.Add($"{World.Now:0.##} {text}");

    /// <summary>Skips constructors, and sets the native pointer so Unity doesn't treat the object as null.</summary>
    private static T Create<T>() where T : UnityEngine.Object
    {
        var value = (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
        typeof(UnityEngine.Object).GetField("m_CachedPtr", Any).SetValue(value, (IntPtr)1);
        return value;
    }
}
