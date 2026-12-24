using System.Collections.Generic;
using System.Linq;
using MissionAutopilot.Core;
using MissionAutopilot.Game;
using NuclearOption.SavedMission;
using UnityEngine;

namespace MissionAutopilot.UI
{
    /// <summary>A list the player fills from whatever is selected in the editor.</summary>
    internal sealed class UnitSlot
    {
        private readonly List<SavedUnit> units = new List<SavedUnit>();
        private readonly List<SavedAirbase> airbases = new List<SavedAirbase>();

        public List<string> Units => units.Select(u => u.UniqueName).ToList();
        public List<string> Airbases => airbases.Select(a => a.UniqueName).ToList();
        public Stage ToStage() => new Stage { Units = Units, Airbases = Airbases };

        public void Clear()
        {
            units.Clear();
            airbases.Clear();
        }

        /// <summary>Drops anything deleted in the editor since it was added.</summary>
        public void Prune()
        {
            units.RemoveAll(u => u.Unit == null || ((ISaveableReference)u).Destroyed);
            airbases.RemoveAll(a => a.Airbase == null || ((ISaveableReference)a).Destroyed);
        }

        /// <param name="placedOnly">Only units the player placed: map units can't be spawned.</param>
        public void Draw(string label, bool wantUnits = true, bool wantAirbases = false, bool placedOnly = false)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label + ": <b>" + Describe(wantUnits, wantAirbases) + "</b>", Styles.Wrap);
            if (GUILayout.Button("Set", GUILayout.Width(42)))
            {
                Clear();
                AddSelection(wantUnits, wantAirbases, placedOnly);
            }
            if (GUILayout.Button("Add", GUILayout.Width(42))) AddSelection(wantUnits, wantAirbases, placedOnly);
            GUI.enabled = units.Count > 0;
            if (GUILayout.Button("Show", GUILayout.Width(48))) EditorBridge.Select(units);
            GUI.enabled = units.Count + airbases.Count > 0;
            if (GUILayout.Button("X", GUILayout.Width(24))) Clear();
            GUI.enabled = true;
            GUILayout.EndHorizontal();
        }

        private void AddSelection(bool wantUnits, bool wantAirbases, bool placedOnly)
        {
            if (wantUnits)
                units.AddRange(EditorBridge.SelectedUnits()
                    .Where(u => !units.Contains(u) && (!placedOnly || u.PlacementType == PlacementType.Custom)));
            if (wantAirbases) airbases.AddRange(EditorBridge.SelectedAirbases().Where(a => !airbases.Contains(a)));
        }

        private string Describe(bool wantUnits, bool wantAirbases)
        {
            var parts = new List<string>();
            if (wantUnits && (units.Count > 0 || !wantAirbases)) parts.Add(units.Count + (units.Count == 1 ? " unit" : " units"));
            if (wantAirbases && (airbases.Count > 0 || !wantUnits)) parts.Add(airbases.Count + (airbases.Count == 1 ? " airbase" : " airbases"));
            return parts.Count == 0 ? "empty" : string.Join(", ", parts);
        }
    }
}
