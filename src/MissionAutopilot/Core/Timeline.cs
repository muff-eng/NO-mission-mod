using System;
using System.Collections.Generic;
using System.Linq;

namespace MissionAutopilot.Core
{
    public enum StepKind { TakeOff, FlyTo, Land, PickUp, Deliver, Destroy, Capture, Meet, Spawn, Wait, Message }

    /// <summary>An airbase of the current map, or any spot on the ground.</summary>
    public sealed class Place
    {
        public string Name = "";
        /// <summary>Unique name of the airbase. Empty for a spot.</summary>
        public string Airbase = "";
        public string Faction = "";
        public float X, Y, Z;
        /// <summary>How far runways and pads reach from the centre.</summary>
        public float Radius = 300f;
        /// <summary>How far the highest runway or pad is above the centre. Negative if they are all below it.</summary>
        public float Rise;
        public bool IsAirbase => !string.IsNullOrEmpty(Airbase);
    }

    public sealed class TimelineStep
    {
        public StepKind Kind;
        public Place Place;
        /// <summary>Targets, units to spawn or meet, or the cargo, depending on <see cref="Kind"/>.</summary>
        public List<string> Units = new List<string>();
        /// <summary>FlyTo and Meet: how close counts as there, in metres.</summary>
        public float Range = 5000f;
        /// <summary>Deliver only: 0 means landing, more allows an airdrop from below this height in metres.</summary>
        public float DropHeight;
        public float Percent = 1f;
        public float Seconds = 60f;
        /// <summary>Message steps show it. Other steps show it when they are done.</summary>
        public string Text = "";
    }

    /// <summary>Turns a list of events into objectives that follow one another.</summary>
    public static class Timeline
    {
        /// <summary>Radius of the spheres that stand in for flat planes. Large enough to be flat across an airfield.</summary>
        private const float PlaneRadius = 100000f;
        /// <summary>Height above the runway that counts as flying, and that still counts as on the ground.</summary>
        private const float AirborneHeight = 50f, GroundHeight = 16f;

        public static bool UsesPlace(StepKind kind) => kind == StepKind.TakeOff || kind == StepKind.FlyTo
            || kind == StepKind.Land || kind == StepKind.PickUp || kind == StepKind.Deliver || kind == StepKind.Capture;

        public static bool NeedsUnits(StepKind kind) => kind == StepKind.Destroy || kind == StepKind.Meet || kind == StepKind.Spawn;

        public static Plan Build(int id, string parent, string title, string side, IList<TimelineStep> steps, bool winAtEnd)
        {
            var plan = new Plan(id, "Timeline" + (string.IsNullOrWhiteSpace(title) ? "" : ": " + title.Trim()), parent);
            Validate(plan, side, steps);
            if (!plan.IsValid) return plan;

            ObjectiveSpec previous = null;
            for (int i = 0; i < steps.Count; i++)
            {
                TimelineStep step = steps[i];
                var starts = new List<ObjectiveSpec>();
                ObjectiveSpec done = AddStep(plan, side, step, starts);
                if (step.Kind != StepKind.Message) plan.ThenSay(done, step.Text);
                if (previous == null) foreach (ObjectiveSpec start in starts) plan.StartFirst(start);
                else plan.ThenStart(previous, starts.ToArray());
                plan.Summary.Add($"{i + 1}. {Describe(step)}");
                previous = done;
            }
            if (winAtEnd)
            {
                plan.ThenEndGame(previous);
                plan.Summary.Add($"{side} wins when the last event is done.");
            }
            return plan;
        }

        /// <returns>The objective that completes when the step is done. Fills in those that start with it.</returns>
        private static ObjectiveSpec AddStep(Plan plan, string side, TimelineStep step, List<ObjectiveSpec> starts)
        {
            Place place = step.Place;
            string label = Label(step);
            ObjectiveSpec main;
            switch (step.Kind)
            {
                case StepKind.TakeOff:
                    main = Detect(plan, side, label, place, starts);
                    main.Order = Order.Any;
                    // Above the field, or away from it in any direction, so flying out low also counts.
                    main.Points.Add(new Point(place.X, place.Y + place.Rise + AirborneHeight + PlaneRadius, place.Z, PlaneRadius));
                    float away = place.Radius + 1500f + PlaneRadius;
                    main.Points.Add(new Point(place.X + away, place.Y, place.Z, PlaneRadius));
                    main.Points.Add(new Point(place.X - away, place.Y, place.Z, PlaneRadius));
                    main.Points.Add(new Point(place.X, place.Y, place.Z + away, PlaneRadius));
                    main.Points.Add(new Point(place.X, place.Y, place.Z - away, PlaneRadius));
                    return main;

                case StepKind.Land:
                case StepKind.PickUp:
                case StepKind.Deliver:
                    main = Detect(plan, side, label, place, starts);
                    main.Points.Add(LowOver(place, step.Kind == StepKind.Deliver && step.DropHeight > 0f ? step.DropHeight : GroundHeight));
                    if (step.Units.Count > 0 && step.Kind != StepKind.Land)
                    {
                        bool delivered = step.Kind == StepKind.Deliver;
                        OutcomeSpec cargo = plan.AddOutcome(delivered ? OutcomeKind.Spawn : OutcomeKind.Remove, delivered ? "Unload cargo" : "Load cargo");
                        cargo.Targets.AddRange(step.Units);
                        plan.Then(main, cargo);
                    }
                    return main;

                case StepKind.FlyTo:
                    main = plan.AddObjective(ObjectiveKind.Reach, label);
                    main.Points.Add(new Point(place.X, place.Y, place.Z, step.Range));
                    break;
                case StepKind.Meet:
                    main = plan.AddObjective(ObjectiveKind.Meet, label);
                    main.Order = Order.Any;
                    main.Targets.AddRange(step.Units);
                    main.Range = step.Range;
                    break;
                case StepKind.Destroy:
                    main = plan.AddObjective(ObjectiveKind.Destroy, label);
                    main.Targets.AddRange(step.Units);
                    main.Order = step.Percent >= 0.999f ? Order.All : Order.Some;
                    main.Percent = step.Percent;
                    break;
                case StepKind.Capture:
                    main = plan.AddObjective(ObjectiveKind.Capture, label);
                    main.Targets.Add(place.Airbase);
                    break;
                default:
                    main = plan.Wait(label, step.Kind == StepKind.Wait ? Math.Max(1f, step.Seconds) : 1f);
                    main.Faction = side;
                    if (step.Kind == StepKind.Message) plan.ThenSay(main, step.Text);
                    if (step.Kind == StepKind.Spawn)
                    {
                        OutcomeSpec spawn = plan.AddOutcome(OutcomeKind.Spawn, label);
                        spawn.Targets.AddRange(step.Units);
                        plan.Then(main, spawn);
                    }
                    starts.Add(main);
                    return main;
            }
            main.Faction = side;
            main.Hidden = false;
            starts.Add(main);
            return main;
        }

        /// <summary>
        /// Adds a hidden objective to put detection spheres on, and the marker players see instead of them.
        /// The marker has no range, so only the hidden objective ends it.
        /// </summary>
        private static ObjectiveSpec Detect(Plan plan, string side, string label, Place place, List<ObjectiveSpec> starts)
        {
            ObjectiveSpec marker = plan.AddObjective(ObjectiveKind.Reach, label);
            marker.Faction = side;
            marker.Hidden = false;
            marker.Points.Add(new Point(place.X, place.Y, place.Z, 0f));

            ObjectiveSpec check = plan.AddObjective(ObjectiveKind.Reach, label + " (check)");
            check.Faction = side;
            OutcomeSpec clear = plan.AddOutcome(OutcomeKind.Stop, "Clear marker " + label);
            clear.Targets.Add(marker.Name);
            plan.Then(check, clear);

            starts.Add(marker);
            starts.Add(check);
            return check;
        }

        /// <summary>
        /// A sphere deep underground whose top is a shallow dome over the place:
        /// <paramref name="height"/> above the highest runway in the middle, and half that at the edge.
        /// </summary>
        private static Point LowOver(Place place, float height)
        {
            float radius = place.Radius * place.Radius / height + height / 4f;
            return new Point(place.X, place.Y + place.Rise + height - radius, place.Z, radius);
        }

        private static void Validate(Plan plan, string side, IList<TimelineStep> steps)
        {
            if (string.IsNullOrEmpty(side)) plan.Errors.Add("Pick your side.");
            if (steps.Count == 0) plan.Errors.Add("Add at least one event.");
            var spawned = new HashSet<string>();
            var captured = new HashSet<string>();
            for (int i = 0; i < steps.Count; i++)
            {
                TimelineStep step = steps[i];
                string at = $"Event {i + 1}: ";
                bool spawns = step.Kind == StepKind.Spawn || step.Kind == StepKind.Deliver;
                if (UsesPlace(step.Kind) && step.Place == null) plan.Errors.Add(at + "pick a place.");
                else if (step.Kind == StepKind.Capture && !step.Place.IsAirbase) plan.Errors.Add(at + "only airbases can be captured.");
                if (NeedsUnits(step.Kind) && step.Units.Count == 0) plan.Errors.Add(at + "select units in the editor and press Set.");
                if ((step.Kind == StepKind.FlyTo || step.Kind == StepKind.Meet) && step.Range <= 0f) plan.Errors.Add(at + "the distance must be above 0.");
                if (step.Kind == StepKind.Message && string.IsNullOrWhiteSpace(step.Text)) plan.Errors.Add(at + "write a message.");
                if (spawns && !step.Units.All(spawned.Add)) plan.Errors.Add(at + "some of these units already spawn in an earlier event.");
                if (!spawns)
                    foreach (TimelineStep later in steps.Skip(i + 1).Where(s => s.Kind == StepKind.Spawn || s.Kind == StepKind.Deliver))
                        if (step.Units.Intersect(later.Units).Any())
                        {
                            plan.Errors.Add(at + "uses units that only spawn in a later event.");
                            break;
                        }

                if (step.Place == null || !step.Place.IsAirbase) continue;
                bool ours = step.Place.Faction == side || captured.Contains(step.Place.Airbase);
                if (step.Kind == StepKind.TakeOff && !ours) plan.Warnings.Add(at + $"{step.Place.Name} isn't yours, so you can't start there.");
                if (step.Kind == StepKind.Capture && ours) plan.Warnings.Add(at + $"{step.Place.Name} is already yours, so this completes at once.");
                if (step.Kind == StepKind.Capture) captured.Add(step.Place.Airbase);
            }
        }

        private static string Label(TimelineStep step)
        {
            string place = step.Place?.Name;
            switch (step.Kind)
            {
                case StepKind.TakeOff: return "Take off from " + place;
                case StepKind.FlyTo: return "Fly to " + place;
                case StepKind.Land: return "Land at " + place;
                case StepKind.PickUp: return "Pick up cargo at " + place;
                case StepKind.Deliver: return "Deliver cargo to " + place;
                case StepKind.Destroy: return "Destroy the targets";
                case StepKind.Capture: return "Capture " + place;
                case StepKind.Meet: return "Meet the units";
                case StepKind.Spawn: return "Spawn units";
                case StepKind.Wait: return "Wait";
                default: return "Message";
            }
        }

        private static string Describe(TimelineStep step)
        {
            string label = Label(step);
            string units = step.Units.Count + (step.Units.Count == 1 ? " unit" : " units");
            switch (step.Kind)
            {
                case StepKind.FlyTo: return $"{label} (within {step.Range / 1000f:0.#} km).";
                case StepKind.PickUp: return label + (step.Units.Count > 0 ? $" ({units} loaded when you land)." : " (land there).");
                case StepKind.Deliver:
                    return label + (step.DropHeight > 0f ? $" (fly over below {step.DropHeight:0} m" : " (land there")
                        + (step.Units.Count > 0 ? $", then {units} appear)." : ").");
                case StepKind.Destroy: return $"Destroy {(step.Percent >= 0.999f ? "all" : Math.Round(step.Percent * 100f) + "%")} of {units}.";
                case StepKind.Meet: return $"Fly past {(step.Units.Count == 1 ? "the unit" : "any of " + units)} (within {step.Range / 1000f:0.#} km).";
                case StepKind.Spawn: return $"Spawn {units}.";
                case StepKind.Wait: return "Wait " + Recipes.Time(Math.Max(1f, step.Seconds)) + ".";
                case StepKind.Message: return "Message: " + step.Text.Trim();
                default: return label + ".";
            }
        }
    }
}
