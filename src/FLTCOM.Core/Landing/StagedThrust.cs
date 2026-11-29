using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace FLTCOM.Core.Landing
{
    /// <summary>
    /// One stretch of constant thrust: the engines that fire in a stage burning the fuel they can draw, from
    /// <see cref="StartMass"/> down to <see cref="EndMass"/>. SI units: newtons, kilograms, m/s.
    /// </summary>
    public sealed class ThrustStage
    {
        public ThrustStage(int stage, double thrust, double startMass, double endMass, double exhaustVelocity)
        {
            if (!(thrust > 0) || !(exhaustVelocity > 0) || !(startMass > 0) || !(endMass > 0) || endMass > startMass)
            {
                throw new ArgumentException("a thrust stage needs thrust, exhaust speed and a start mass at or above its end mass: "
                    + thrust.ToString(CultureInfo.InvariantCulture) + " N, " + exhaustVelocity.ToString(CultureInfo.InvariantCulture) + " m/s, "
                    + startMass.ToString(CultureInfo.InvariantCulture) + " to " + endMass.ToString(CultureInfo.InvariantCulture) + " kg");
            }
            Stage = stage;
            Thrust = thrust;
            StartMass = startMass;
            EndMass = endMass;
            ExhaustVelocity = exhaustVelocity;
        }

        /// <summary>KSP's stage number: the stage that fires these engines.</summary>
        public int Stage { get; }

        /// <summary>Newtons, with the engines' thrust limiters.</summary>
        public double Thrust { get; }

        public double StartMass { get; }

        public double EndMass { get; }

        public double ExhaustVelocity { get; }

        /// <summary>Kilograms the engines burn until they flame out.</summary>
        public double Fuel => StartMass - EndMass;

        public double MassFlow => Thrust / ExhaustVelocity;

        /// <summary>Seconds at full throttle until the engines flame out.</summary>
        public double BurnTime => Fuel / MassFlow;

        public double DeltaV => ExhaustVelocity * Math.Log(StartMass / EndMass);

        /// <summary>
        /// The stages that push, in firing order, from the fuel flow's figures in kN and t: a stage of decouplers only, or
        /// of engines without fuel, has nothing to brake with.
        /// </summary>
        public static IReadOnlyList<ThrustStage> FromFlow(IEnumerable<Propulsion.StageDeltaV> stages) =>
            stages.Where(s => s.Thrust > 0 && s.DeltaV > 0 && s.EndMass > 0 && s.StartMass > s.EndMass)
                .Select(s => new ThrustStage(s.Stage, s.Thrust * 1000, s.StartMass * 1000, s.EndMass * 1000, s.ExhaustVelocity))
                .ToList();

        /// <summary>The rest of this stage after <paramref name="deltaV"/> of it is spent.</summary>
        internal ThrustStage After(double deltaV) => new ThrustStage(Stage, Thrust, Math.Max(EndMass, StartMass * Math.Exp(-deltaV / ExhaustVelocity)), EndMass, ExhaustVelocity);

        internal ThrustStage From(double mass, double thrust) => new ThrustStage(Stage, thrust, mass, EndMass, ExhaustVelocity);

        public string Describe() =>
            "stage " + Stage.ToString(CultureInfo.InvariantCulture) + " " + F(Thrust / 1000, "0") + " kN, fuel " + F(Fuel / 1000, "0.00") + " t, burns " + F(BurnTime, "0") + " s, "
            + F(DeltaV, "0") + " m/s";

        private static string F(double x, string format) => x.ToString(format, CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// The thrust a vessel will have while it stops: the stages it fires in turn, each until its engines flame out, with
    /// a pause at each staging. Answers how far a full-thrust stop takes and the fastest it may move to stop within a
    /// height, both as if the whole speed pointed straight down against gravity.
    /// </summary>
    /// <remarks>
    /// The stop is solved in closed form. Within a burn the speed taken off after τ seconds is
    /// R(τ) = ve·ln(m0/m) with m = m0 − ṁτ, and its integral is (ve/ṁ)·[(m0 − m) − m·ln(m0/m)]. A pause takes
    /// nothing off. The stop from speed V ends at the first T where R(T) − gT = V, and covers V·T − ∫R + gT²/2.
    /// Within a burn R − gτ is convex, so it crosses V once and Newton from the burn's end converges from above.
    /// </remarks>
    public sealed class StagedThrust
    {
        /// <summary>Seconds without thrust at each staging: the stager waits a second between stagings.</summary>
        public const double StagingPause = 1;

        private readonly Segment[] _segments;

        private StagedThrust(Segment[] segments, double mass)
        {
            _segments = segments;
            Mass = mass;
        }

        /// <summary>Kilograms now.</summary>
        public double Mass { get; }

        /// <summary>The stages still to burn, in firing order.</summary>
        public IReadOnlyList<ThrustStage> Stages => _segments.Where(s => s.Burn != null).Select(s => s.Burn!).ToList();

        /// <summary>One stage of unknown fuel, burning as long as it is asked to without getting lighter: what a vessel without a stage plan has.</summary>
        public bool Unlimited => _segments.Length == 1 && _segments[0].Unlimited;

        /// <summary>Newtons the engines push with now; zero while staging.</summary>
        public double Thrust => _segments.Length == 0 ? 0 : _segments[0].Thrust;

        /// <summary>m/s² at full throttle now.</summary>
        public double Accel => _segments.Length == 0 ? 0 : _segments[0].Accel;

        /// <summary>Seconds of staging before the first stage pushes.</summary>
        public double Pause => _segments.TakeWhile(s => s.Burn == null && !s.Unlimited).Sum(s => s.Duration);

        /// <summary>The same stages without the staging under way now.</summary>
        public StagedThrust Burning => Pause > 0 ? new StagedThrust(_segments.SkipWhile(s => s.Burn == null && !s.Unlimited).ToArray(), Mass) : this;

        /// <summary>m/s every stage holds; infinite when <see cref="Unlimited"/>.</summary>
        public double DeltaV => Unlimited ? double.PositiveInfinity : _segments.Sum(s => s.Burn?.DeltaV ?? 0);

        /// <summary>The thrust the old guide had: this much push for as long as it is asked, never lighter.</summary>
        public static StagedThrust Constant(double mass, double thrust) =>
            new StagedThrust(thrust > 0 && mass > 0 ? new[] { Segment.Constant(thrust / mass, thrust) } : Array.Empty<Segment>(), mass);

        /// <summary>The stages in firing order, with a pause wherever the stage number changes.</summary>
        public static StagedThrust Of(IEnumerable<ThrustStage> stages)
        {
            var list = stages.ToList();
            return new StagedThrust(Build(list), list.Count > 0 ? list[0].StartMass : 0);
        }

        /// <summary>
        /// The plan read from the fuel flow lined up with the vessel as it is now, between two readings of the plan. Stages
        /// burnt out by now are gone; the burning one starts at <paramref name="mass"/> with the engines' <paramref name="thrust"/>
        /// now. A vessel heavier than the next stage starts, or without thrust, is staging: a pause comes first. Without a
        /// plan, or past its end with thrust still on, it is <see cref="Constant"/>.
        /// </summary>
        public static StagedThrust Live(IReadOnlyList<ThrustStage>? plan, double mass, double thrust)
        {
            if (plan == null || plan.Count == 0)
            {
                return Constant(mass, thrust);
            }
            const double Slack = 1;
            int first = 0;
            while (first < plan.Count && plan[first].EndMass >= mass - Slack)
            {
                first++;
            }
            if (first == plan.Count)
            {
                return Constant(mass, thrust);
            }
            var rest = new List<ThrustStage>();
            ThrustStage now = plan[first];
            bool burning = thrust > 0 && mass <= now.StartMass + Slack;
            if (burning)
            {
                rest.Add(now.From(Math.Min(mass, now.StartMass), thrust));
            }
            else
            {
                rest.Add(now);
            }
            for (int i = first + 1; i < plan.Count; i++)
            {
                rest.Add(plan[i]);
            }
            Segment[] segments = Build(rest);
            if (!burning)
            {
                segments = new[] { Segment.Pause(StagingPause) }.Concat(segments).ToArray();
            }
            return new StagedThrust(segments, mass);
        }

        private static Segment[] Build(IReadOnlyList<ThrustStage> stages)
        {
            var segments = new List<Segment>();
            for (int i = 0; i < stages.Count; i++)
            {
                if (i > 0 && stages[i].Stage != stages[i - 1].Stage)
                {
                    segments.Add(Segment.Pause(StagingPause * Math.Max(1, stages[i - 1].Stage - stages[i].Stage)));
                }
                segments.Add(Segment.Of(stages[i]));
            }
            return segments.ToArray();
        }

        /// <summary>What is left after <paramref name="deltaV"/> m/s of it is spent, the pauses passed on the way kept as they come.</summary>
        public StagedThrust After(double deltaV)
        {
            if (deltaV <= 0 || Unlimited || _segments.Length == 0)
            {
                return this;
            }
            double left = deltaV;
            for (int i = 0; i < _segments.Length; i++)
            {
                ThrustStage? burn = _segments[i].Burn;
                if (burn == null)
                {
                    continue;
                }
                if (left < burn.DeltaV)
                {
                    ThrustStage rest = burn.After(left);
                    var segments = new List<Segment> { Segment.Of(rest) };
                    segments.AddRange(_segments.Skip(i + 1));
                    return new StagedThrust(segments.ToArray(), rest.StartMass);
                }
                left -= burn.DeltaV;
            }
            return new StagedThrust(Array.Empty<Segment>(), _segments.Last(s => s.Burn != null).Burn!.EndMass);
        }

        /// <summary>m/s² at full throttle once <paramref name="deltaV"/> m/s is spent; zero past the last stage.</summary>
        public double AccelAfter(double deltaV)
        {
            StagedThrust rest = After(deltaV);
            return rest._segments.FirstOrDefault(s => s.Thrust > 0) is Segment s ? s.Thrust / (s.Burn?.StartMass ?? rest.Mass) : 0;
        }

        /// <summary>
        /// The most speed full thrust takes off against gravity <paramref name="g"/> before the last stage flames out, m/s:
        /// no stop from faster can end. Infinite when <see cref="Unlimited"/> and stronger than gravity.
        /// </summary>
        public double Capacity(double g)
        {
            if (Unlimited)
            {
                return _segments[0].Accel > g ? double.PositiveInfinity : 0;
            }
            double best = 0;
            double r = 0, t = 0;
            foreach (Segment s in _segments)
            {
                r += s.SpeedOff(s.Duration);
                t += s.Duration;
                best = Math.Max(best, r - g * t);
            }
            return best;
        }

        /// <summary>
        /// Metres a full-thrust stop from <paramref name="speed"/> straight down takes. Past the <see cref="Capacity"/> the
        /// last stage is counted on as if its fuel lasted, so a vessel that cannot stop still brakes as late as it can and
        /// meets the ground as slowly as its fuel allows; infinite only when the last engine cannot outpush gravity.
        /// </summary>
        public double StopDistance(double speed, double g) => Stop(speed, g).Distance;

        /// <summary>Seconds of the stop <see cref="StopDistance"/> measures.</summary>
        public double StopTime(double speed, double g) => Stop(speed, g).Time;

        /// <summary>
        /// The fastest the vessel may move and still stop within <paramref name="height"/> at full thrust against its
        /// motion, under gravity <paramref name="g"/>, m/s, with <paramref name="sinDown"/> of the speed pointing down.
        /// </summary>
        /// <remarks>
        /// Two bounds on the height a stop uses, and the speed is allowed if either fits. The stop straight down: the
        /// path is never longer, as the speed falls at least at thrust less gravity. And the fall while the stop lasts:
        /// gravity adds at most g to the sink each second, and the stop lasts at most as long as straight down, so the
        /// drop is at most v·sinDown·T + g·T²/2. Straight down the first is the tighter; across, where a weak last stage
        /// would brake hundreds of kilometres early on the first, the second. A plan without stages keeps the first.
        /// </remarks>
        public double MaxSpeed(double height, double g, double sinDown)
        {
            double straight = MaxSpeed(height, g);
            if (Unlimited || height <= 0 || _segments.Length == 0 || sinDown >= 1)
            {
                return straight;
            }
            double sink = Math.Max(0, sinDown);
            double Drop(double v)
            {
                double t = StopTime(v, g);
                return double.IsInfinity(t) ? double.PositiveInfinity : v * sink * t + 0.5 * g * t * t;
            }
            if (Drop(straight) >= height)
            {
                return straight;
            }
            double lo = straight, hi = Math.Max(2 * straight, 1);
            while (Drop(hi) < height)
            {
                lo = hi;
                hi *= 2;
                if (hi > 1e6)
                {
                    return lo;
                }
            }
            for (int i = 0; i < 40 && hi - lo > 1e-3; i++)
            {
                double mid = 0.5 * (lo + hi);
                if (Drop(mid) < height)
                {
                    lo = mid;
                }
                else
                {
                    hi = mid;
                }
            }
            return lo;
        }

        /// <summary>
        /// The fastest the vessel may move straight down and still stop within <paramref name="height"/> at full thrust
        /// against gravity <paramref name="g"/>, m/s.
        /// </summary>
        public double MaxSpeed(double height, double g)
        {
            if (height <= 0 || _segments.Length == 0)
            {
                return 0;
            }
            if (Unlimited)
            {
                return Math.Sqrt(2 * Math.Max(0, _segments[0].Accel - g) * height);
            }
            // The distance grows with the speed and bends upward (its slope is the stop's time), so Newton from any
            // start lands above the answer and then walks down onto it; the bracket catches a step past the end.
            double lo = 0, hi = Math.Max(1, Accel * 10);
            while (Stop(hi, g).Distance < height)
            {
                if (hi > 1e6)
                {
                    return hi;
                }
                hi *= 2;
            }
            double v = Math.Min(hi, Math.Sqrt(2 * Math.Max(0.1, Accel - g) * height));
            for (int i = 0; i < 60; i++)
            {
                (double distance, double time) = Stop(v, g);
                double error = distance - height;
                if (error > 0)
                {
                    hi = v;
                }
                else
                {
                    lo = v;
                }
                if (Math.Abs(error) < 1e-4 * Math.Max(1, height) || hi - lo < 1e-6)
                {
                    return v;
                }
                double next = time > 0 ? v - error / time : 0.5 * (lo + hi);
                v = next > lo && next < hi ? next : 0.5 * (lo + hi);
            }
            return lo;
        }

        /// <summary>
        /// The most speed full thrust takes off in <paramref name="seconds"/> against gravity <paramref name="g"/>, m/s:
        /// what the powered coast through the air may count on before the ground.
        /// </summary>
        public double SpeedOff(double seconds, double g)
        {
            double r = 0, t = 0;
            foreach (Segment s in _segments)
            {
                double dt = Math.Min(s.Duration, seconds - t);
                if (dt <= 0)
                {
                    break;
                }
                r += s.SpeedOff(dt);
                t += dt;
            }
            return r - g * seconds;
        }

        /// <summary>Per stage, thrust, fuel, burn time and delta-v; then the stop from <paramref name="speed"/> m/s.</summary>
        public string Describe(double speed, double g)
        {
            string stages = Unlimited
                ? "one stage of unknown fuel at " + F(Thrust / 1000, "0") + " kN"
                : _segments.Length == 0 ? "no stage with fuel" : string.Join("; ", _segments.Where(s => s.Burn != null).Select(s => s.Burn!.Describe()));
            (double distance, double time) = Stop(speed, g);
            double capacity = Capacity(g);
            string stop = speed > capacity
                ? "cannot stop from " + F(speed, "0") + " m/s: full thrust takes off only " + F(capacity, "0") + " m/s against gravity before the last stage runs dry"
                : "stop from " + F(speed, "0") + " m/s takes " + F(distance, "0") + " m and " + F(time, "0") + " s";
            return stages + "; " + stop;
        }

        /// <summary>The stage numbers in firing order, "3→2".</summary>
        public string Sequence => Unlimited || _segments.Length == 0 ? "?" : string.Join("→", Stages.Select(s => s.Stage.ToString(CultureInfo.InvariantCulture)).Distinct());

        private (double Distance, double Time) Stop(double speed, double g)
        {
            if (speed <= 0)
            {
                return (0, 0);
            }
            double r = 0, integral = 0, t = 0;
            foreach (Segment s in _segments)
            {
                double end = s.Duration;
                bool reaches = double.IsInfinity(end) ? s.Accel > g : r + s.SpeedOff(end) - g * (t + end) >= speed;
                if (reaches)
                {
                    // R(τ) − gτ is convex in τ and below the speed at τ = 0, so it crosses once; Newton from the end converges from above.
                    double tau = double.IsInfinity(end) ? (speed - (r - g * t)) / Math.Max(1e-9, s.Accel - g) : end;
                    for (int i = 0; i < 50; i++)
                    {
                        double f = r + s.SpeedOff(tau) - g * (t + tau) - speed;
                        double slope = s.AccelAt(tau) - g;
                        if (slope <= 0)
                        {
                            break;
                        }
                        double step = f / slope;
                        tau = Math.Max(0, tau - step);
                        if (Math.Abs(step) < 1e-9 * Math.Max(1, tau))
                        {
                            break;
                        }
                    }
                    double time = t + tau;
                    double taken = integral + r * tau + s.Integral(tau);
                    return (speed * time - taken + 0.5 * g * time * time, time);
                }
                integral += r * end + s.Integral(end);
                r += s.SpeedOff(end);
                t += end;
            }
            // Past the last stage's fuel: its engines go on pushing the empty stage, which only the stop's length uses.
            ThrustStage? last = _segments.LastOrDefault(s => s.Burn != null).Burn;
            double a = last == null ? 0 : last.Thrust / last.EndMass;
            if (a <= g)
            {
                return (double.PositiveInfinity, double.PositiveInfinity);
            }
            double left = speed - (r - g * t);
            double extra = left / (a - g);
            double end2 = t + extra;
            double taken2 = integral + r * extra + 0.5 * a * extra * extra;
            return (speed * end2 - taken2 + 0.5 * g * end2 * end2, end2);
        }

        private static string F(double x, string format) => x.ToString(format, CultureInfo.InvariantCulture);

        /// <summary>A burn, a staging pause, or the unlimited constant push.</summary>
        private readonly struct Segment
        {
            private Segment(ThrustStage? burn, double pause, double constantAccel, double constantThrust)
            {
                Burn = burn;
                PauseTime = pause;
                ConstantAccel = constantAccel;
                ConstantThrust = constantThrust;
            }

            public ThrustStage? Burn { get; }

            private double PauseTime { get; }

            private double ConstantAccel { get; }

            private double ConstantThrust { get; }

            public bool Unlimited => Burn == null && ConstantAccel > 0;

            public static Segment Of(ThrustStage burn) => new Segment(burn, 0, 0, 0);

            public static Segment Pause(double seconds) => new Segment(null, seconds, 0, 0);

            public static Segment Constant(double accel, double thrust) => new Segment(null, 0, accel, thrust);

            public double Thrust => Burn?.Thrust ?? ConstantThrust;

            public double Duration => Burn?.BurnTime ?? (Unlimited ? double.PositiveInfinity : PauseTime);

            /// <summary>m/s² at full throttle at the start.</summary>
            public double Accel => Burn != null ? Burn.Thrust / Burn.StartMass : ConstantAccel;

            public double AccelAt(double tau) => Burn != null ? Burn.Thrust / (Burn.StartMass - Burn.MassFlow * tau) : ConstantAccel;

            /// <summary>Speed taken off in the first <paramref name="tau"/> seconds, without gravity.</summary>
            public double SpeedOff(double tau)
            {
                if (Burn != null)
                {
                    double m = Math.Max(Burn.EndMass, Burn.StartMass - Burn.MassFlow * tau);
                    return Burn.ExhaustVelocity * Math.Log(Burn.StartMass / m);
                }
                return ConstantAccel * tau;
            }

            /// <summary>The integral of <see cref="SpeedOff"/> over the first <paramref name="tau"/> seconds.</summary>
            public double Integral(double tau)
            {
                if (Burn != null)
                {
                    double m = Math.Max(Burn.EndMass, Burn.StartMass - Burn.MassFlow * tau);
                    return Burn.ExhaustVelocity / Burn.MassFlow * (Burn.StartMass - m - m * Math.Log(Burn.StartMass / m));
                }
                return 0.5 * ConstantAccel * tau * tau;
            }
        }
    }
}
