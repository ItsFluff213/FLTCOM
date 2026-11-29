namespace FLTCOM.Core.Landing
{
    /// <summary>Where a descent stands now, for the display: the guide's phase, height over the ground, sink rate and predicted miss.</summary>
    public sealed class DescentReading
    {
        public DescentReading(LandingPhase phase, double altitude, double verticalSpeed, double miss, Clearance? clearance = null, bool stopping = false, TouchdownSpot? touchdown = null)
        {
            Phase = phase;
            Altitude = altitude;
            VerticalSpeed = verticalSpeed;
            Miss = miss;
            Clearance = clearance;
            Stopping = stopping;
            Touchdown = touchdown;
        }

        public LandingPhase Phase { get; }

        /// <summary>Metres above the ground under the vessel.</summary>
        public double Altitude { get; }

        /// <summary>m/s, negative while coming down.</summary>
        public double VerticalSpeed { get; }

        /// <summary>Metres from the predicted touchdown to the target; infinity before the first prediction lands.</summary>
        public double Miss { get; }

        /// <summary>High ground the braking stays over; null when none stands in the way.</summary>
        public Clearance? Clearance { get; }

        /// <summary>The braking is a full-thrust stop that holds height or climbs.</summary>
        public bool Stopping { get; }

        /// <summary>Where the final descent puts the vessel down; null before it begins.</summary>
        public TouchdownSpot? Touchdown { get; }
    }
}
