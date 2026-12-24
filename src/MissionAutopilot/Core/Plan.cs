using System;
using System.Collections.Generic;
using System.Linq;

namespace MissionAutopilot.Core
{
    /// <summary>Same values as the game's CompleteOrder enum.</summary>
    public enum Order { Any = 0, All = 1, InOrder = 2, Some = 3 }

    public enum ObjectiveKind { Destroy, Capture, Wait, Score, AllOf, Reach, Meet }

    public enum OutcomeKind { Start, Stop, Message, Spawn, EndGame, Remove }

    /// <summary>A sphere in the world.</summary>
    public readonly struct Point
    {
        public readonly float X, Y, Z, Range;

        public Point(float x, float y, float z, float range)
        {
            X = x;
            Y = y;
            Z = z;
            Range = range;
        }
    }

    public sealed class ObjectiveSpec
    {
        public string Name;
        public ObjectiveKind Kind;
        public string Faction = "";
        public string Display = "";
        public bool Hidden = true;
        public Order Order = Order.All;
        /// <summary>0..1, only used with <see cref="Core.Order.Some"/>.</summary>
        public float Percent = 1f;
        /// <summary>Units, airbases or objectives, depending on <see cref="Kind"/>.</summary>
        public List<string> Targets = new List<string>();
        /// <summary>Reach only. A player aircraft has to enter them.</summary>
        public List<Point> Points = new List<Point>();
        /// <summary>Meet only: how close to fly past.</summary>
        public float Range;
        public float Seconds;
        public float Score;
        public List<string> Outcomes = new List<string>();
    }

    public sealed class OutcomeSpec
    {
        public string Name;
        public OutcomeKind Kind;
        /// <summary>Objectives or units, depending on <see cref="Kind"/>.</summary>
        public List<string> Targets = new List<string>();
        /// <summary>Spawn only: pick this many at random. 0 spawns all.</summary>
        public int PickCount;
        public string Text = "";
        public float Delay;
    }

    /// <summary>
    /// A batch of objectives and outcomes that is applied and removed as one.
    /// Every name carries the batch id, so batches survive saving and loading without a side file.
    /// </summary>
    public sealed class Plan
    {
        public const string MissionStart = "Mission Start";

        public readonly int Id;
        public readonly string Title;
        /// <summary>Existing objective whose completion starts this batch.</summary>
        public readonly string Parent;
        public readonly List<ObjectiveSpec> Objectives = new List<ObjectiveSpec>();
        public readonly List<OutcomeSpec> Outcomes = new List<OutcomeSpec>();
        /// <summary>What it does, in plain English.</summary>
        public readonly List<string> Summary = new List<string>();
        public readonly List<string> Errors = new List<string>();
        /// <summary>Likely mistakes that don't stop the plan from working.</summary>
        public readonly List<string> Warnings = new List<string>();
        public readonly OutcomeSpec Begin;

        private readonly HashSet<string> names = new HashSet<string>();

        public Plan(int id, string title, string parent)
        {
            Id = id;
            Title = title;
            Parent = string.IsNullOrEmpty(parent) ? MissionStart : parent;
            Begin = AddOutcome(OutcomeKind.Start, BeginLabel + title);
        }

        public bool AtMissionStart => Parent == MissionStart;

        public bool IsValid => Errors.Count == 0;

        private const string BeginLabel = "Begin: ";

        public static string Prefix(int id) => "AUTO" + id + " ";

        /// <summary>Reads the batch id back from a generated name.</summary>
        public static bool TryParseId(string name, out int id)
        {
            id = 0;
            if (name == null || !name.StartsWith("AUTO", StringComparison.Ordinal)) return false;
            int space = name.IndexOf(' ');
            return space > 4 && int.TryParse(name.Substring(4, space - 4), out id);
        }

        /// <summary>Reads the batch title back from the name of its first outcome.</summary>
        public static bool TryParseTitle(string name, out int id, out string title)
        {
            title = null;
            if (!TryParseId(name, out id)) return false;
            string rest = name.Substring(Prefix(id).Length);
            if (!rest.StartsWith(BeginLabel, StringComparison.Ordinal)) return false;
            title = rest.Substring(BeginLabel.Length);
            return true;
        }

        public static int NextId(IEnumerable<string> existingNames)
        {
            int max = 0;
            foreach (string name in existingNames)
                if (TryParseId(name, out int id)) max = Math.Max(max, id);
            return max + 1;
        }

        public ObjectiveSpec AddObjective(ObjectiveKind kind, string label)
        {
            var spec = new ObjectiveSpec { Name = Unique(label), Kind = kind, Display = label };
            Objectives.Add(spec);
            return spec;
        }

        public OutcomeSpec AddOutcome(OutcomeKind kind, string label)
        {
            var spec = new OutcomeSpec { Name = Unique(label), Kind = kind };
            Outcomes.Add(spec);
            return spec;
        }

        public ObjectiveSpec Wait(string label, float seconds)
        {
            ObjectiveSpec wait = AddObjective(ObjectiveKind.Wait, label);
            wait.Seconds = seconds;
            return wait;
        }

        public void Then(ObjectiveSpec objective, OutcomeSpec outcome) => objective.Outcomes.Add(outcome.Name);

        public void ThenStart(ObjectiveSpec from, params ObjectiveSpec[] next)
        {
            OutcomeSpec start = AddOutcome(OutcomeKind.Start, "Start " + next[0].Display);
            start.Targets.AddRange(next.Select(x => x.Name));
            Then(from, start);
        }

        public void ThenSay(ObjectiveSpec from, string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            OutcomeSpec message = AddOutcome(OutcomeKind.Message, "Message " + from.Display);
            message.Text = text.Trim();
            Then(from, message);
        }

        public void ThenEndGame(ObjectiveSpec from, float delay = 5f)
        {
            // The game ignores an End Game outcome when its objective has no faction.
            if (string.IsNullOrEmpty(from.Faction))
                throw new InvalidOperationException("End Game needs an objective with a faction: " + from.Name);
            OutcomeSpec end = AddOutcome(OutcomeKind.EndGame, from.Faction + " wins");
            end.Delay = delay;
            Then(from, end);
        }

        public void StartFirst(ObjectiveSpec objective) => Begin.Targets.Add(objective.Name);

        private string Unique(string label)
        {
            string stem = Prefix(Id) + label;
            string name = stem;
            for (int i = 2; !names.Add(name); i++) name = stem + " " + i;
            return name;
        }
    }
}
