using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using MissionAutopilot.Core;
using MissionAutopilot.Game;
using NuclearOption.SavedMission;
using UnityEngine;
using UnityEngine.UI;

namespace MissionAutopilot.UI
{
    internal sealed class AutopilotWindow : MonoBehaviour
    {
        private enum Recipe { DestroyToWin, CaptureToWin, Protect, FrontLine, Waves, SpawnLater, ScoreToWin, TimeLimit }

        private static readonly string[] Tabs = { "Auto-draft", "Recipes", "Applied", "Check" };

        private static readonly (string Title, string Help)[] RecipeInfo =
        {
            ("Destroy to win", "Destroy the chosen units and your side wins."),
            ("Capture to win", "Hold the chosen airbases and your side wins."),
            ("Protect or lose", "If these units die, the attacker wins. Attacker AI will go for them."),
            ("Front line", "Escalation style. Clearing a stage unlocks the next one."),
            ("Waves", "Each wave spawns when enough of the last one is gone."),
            ("Spawn later", "Units and/or a message after a delay, or when something dies."),
            ("Score to win", "First side to reach the score wins."),
            ("Time limit", "A side wins when time runs out."),
        };

        private const int WindowId = 0x4D41;
        private const float Width = 430f, Height = 620f;

        public static bool IsTyping { get; private set; }
        public static bool IsMouseOver { get; private set; }

        private Rect window = new Rect(-1f, 90f, Width, Height);
        private bool open;
        private bool clickedOutside;
        private int tab;
        private Vector2 scroll;
        private string status = "";
        private bool statusIsError;

        private Mission mission;
        private Recipe recipe;
        private readonly UnitSlot targets = new UnitSlot(), trigger = new UnitSlot(), spawn = new UnitSlot(), cancel = new UnitSlot();
        private readonly List<UnitSlot> stages = new List<UnitSlot>();
        private string side = "", message = "", objectiveText = "";
        private string parent = Plan.MissionStart;
        private bool choosingParent;
        private float percent = 1f;
        private bool ends = true, announce = true;
        private readonly Dictionary<string, string> numbers = new Dictionary<string, string>();

        private readonly DraftOptions draft = new DraftOptions();
        private List<Plan> draftPlans;
        private readonly List<string> draftNotes = new List<string>();
        private List<Problem> problems;

        private Plan preview;
        private float nextPreview;
        private GameObject blocker;
        private RectTransform blockerRect;

        private float Scale => Mathf.Max(0.5f, Screen.height / 1080f) * Plugin.UiScale.Value;

        private Rect OpenButton => new Rect(Screen.width / Scale - 100f, Screen.height / Scale * 0.5f, 95f, 28f);

        private void Awake()
        {
            // IMGUI doesn't stop clicks from reaching the editor, so an invisible UI panel sits under the window.
            blocker = new GameObject("MissionAutopilotBlocker", typeof(Canvas), typeof(GraphicRaycaster));
            var canvas = blocker.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 32000;
            var panel = new GameObject("Panel", typeof(Image));
            panel.transform.SetParent(blocker.transform, false);
            panel.GetComponent<Image>().color = Color.clear;
            blockerRect = (RectTransform)panel.transform;
            blockerRect.anchorMin = blockerRect.anchorMax = blockerRect.pivot = new Vector2(0f, 1f);
        }

        private void OnDestroy()
        {
            IsTyping = IsMouseOver = false;
            if (blocker != null) Destroy(blocker);
        }

        private void Update()
        {
            if (!IsTyping && Input.GetKeyDown(Plugin.ToggleKey.Value)) open = !open;
            bool ready = EditorBridge.Ready;
            blocker.SetActive(ready);
            if (!open || !ready) IsTyping = false;
            if (!ready)
            {
                IsMouseOver = false;
                return;
            }
            float scale = Scale;
            Rect area = open ? window : OpenButton;
            blockerRect.anchoredPosition = new Vector2(area.x * scale, -area.y * scale);
            blockerRect.sizeDelta = area.size * scale;
            Vector2 mouse = new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y) / scale;
            IsMouseOver = area.Contains(mouse);
        }

        private void OnGUI()
        {
            if (!EditorBridge.Ready) return;
            Styles.Ensure();
            if (mission != MissionManager.CurrentMission) ResetForMission();

            Matrix4x4 matrix = GUI.matrix;
            float scale = Scale;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
            float screenWidth = Screen.width / scale, screenHeight = Screen.height / scale;
            if (!open)
            {
                if (GUI.Button(OpenButton, "Autopilot")) open = true;
            }
            else
            {
                if (window.x < 0f) window.x = screenWidth - Width - 20f;
                if (Event.current.type == EventType.MouseDown && !window.Contains(Event.current.mousePosition)) clickedOutside = true;
                window = GUI.Window(WindowId, window, DrawWindow, "Mission Autopilot", Styles.Window);
                window.x = Mathf.Clamp(window.x, 0f, Mathf.Max(0f, screenWidth - Width));
                window.y = Mathf.Clamp(window.y, 0f, Mathf.Max(0f, screenHeight - 60f));
            }
            GUI.matrix = matrix;
        }

        private void ResetForMission()
        {
            mission = MissionManager.CurrentMission;
            side = draft.Player = EditorBridge.LikelyPlayerFaction();
            ClearInputs();
            parent = Plan.MissionStart;
            draftPlans = null;
            problems = null;
            status = "";
        }

        private void ClearInputs()
        {
            foreach (UnitSlot slot in new[] { targets, trigger, spawn, cancel }) slot.Clear();
            stages.Clear();
            stages.Add(new UnitSlot());
            message = objectiveText = "";
            preview = null;
            nextPreview = 0f;
        }

        private void DrawWindow(int id)
        {
            // Any click ends typing, as it does in the game's own fields. A clicked text field takes focus back below.
            if (clickedOutside || Event.current.type == EventType.MouseDown) GUIUtility.keyboardControl = 0;
            clickedOutside = false;
            if (GUI.Button(new Rect(Width - 26f, 2f, 22f, 16f), "x")) open = false;
            int newTab = GUILayout.Toolbar(tab, Tabs);
            if (newTab != tab)
            {
                tab = newTab;
                scroll = Vector2.zero;
                status = "";
                problems = null;
                draftPlans = null;
                GUIUtility.keyboardControl = 0;
            }
            scroll = GUILayout.BeginScrollView(scroll);
            try
            {
                switch (tab)
                {
                    case 0: DrawDraft(); break;
                    case 1: DrawRecipes(); break;
                    case 2: DrawApplied(); break;
                    default: DrawCheck(); break;
                }
            }
            catch (Exception exception) when (!(exception is ExitGUIException))
            {
                Fail(exception);
            }
            GUILayout.EndScrollView();
            if (status != "") GUILayout.Label(status, statusIsError ? Styles.Bad : Styles.Good);
            IsTyping = open && GUIUtility.keyboardControl != 0;
            GUI.DragWindow(new Rect(0f, 0f, Width, 20f));
        }

        private void DrawDraft()
        {
            GUILayout.Label("Place your units, then let this write the objectives, messages and win/lose conditions.", Styles.Wrap);
            bool changed = GUI.changed;
            GUI.changed = false;
            FactionPicker("You fight for", draft.Player, f => draft.Player = f);
            draft.Style = (DraftStyle)GUILayout.SelectionGrid((int)draft.Style,
                new[] { "Strike: destroy the enemy, protect your own", "Escalation: both sides push a front line" }, 1);

            GUILayout.Label("Targets");
            GUILayout.BeginHorizontal();
            ClassToggle(UnitClass.Building, "Buildings");
            ClassToggle(UnitClass.Ship, "Ships");
            ClassToggle(UnitClass.Vehicle, "Vehicles");
            ClassToggle(UnitClass.Aircraft, "Aircraft");
            GUILayout.EndHorizontal();
            draft.IncludeMapUnits = GUILayout.Toggle(draft.IncludeMapUnits, " Include buildings that came with the map");
            draft.CaptureAirbases = GUILayout.Toggle(draft.CaptureAirbases, " Include capturing airbases");
            draft.Percent = PercentSlider("How much must be destroyed", draft.Percent);
            if (draft.Style == DraftStyle.Escalation)
            {
                GUILayout.Label("Stages: " + draft.Stages);
                draft.Stages = Mathf.RoundToInt(GUILayout.HorizontalSlider(draft.Stages, 1f, 8f));
            }
            if (GUI.changed) draftPlans = null;
            GUI.changed |= changed;

            GUILayout.Space(6f);
            if (GUILayout.Button("Draft it", GUILayout.Height(30f)))
            {
                status = "";
                draftNotes.Clear();
                draftPlans = AutoDraft.Create(PlanApplier.NextId(EditorBridge.Objectives), EditorBridge.Snapshot(), draft, draftNotes);
            }
            if (draftPlans == null) return;

            foreach (string note in draftNotes) GUILayout.Label(note, Styles.Warn);
            foreach (Plan plan in draftPlans) DrawPlan(plan);
            if (draftPlans.Count > 0 && draftPlans.All(p => p.IsValid) && GUILayout.Button("Add this to the mission", GUILayout.Height(30f)))
            {
                foreach (Plan plan in draftPlans) EditorBridge.Apply(plan);
                Done($"Added {draftPlans.Sum(p => p.Objectives.Count)} objectives and {draftPlans.Sum(p => p.Outcomes.Count)} outcomes. Save the mission to keep them.");
                draftPlans = null;
            }
        }

        private void DrawRecipes()
        {
            int picked = GUILayout.SelectionGrid((int)recipe, RecipeInfo.Select(r => r.Title).ToArray(), 2);
            if (picked != (int)recipe)
            {
                recipe = (Recipe)picked;
                string player = EditorBridge.LikelyPlayerFaction();
                side = recipe == Recipe.Protect ? EditorBridge.Factions().FirstOrDefault(f => f != player) ?? "" : player;
                percent = recipe == Recipe.FrontLine || recipe == Recipe.Waves ? 0.7f : 1f;
                ClearInputs();
                status = "";
            }
            GUILayout.Label(RecipeInfo[(int)recipe].Help, Styles.Wrap);
            GUILayout.Label("Select things in the editor, then press Set.", Styles.Wrap);

            switch (recipe)
            {
                case Recipe.DestroyToWin:
                    targets.Draw("Destroy");
                    FactionPicker("Who wins", side, f => side = f);
                    percent = PercentSlider("How much must be destroyed", percent);
                    objectiveText = TextRow("Objective text", objectiveText);
                    message = TextRow("Message when done", message);
                    break;
                case Recipe.CaptureToWin:
                    targets.Draw("Capture", wantUnits: false, wantAirbases: true);
                    FactionPicker("Who wins", side, f => side = f);
                    message = TextRow("Message when done", message);
                    break;
                case Recipe.Protect:
                    targets.Draw("Protect");
                    FactionPicker("Attacker (wins if they die)", side, f => side = f);
                    percent = PercentSlider("Lost when destroyed", percent);
                    message = TextRow("Message when lost", message);
                    break;
                case Recipe.FrontLine:
                    FactionPicker("Attacker", side, f => side = f);
                    DrawStages("Stage", wantAirbases: true, placedOnly: false);
                    percent = PercentSlider("Stage is clear at", percent);
                    ends = GUILayout.Toggle(ends, " Last stage wins the game");
                    announce = GUILayout.Toggle(announce, " Announce each stage");
                    break;
                case Recipe.Waves:
                    FactionPicker("Who fights the waves", side, f => side = f);
                    DrawStages("Wave", wantAirbases: false, placedOnly: true);
                    percent = PercentSlider("Wave is beaten at", percent);
                    NumberRow("First wave after (seconds)", "first", "30");
                    NumberRow("Break between waves (seconds)", "gap", "30");
                    ends = GUILayout.Toggle(ends, " Beating the last wave wins the game");
                    announce = GUILayout.Toggle(announce, " Announce each wave");
                    break;
                case Recipe.SpawnLater:
                    spawn.Draw("Spawn", placedOnly: true);
                    NumberRow("Delay (seconds)", "delay", "60");
                    trigger.Draw("Only after these die (optional)");
                    percent = PercentSlider("...at this much destroyed", percent);
                    cancel.Draw("Called off if these die (optional)");
                    NumberRow("Pick this many at random (0 = all)", "pick", "0");
                    message = TextRow("Message", message);
                    break;
                case Recipe.ScoreToWin:
                    NumberRow("Score", "score", "500");
                    break;
                case Recipe.TimeLimit:
                    NumberRow("Minutes", "minutes", "30");
                    FactionPicker("Who wins", side, f => side = f);
                    message = TextRow("Message", message);
                    break;
            }
            DrawParentPicker();

            if (Event.current.type == EventType.Layout && Time.unscaledTime >= nextPreview)
            {
                nextPreview = Time.unscaledTime + 0.25f;
                preview = Build();
            }
            if (preview == null) return;
            DrawPlan(preview);
            GUI.enabled = preview.IsValid;
            if (GUILayout.Button("Add to mission", GUILayout.Height(30f)))
            {
                // The preview can be a moment old.
                Plan plan = Build();
                if (plan.IsValid)
                {
                    EditorBridge.Apply(plan);
                    ClearInputs();
                    Done($"Added {plan.Objectives.Count} objectives and {plan.Outcomes.Count} outcomes. Save the mission to keep them.");
                }
            }
            GUI.enabled = true;
        }

        private Plan Build()
        {
            foreach (UnitSlot slot in stages.Concat(new[] { targets, trigger, spawn, cancel })) slot.Prune();
            if (EditorBridge.Objectives.AllObjectives.All(o => o.SavedObjective.UniqueName != parent)) parent = Plan.MissionStart;
            int id = PlanApplier.NextId(EditorBridge.Objectives);
            List<Stage> stageList = stages.Select(s => s.ToStage()).ToList();
            switch (recipe)
            {
                case Recipe.DestroyToWin: return Recipes.DestroyToWin(id, parent, targets.Units, side, percent, objectiveText, message);
                case Recipe.CaptureToWin: return Recipes.CaptureToWin(id, parent, targets.Airbases, side, message);
                case Recipe.Protect: return Recipes.DestroyToWin(id, parent, targets.Units, side, percent, "Attack", message, hidden: true);
                case Recipe.FrontLine: return Recipes.FrontLine(id, parent, side, stageList, percent, ends, announce);
                case Recipe.Waves: return Recipes.Waves(id, parent, side, stageList, percent, Number("first"), Number("gap"), ends, announce);
                case Recipe.SpawnLater:
                    return Recipes.SpawnLater(id, parent, trigger.Units, percent, Number("delay"), spawn.Units,
                        Mathf.RoundToInt(Number("pick")), message, cancel.Units);
                case Recipe.ScoreToWin: return Recipes.ScoreToWin(id, parent, EditorBridge.Factions(), Number("score"));
                default: return Recipes.TimeLimit(id, parent, Number("minutes") * 60f, side, message);
            }
        }

        private void DrawApplied()
        {
            GUILayout.Label("Everything added by this mod. Removing one leaves your own objectives alone.", Styles.Wrap);
            var batches = new List<(int Id, string Title)>();
            foreach (Outcome outcome in EditorBridge.Objectives.AllOutcomes)
                if (Plan.TryParseTitle(outcome.SavedOutcome.UniqueName, out int id, out string title)) batches.Add((id, title));
            if (batches.Count == 0) GUILayout.Label("Nothing yet.");
            foreach ((int id, string title) in batches.OrderBy(b => b.Id))
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label($"<b>AUTO{id}</b>  {title}", Styles.Wrap);
                bool remove = GUILayout.Button("Remove", GUILayout.Width(70f));
                GUILayout.EndHorizontal();
                if (!remove) continue;
                EditorBridge.Remove(id);
                Done($"Removed AUTO{id}.");
            }
        }

        private void DrawCheck()
        {
            GUILayout.Label("Finds logic that never runs, or that ends the mission by accident. Works on hand-made objectives too.", Styles.Wrap);
            if (GUILayout.Button("Check mission", GUILayout.Height(30f)))
                problems = Checker.Check(GraphReader.Read(EditorBridge.Objectives, EditorBridge.Units(false)));
            if (problems == null) return;
            if (problems.Count == 0) GUILayout.Label("No problems found.", Styles.Good);
            foreach (Problem problem in problems)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label(problem.Text, problem.IsError ? Styles.Bad : Styles.Warn);
                if (problem.Objective != null && GUILayout.Button("Open", GUILayout.Width(50f)))
                {
                    if (!EditorBridge.OpenObjective(problem.Objective)) Done("Open the game's Objectives tab first, then press Open.");
                }
                GUILayout.EndHorizontal();
            }
        }

        private void DrawStages(string noun, bool wantAirbases, bool placedOnly)
        {
            for (int i = 0; i < stages.Count; i++) stages[i].Draw(noun + " " + (i + 1), true, wantAirbases, placedOnly);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("+ " + noun)) stages.Add(new UnitSlot());
            GUI.enabled = stages.Count > 1;
            if (GUILayout.Button("- " + noun)) stages.RemoveAt(stages.Count - 1);
            GUI.enabled = true;
            GUILayout.EndHorizontal();
        }

        private void DrawParentPicker()
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label("Starts: <b>" + (parent == Plan.MissionStart ? "at mission start" : "after " + parent) + "</b>", Styles.Wrap);
            if (GUILayout.Button("Change", GUILayout.Width(65f))) choosingParent = !choosingParent;
            GUILayout.EndHorizontal();
            if (!choosingParent) return;
            foreach (string name in EditorBridge.Objectives.AllObjectives.Select(o => o.SavedObjective.UniqueName).ToList())
                if (GUILayout.Button(name == Plan.MissionStart ? "At mission start" : "After " + name))
                {
                    parent = name;
                    choosingParent = false;
                }
        }

        private static void DrawPlan(Plan plan)
        {
            GUILayout.BeginVertical(GUI.skin.box);
            GUILayout.Label("<b>" + plan.Title + "</b>", Styles.Wrap);
            foreach (string line in plan.IsValid ? plan.Summary : plan.Errors) GUILayout.Label(line, plan.IsValid ? Styles.Wrap : Styles.Warn);
            GUILayout.EndVertical();
        }

        private static void FactionPicker(string label, string current, Action<string> set)
        {
            List<string> factions = EditorBridge.Factions();
            GUILayout.Label(label);
            int index = factions.IndexOf(current);
            int picked = GUILayout.SelectionGrid(index, factions.ToArray(), 2);
            if (picked != index && picked >= 0) set(factions[picked]);
        }

        private void ClassToggle(UnitClass unitClass, string label)
        {
            bool on = (draft.Targets & unitClass) != 0;
            if (GUILayout.Toggle(on, " " + label) != on) draft.Targets ^= unitClass;
        }

        private static float PercentSlider(string label, float value)
        {
            GUILayout.Label($"{label}: {Mathf.RoundToInt(value * 100f)}%");
            return Mathf.Round(GUILayout.HorizontalSlider(value, 0.1f, 1f) * 20f) / 20f;
        }

        private static string TextRow(string label, string value)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, GUILayout.Width(150f));
            value = GUILayout.TextField(value);
            GUILayout.EndHorizontal();
            return value;
        }

        private void NumberRow(string label, string key, string fallback)
        {
            if (!numbers.ContainsKey(key)) numbers[key] = fallback;
            GUILayout.BeginHorizontal();
            GUILayout.Label(label);
            numbers[key] = GUILayout.TextField(numbers[key], GUILayout.Width(80f));
            GUILayout.EndHorizontal();
            if (!TryNumber(key, out _)) GUILayout.Label("That isn't a number, so 0 is used.", Styles.Bad);
        }

        private float Number(string key) => TryNumber(key, out float value) ? value : 0f;

        private bool TryNumber(string key, out float value)
        {
            value = 0f;
            return numbers.TryGetValue(key, out string text)
                && float.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value)
                && value >= 0f && !float.IsInfinity(value);
        }

        private void Done(string text)
        {
            status = text;
            statusIsError = false;
        }

        private void Fail(Exception exception)
        {
            Plugin.Log.LogError(exception);
            status = "Something went wrong: " + exception.Message;
            statusIsError = true;
        }
    }
}
