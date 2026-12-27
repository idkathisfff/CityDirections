using System;
using System.Collections.Generic;

namespace CityDirections
{
    // Engine-independent so that maneuver, distance and alternate selection logic
    // can be tested without a running Unity player.
    internal sealed class SegmentInfo
    {
        public int Edge, Street, Turn;  // Turn: -1 left, +1 right, 2 U-turn
        public string Name = "", Vehicle = "", BoardAt = "", LeaveAt = "";
        public double Meters, EnterX, EnterZ, LeaveX, LeaveZ;
        public bool Junction, Roundabout, Ramp;
    }

    internal sealed class Instruction
    {
        public string kind, text;
        // Keep names separate. Street names can contain words like from and to.
        public string target, origin, alight;
        public bool approach;
        public int segment, leg = -1, stop = -1;
        public double at, meters;
    }

    internal static class RouteLogic
    {
        internal const int Drive = 0, Transit = 1, Walk = 2, Cycle = 3, Observe = 4;

        // Only treat a leading number separated by whitespace as a house
        // number. Names such as "12th Street" are ordinary street searches.
        public static int AddressNumber(string text, out string street)
        {
            street = text.Trim();
            int split = street.IndexOf(' ');
            if (split > 0 && int.TryParse(street.Substring(0,split),
                System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture,
                out int n) && n > 0) {
                street = street.Substring(split+1).Trim();
                return n;
            }
            return 0;
        }

        public static string Turn(double fromX, double fromZ, double toX, double toZ, int flag)
        {
            double dot = fromX * toX + fromZ * toZ;
            double side = fromZ * toX - fromX * toZ;
            double degrees = Math.Atan2(side, dot) * 180 / Math.PI;
            double abs = Math.Abs(degrees);
            if (flag == 2 || abs >= 158) return "uturn";
            if (flag != 0) return flag < 0 ? "left" : "right";
            if (abs < 23) return "straight";
            if (abs < 53) return degrees < 0 ? "slight-left" : "slight-right";
            return degrees < 0 ? "left" : "right";
        }

        static string Phrase(string turn)
        {
            switch (turn) {
                case "left": return "Turn left onto ";
                case "right": return "Turn right onto ";
                case "slight-left": return "Keep left onto ";
                case "slight-right": return "Keep right onto ";
                case "uturn": return "Make a U-turn onto ";
                case "exit": return "Take the exit onto ";
                case "roundabout": return "Take the roundabout toward ";
                case "walk": return "Walk along ";
                case "board": return "Take ";
                case "start": return "Head along ";
                default: return "Continue onto ";
            }
        }

        public static List<Instruction> Steps(IList<SegmentInfo> parts, string destination, int mode)
        {
            var steps = new List<Instruction>();
            if (parts.Count == 0) return steps;
            SegmentInfo last = null;
            int pending = -1, flag = 0;
            bool circle = false;
            double distance = 0, pendingAt = 0;
            for (int i = 0; i < parts.Count; i++) {
                var item = parts[i];
                if ((item.Junction || item.Roundabout) && item.Vehicle.Length == 0) {
                    if (pending < 0) { pending = i; pendingAt = distance; }
                    if (item.Turn != 0) flag = item.Turn;
                    circle |= item.Roundabout;
                } else {
                    string kind = "";
                    if (last == null) {
                        kind = item.Vehicle.Length != 0 ? "board" :
                            mode == Walk || mode == Transit ? "walk" : "start";
                    } else if (last.Vehicle != item.Vehicle) {
                        kind = item.Vehicle.Length != 0 ? "board" : "walk";
                    } else if (item.Vehicle.Length == 0) {
                        string turn = Turn(last.LeaveX, last.LeaveZ, item.EnterX, item.EnterZ, flag);
                        bool streetChange = item.Name != last.Name && (item.Street != last.Street || item.Street == 0);
                        if (circle) kind = "roundabout";
                        else if (last.Ramp && !item.Ramp && turn != "uturn") kind = "exit";
                        else if (streetChange || turn == "uturn" || (pending >= 0 && (turn == "left" || turn == "right"))) kind = turn;
                    }
                    if (kind.Length != 0) {
                        var at = last == null ? 0 : pending < 0 ? distance : pendingAt;
                        int segment = last == null ? 0 : pending < 0 ? i : pending;
                        string label = item.Vehicle.Length != 0 ? item.Vehicle : item.Name;
                        if (string.IsNullOrEmpty(label)) label = mode == Walk ? "the path" : "the road";
                        if (kind=="board") {
                            if (item.BoardAt.Length>0) label += " from " + item.BoardAt;
                            if (item.LeaveAt.Length>0 && item.LeaveAt!=item.BoardAt) label += " to " + item.LeaveAt;
                        }
                        var step = new Instruction { kind = kind, target = kind=="board"?item.Vehicle:item.Name,
                            origin=item.BoardAt,alight=item.LeaveAt, text = Phrase(kind) + label, segment = segment, at = at };
                        // Do not report a second turn for tiny split pieces inside a junction.
                        if (steps.Count > 1 && at - steps[steps.Count - 1].at < 3 && kind != "board" && kind != "walk") {
                            step.at = steps[steps.Count - 1].at;
                            step.segment = steps[steps.Count - 1].segment;
                            steps[steps.Count - 1] = step;
                        } else steps.Add(step);
                    }
                    last = item;
                    pending = -1; flag = 0; circle = false;
                }
                distance += item.Meters;
            }
            if (steps.Count == 0) steps.Add(new Instruction { kind = "start", text = "Continue ahead" });
            steps.Add(new Instruction {
                kind = "arrive", target=destination, text = "Arrive at " + (string.IsNullOrEmpty(destination) ? "destination" : destination),
                segment = parts.Count - 1, at = distance
            });
            // Station access can include a near-zero length footpath at a
            // boarding point. Never tell the player to walk zero metres.
            if (mode==Transit && steps.Count>2 && steps[0].kind=="walk" &&
                steps[1].kind=="board" && steps[1].at<1) {
                steps.RemoveAt(0);steps[0].at=0;steps[0].segment=0;
            }
            for (int i = 0; i < steps.Count - 1; i++) steps[i].meters = steps[i + 1].at - steps[i].at;
            return steps;
        }

        public static Dictionary<int,double> Footprint(IList<SegmentInfo> parts)
        {
            var lengths = new Dictionary<int,double>();
            foreach (var item in parts) {
                if (item.Junction || item.Edge == 0) continue;
                lengths.TryGetValue(item.Edge, out double old);
                lengths[item.Edge] = old + item.Meters;
            }
            return lengths;
        }

        public static bool Different(Dictionary<int,double> a, Dictionary<int,double> b)
        {
            double one = 0, two = 0, overlap = 0;
            foreach (var pair in a) {
                one += pair.Value;
                if (b.TryGetValue(pair.Key, out var other)) overlap += Math.Min(pair.Value, other);
            }
            foreach (var pair in b) two += pair.Value;
            double shorter = Math.Min(one, two);
            return shorter > 0 && shorter - overlap >= Math.Min(65, shorter * .18)
                && overlap < shorter * .90;
        }

        public static bool Backtracks(IList<SegmentInfo> parts)
        {
            var seen = new HashSet<int>();
            int prev = 0;
            foreach (var item in parts) {
                if (item.Junction || item.Edge == 0) continue;
                if (item.Edge != prev && !seen.Add(item.Edge)) return true;
                prev = item.Edge;
            }
            return false;
        }

        public static string Via(IList<SegmentInfo> parts, ISet<int> previousStreets, ISet<string> usedLabels = null)
        {
            var lengths = new Dictionary<string,double>();
            var unique = new HashSet<string>();
            string best = "";
            double score = -1;
            foreach (var item in parts) {
                if (item.Junction) continue;
                if (!string.IsNullOrWhiteSpace(item.Vehicle)) return item.Vehicle;
                string name = item.Name;
                if (string.IsNullOrWhiteSpace(name) || name == "the road" || name == "the path") continue;
                lengths.TryGetValue(name, out double old);
                lengths[name] = old + item.Meters;
                if (!previousStreets.Contains(item.Street)) unique.Add(name);
            }
            foreach (var entry in lengths) {
                if (usedLabels != null && usedLabels.Contains(entry.Key)) continue;
                double n = entry.Value * (unique.Contains(entry.Key) ? 4 : 1);
                if (n > score) { best = entry.Key; score = n; }
            }
            return best;
        }

        public static bool SensibleAlternate(double meters, double seconds, double primaryMeters, double primarySeconds)
        {
            return meters > 5 && seconds > 0 && meters < primaryMeters * 1.72 + 75
                && seconds < primarySeconds * 1.8 + 25;
        }
    }
}
