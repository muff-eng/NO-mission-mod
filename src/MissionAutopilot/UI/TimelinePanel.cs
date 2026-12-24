using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using MissionAutopilot.Core;
using MissionAutopilot.Game;
using UnityEngine;

namespace MissionAutopilot.UI
{
    /// <summary>A list of events that is built into the mission as one chain of objectives.</summary>
    internal sealed class TimelinePanel
    {
        private const string Example = "Cargo Run:\nEvent 1: Take off from ...\nEvent 2: Fly to ...\nEvent 3: Deliver cargo";

        private static readonly (StepKind Kind, string Name)[] Kinds =
        {
            (StepKind.TakeOff, "Take off"), (StepKind.FlyTo, "Fly to"), (StepKind.Land, "Land"),
            (StepKind.PickUp, "Pick up cargo"), (StepKind.Deliver, "Deliver cargo"), (StepKind.Destroy, "Destroy"),
            (StepKind.Capture, "Capture"), (StepKind.Meet, "Meet units"), (StepKind.Spawn, "Spawn units"),
            (StepKind.Wait, "Wait"), (StepKind.Message, "Message"),
        };

        /// <summary>A step as it is being edited. Numbers stay text until they are used.</summary>
        private sealed class Row
        {
            public StepKind Kind = StepKind.FlyTo;
            public Place Place;
            public readonly UnitSlot Units = new UnitSlot();
            public string Kilometres = "5", DropHeight = "0", Seconds = "60", Text = "";
            public float Percent = 1f;
        }

        private readonly Action<string> done;
        private readonly List<Row> rows = new List<Row>();
        private readonly List<string> unclear = new List<string>();
        private List<Place> places = new List<Place>();
        private string typed = "", title = "", side = "", hint = "";
        private bool typing, win = true;
        private Row choosingKind, choosingPlace;
        /// <summary>The batch this timeline was built as, or 0. Only known until the mission is closed.</summary>
        private int builtId;
        private Plan preview;
        private float nextRefresh;

        public TimelinePanel(Action<string> done) => this.done = done;

        public void Reset()
        {
            rows.Clear();
            unclear.Clear();
            typed = title = hint = "";
            side = EditorBridge.LikelyPlayerFaction();
            typing = false;
            win = true;
            choosingKind = choosingPlace = null;
            builtId = 0;
            preview = null;
            nextRefresh = 0f;
        }

        public void Draw()
        {
            if (Event.current.type == EventType.Layout && Time.unscaledTime >= nextRefresh)
            {
                nextRefresh = Time.unscaledTime + 0.25f;
                places = EditorBridge.Places();
                preview = rows.Count > 0 ? Build() : null;
            }

            GUILayout.Label("List what happens, in order. Each event starts when the one before it is done.", Styles.Wrap);
            DrawTyping();
            title = Fields.Text("Name", title);
            Fields.Faction("You fight for", side, f => side = f);

            // Rows can be moved or removed while drawing.
            foreach (Row row in rows.ToList()) DrawRow(row);
            if (GUILayout.Button("+ Event"))
            {
                var row = new Row { Kind = rows.Count == 0 ? StepKind.TakeOff : StepKind.FlyTo };
                rows.Add(row);
                choosingKind = row;
                choosingPlace = null;
            }
            if (hint != "") GUILayout.Label(hint, Styles.Warn);
            if (rows.Count == 0) return;

            win = GUILayout.Toggle(win, " Finishing the last event wins the game");
            if (preview == null) return;
            Fields.Plan(preview);
            bool rebuild = IsBuilt();
            GUI.enabled = preview.IsValid;
            if (GUILayout.Button(rebuild ? $"Update AUTO{builtId} in the mission" : "Build into the mission", GUILayout.Height(30f))) Apply(rebuild);
            GUI.enabled = true;
            if (rebuild) GUILayout.Label("Updating undoes changes you made to these objectives by hand.", Styles.Wrap);
            if (rebuild && GUILayout.Button("Start a new timeline")) Reset();
        }

        private void DrawTyping()
        {
            if (!typing)
            {
                if (GUILayout.Button("Type or paste a timeline"))
                {
                    typing = true;
                    if (typed == "") typed = Example;
                }
            }
            else
            {
                typed = GUILayout.TextArea(typed, GUILayout.MinHeight(90f));
                GUILayout.BeginHorizontal();
                if (GUILayout.Button(rows.Count > 0 ? "Read it (replaces the events below)" : "Read it")) Read();
                if (GUILayout.Button("Cancel", GUILayout.Width(65f))) typing = false;
                GUILayout.EndHorizontal();
            }
            foreach (string part in unclear) GUILayout.Label("Didn't understand \"" + part + "\".", Styles.Warn);
        }

        private void Read()
        {
            ParsedTimeline parsed = TimelineParser.Parse(typed, places);
            unclear.Clear();
            unclear.AddRange(parsed.Unclear);
            if (parsed.Steps.Count == 0) return;
            if (parsed.Title != "") title = parsed.Title;
            rows.Clear();
            rows.AddRange(parsed.Steps.Select(s => new Row
                { Kind = s.Kind, Place = s.Place, Text = s.Text, Seconds = s.Seconds.ToString("0.##", CultureInfo.InvariantCulture) }));
            typing = false;
            choosingKind = choosingPlace = null;
        }

        private void DrawRow(Row row)
        {
            int index = rows.IndexOf(row);
            GUILayout.BeginVertical(GUI.skin.box);
            GUILayout.BeginHorizontal();
            GUILayout.Label("<b>" + (index + 1) + "</b>", Styles.Wrap, GUILayout.Width(20f));
            if (GUILayout.Button(Kinds.First(k => k.Kind == row.Kind).Name, GUILayout.Width(105f)))
            {
                choosingKind = choosingKind == row ? null : row;
                choosingPlace = null;
            }
            if (Timeline.UsesPlace(row.Kind))
            {
                if (GUILayout.Button(row.Place?.Name ?? "Pick a place..."))
                {
                    choosingPlace = choosingPlace == row ? null : row;
                    choosingKind = null;
                }
            }
            else GUILayout.FlexibleSpace();
            if (GUILayout.Button("^", GUILayout.Width(24f)) && index > 0) Move(index, index - 1);
            if (GUILayout.Button("v", GUILayout.Width(24f)) && index < rows.Count - 1) Move(index, index + 1);
            if (GUILayout.Button("X", GUILayout.Width(24f))) rows.Remove(row);
            GUILayout.EndHorizontal();

            if (choosingKind == row)
            {
                int current = Array.FindIndex(Kinds, k => k.Kind == row.Kind);
                int picked = GUILayout.SelectionGrid(current, Kinds.Select(k => k.Name).ToArray(), 3);
                if (picked != current)
                {
                    row.Kind = Kinds[picked].Kind;
                    row.Units.Clear();
                    choosingKind = null;
                }
            }
            if (choosingPlace == row) DrawPlaces(row);

            switch (row.Kind)
            {
                case StepKind.FlyTo:
                    row.Kilometres = Fields.Number("Close enough (km)", row.Kilometres);
                    break;
                case StepKind.PickUp:
                    row.Units.Draw("Cargo that disappears (optional)", placedOnly: true);
                    break;
                case StepKind.Deliver:
                    row.Units.Draw("Cargo that appears (optional)", placedOnly: true);
                    row.DropHeight = Fields.Number("Airdrop below (m), 0 = must land", row.DropHeight);
                    break;
                case StepKind.Destroy:
                    row.Units.Draw("Destroy");
                    row.Percent = Fields.Percent("How much must be destroyed", row.Percent);
                    break;
                case StepKind.Meet:
                    row.Units.Draw("Fly past");
                    row.Kilometres = Fields.Number("Close enough (km)", row.Kilometres);
                    break;
                case StepKind.Spawn:
                    row.Units.Draw("Spawn", placedOnly: true);
                    break;
                case StepKind.Wait:
                    row.Seconds = Fields.Number("Seconds", row.Seconds);
                    break;
            }
            row.Text = Fields.Text(row.Kind == StepKind.Message ? "Message" : "Message when done", row.Text);
            GUILayout.EndVertical();
        }

        private void DrawPlaces(Row row)
        {
            Place picked = null;
            foreach (Place place in places)
                if (GUILayout.Button(place.Name + (place.Faction == "" ? "" : "  (" + place.Faction + ")"))) picked = place;
            if (row.Kind != StepKind.Capture)
            {
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("Where the camera points")) picked = EditorBridge.CameraSpot() ?? Missing("Point the middle of the screen at the ground first.");
                if (GUILayout.Button("At the selected unit")) picked = EditorBridge.SelectedSpot() ?? Missing("Select a unit first.");
                GUILayout.EndHorizontal();
            }
            if (picked == null) return;
            row.Place = picked;
            choosingPlace = null;
            hint = "";
        }

        private Place Missing(string text)
        {
            hint = text;
            return null;
        }

        private void Move(int from, int to)
        {
            Row row = rows[from];
            rows.RemoveAt(from);
            rows.Insert(to, row);
        }

        /// <summary>False once the batch was removed in the Applied tab.</summary>
        private bool IsBuilt() => builtId != 0 && EditorBridge.Objectives.AllOutcomes.Any(o =>
            Plan.TryParseTitle(o.SavedOutcome.UniqueName, out int id, out string name) && id == builtId && name.StartsWith("Timeline", StringComparison.Ordinal));

        private Plan Build()
        {
            var steps = new List<TimelineStep>();
            foreach (Row row in rows)
            {
                row.Units.Prune();
                // Airbases can change hands, move or be deleted while the timeline is open.
                if (row.Place != null && row.Place.IsAirbase) row.Place = places.FirstOrDefault(p => p.Airbase == row.Place.Airbase);
                steps.Add(new TimelineStep
                {
                    Kind = row.Kind,
                    Place = row.Place,
                    Units = row.Units.Units,
                    Range = Fields.Parse(row.Kilometres) * 1000f,
                    DropHeight = Fields.Parse(row.DropHeight),
                    Percent = row.Percent,
                    Seconds = Fields.Parse(row.Seconds),
                    Text = row.Text,
                });
            }
            return Timeline.Build(IsBuilt() ? builtId : PlanApplier.NextId(EditorBridge.Objectives), null, title, side, steps, win);
        }

        private void Apply(bool rebuild)
        {
            places = EditorBridge.Places();
            Plan plan = Build();
            if (!plan.IsValid) return;
            int dropped = EditorBridge.Apply(plan, rebuild);
            builtId = plan.Id;
            done((rebuild ? "Updated" : "Built") + $" {rows.Count} events. Save the mission to keep them."
                + (dropped > 0 ? $" {dropped} recipe(s) started after an event that is gone. Run Check to find them." : ""));
        }
    }
}
