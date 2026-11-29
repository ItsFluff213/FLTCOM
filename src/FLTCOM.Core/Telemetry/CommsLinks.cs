using System;
using System.Collections.Generic;
using FLTCOM.Core.Protocol;

namespace FLTCOM.Core.Telemetry
{
    /// <summary>Turns the hops of every vessel's control path into the link list the display draws.</summary>
    public static class CommsLinks
    {
        public static string VesselKey(uint vesselId) => "vessel:" + vesselId;

        public static string StationKey(string nodeName) => "station:" + nodeName;

        /// <summary>
        /// One link per pair of nodes, whichever way the signal runs and however many paths share it, at the strongest
        /// reading. A hop with an end FLTCOM cannot name (null) or that loops on itself is dropped.
        /// </summary>
        public static IReadOnlyList<CommsLink> Merge(IEnumerable<(string? From, string? To, double Strength)> hops)
        {
            var strongest = new Dictionary<(string, string), double>();
            foreach (var (from, to, strength) in hops)
            {
                if (from == null || to == null || from == to)
                {
                    continue;
                }
                var key = string.CompareOrdinal(from, to) < 0 ? (from, to) : (to, from);
                double clamped = double.IsNaN(strength) ? 0 : Math.Max(0, Math.Min(1, strength));
                if (!strongest.TryGetValue(key, out double known) || clamped > known)
                {
                    strongest[key] = clamped;
                }
            }

            var links = new List<CommsLink>(strongest.Count);
            foreach (var pair in strongest)
            {
                links.Add(new CommsLink(pair.Key.Item1, pair.Key.Item2, pair.Value));
            }
            links.Sort((a, b) =>
            {
                int byFrom = string.CompareOrdinal(a.From, b.From);
                return byFrom != 0 ? byFrom : string.CompareOrdinal(a.To, b.To);
            });
            return links;
        }

        /// <summary>
        /// While <see cref="CommsFilter"/> holds vessels on their last link through an unsolved network, the game has no
        /// paths to read; keep drawing the last links instead of none.
        /// </summary>
        public static IReadOnlyList<CommsLink> Hold(IReadOnlyList<CommsLink> fresh, IReadOnlyList<CommsLink> previous, bool anyVesselLinked) =>
            fresh.Count == 0 && anyVesselLinked ? previous : fresh;
    }
}
