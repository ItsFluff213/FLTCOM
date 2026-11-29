namespace FLTCOM.Core.Landing
{
    /// <summary>
    /// Decides when a descending lander stops steering to let a swing die out. A swing past <see cref="Start"/> cuts the
    /// engine and holds one direction until the turn rate stays under <see cref="Calm"/> for <see cref="CalmSeconds"/>.
    /// Close to the ground the engine is needed more than the calm, so the lander keeps flying there.
    /// </summary>
    public sealed class SpinSettle
    {
        /// <summary>Degrees per second, under the 60 deg/s where FLTCOM lets go.</summary>
        public const double Start = 25;

        public const double Calm = 5;
        public const double CalmSeconds = 1;
        public const double MinHeight = 300;

        private double? _calmSince;

        public bool Settling { get; private set; }

        /// <summary>Whether to hold still this frame. Feed every frame of one descent in order.</summary>
        public bool Step(double time, double spinDps, double heightAboveGround)
        {
            if (heightAboveGround < MinHeight)
            {
                Settling = false;
                return false;
            }
            if (!Settling)
            {
                Settling = spinDps > Start;
                _calmSince = null;
                return Settling;
            }
            _calmSince = spinDps < Calm ? _calmSince ?? time : (double?)null;
            Settling = !(time - _calmSince >= CalmSeconds);
            return Settling;
        }
    }
}
