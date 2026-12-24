using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace MissionAutopilot.Core
{
    public sealed class ParsedTimeline
    {
        public string Title = "";
        public List<TimelineStep> Steps = new List<TimelineStep>();
        /// <summary>Parts that couldn't be read.</summary>
        public List<string> Unclear = new List<string>();
    }

    /// <summary>
    /// Reads a typed timeline, such as "Event 1: Take off from Borealis International Event 2: Deliver cargo".
    /// Places are matched against the airbases of the current map.
    /// </summary>
    public static class TimelineParser
    {
        private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

        private static readonly (StepKind Kind, string Words)[] Verbs =
        {
            (StepKind.TakeOff, @"take[\s-]?off|depart|scramble"),
            (StepKind.Deliver, @"deliver|drop[\s-]?off|air[\s-]?drop|drop|unload"),
            (StepKind.PickUp, @"pick[\s-]?up|load|collect"),
            (StepKind.Capture, @"capture|seize|take over"),
            (StepKind.Destroy, @"destroy|kill|attack|strike|bomb|sink"),
            (StepKind.Land, @"land|return|rtb|touch ?down"),
            (StepKind.Meet, @"meet|escort|rendezvous|join"),
            (StepKind.Spawn, @"spawn|ambush|reinforce(?:ments?)?"),
            (StepKind.Wait, @"wait|hold"),
            (StepKind.Message, @"message|say|radio"),
            (StepKind.FlyTo, @"fly|go|reach|head|travel|proceed"),
        };

        private static readonly string AnyVerb = string.Join("|", Verbs.Select(v => v.Words));

        private static readonly Regex Marker = new Regex(@"\bevent\s*\d+\s*[:.)\-]?|(?:^|(?<=\s))\d+[.)](?=[ \t]+\S)", Options | RegexOptions.Multiline);
        private static readonly Regex Separator = new Regex(
            @"[\r\n;]+|->|→|[,.]?\s*\b(?:and\s+)?then\b|(?:,\s*(?:and\s+)?|\s+and\s+)(?=(?:" + AnyVerb + @")\b)", Options);
        private static readonly Regex Duration = new Regex(@"(\d+(?:[.,]\d+)?)\s*(m|s|h)?", Options);

        private static readonly Regex Homeward = new Regex(@"\b(?:return|rtb|home)\b", Options);

        /// <summary>Words too common in airbase names to identify one.</summary>
        private static readonly HashSet<string> Generic = new HashSet<string>
            { "airbase", "airport", "airfield", "international", "air", "base", "field", "airstrip", "the", "naval", "station", "regional" };

        public static ParsedTimeline Parse(string text, IList<Place> places)
        {
            var result = new ParsedTimeline();
            text = text ?? "";

            Match first = Marker.Match(text);
            if (first.Success)
            {
                string heading = text.Substring(0, first.Index).Trim().TrimEnd(':', '-').Trim();
                if (heading != "" && FindVerb(heading) == null)
                {
                    result.Title = heading;
                    text = text.Substring(first.Index);
                }
            }

            Place last = null, home = null;
            foreach (string part in Marker.Replace(text, "\n").Split('\n').SelectMany(SplitPart))
            {
                string line = part.Trim().Trim(',', '.', ':', '-').Trim();
                if (line == "") continue;
                (StepKind Kind, Match Match)? verb = FindVerb(line);
                if (verb == null)
                {
                    if (result.Steps.Count == 0 && result.Title == "" && part.TrimEnd().EndsWith(":")) result.Title = line;
                    else result.Unclear.Add(line);
                    continue;
                }
                var step = new TimelineStep { Kind = verb.Value.Kind };
                if (step.Kind == StepKind.Message)
                    step.Text = line.Substring(verb.Value.Match.Index + verb.Value.Match.Length).Trim(' ', ':', '"', '“', '”');
                if (step.Kind == StepKind.Wait) step.Seconds = ReadSeconds(line);
                if (Timeline.UsesPlace(step.Kind))
                {
                    step.Place = FindPlace(line, places);
                    // "Return to base" means where it all began. "Deliver cargo" means wherever the last event was.
                    if (step.Place == null && Homeward.IsMatch(line)) step.Place = home;
                    else if (step.Place == null && step.Kind != StepKind.TakeOff && step.Kind != StepKind.FlyTo) step.Place = last;
                    if (step.Kind == StepKind.TakeOff) home = home ?? step.Place;
                    last = step.Place ?? last;
                }
                result.Steps.Add(step);
            }
            return result;
        }

        public static Place FindPlace(string text, IEnumerable<Place> places)
        {
            string haystack = " " + string.Join(" ", Words(text)) + " ";
            Place best = null;
            int bestScore = 0;
            foreach (Place place in places)
            {
                List<string> words = Words(place.Name);
                // A full name beats a partial one, so "Karst North" isn't taken for "Karst".
                int score = Contains(haystack, words) ? 1000 + words.Count : 0;
                List<string> key = words.Where(w => !Generic.Contains(w)).ToList();
                if (score == 0 && key.Count > 0 && Contains(haystack, key)) score = key.Count;
                if (score <= bestScore) continue;
                best = place;
                bestScore = score;
            }
            return best;
        }

        // A message may contain anything, so it is never split further.
        private static IEnumerable<string> SplitPart(string part) =>
            FindVerb(part)?.Kind == StepKind.Message ? new[] { part } : Separator.Split(part);

        private static (StepKind Kind, Match Match)? FindVerb(string text)
        {
            (StepKind, Match)? best = null;
            int index = int.MaxValue;
            foreach ((StepKind kind, string words) in Verbs)
            {
                Match match = Regex.Match(text, @"\b(?:" + words + @")\b", Options);
                if (!match.Success || match.Index >= index) continue;
                best = (kind, match);
                index = match.Index;
            }
            return best;
        }

        private static float ReadSeconds(string text)
        {
            Match match = Duration.Match(text);
            if (!match.Success || !float.TryParse(match.Groups[1].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out float value))
                return 60f;
            string unit = match.Groups[2].Value.ToLowerInvariant();
            return value * (unit == "m" ? 60f : unit == "h" ? 3600f : 1f);
        }

        private static bool Contains(string haystack, List<string> words) =>
            words.Count > 0 && haystack.Contains(" " + string.Join(" ", words) + " ");

        private static List<string> Words(string text) =>
            Regex.Matches((text ?? "").ToLowerInvariant(), @"[\p{L}\p{Nd}]+").Cast<Match>().Select(m => m.Value).ToList();
    }
}
