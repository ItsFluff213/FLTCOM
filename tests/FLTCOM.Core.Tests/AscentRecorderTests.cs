using System.Globalization;
using System.Linq;
using FLTCOM.Core.Planning;
using Xunit;

namespace FLTCOM.Core.Tests
{
    public class AscentRecorderTests
    {
        private static AscentSample At(double ut, double aoa = 1, double q = 5000, double altitude = 3000, double speed = 200, double control = 0.1) =>
            new AscentSample(ut, AscentPhase.Turn, altitude, speed, 150, 0.6, q, aoa, 2, 0.5, 70, 1, 1.8, 12.5, 2, control, 0.3);

        private static int Rows(AscentRecorder recorder, double from, double to, System.Func<double, AscentSample> sample)
        {
            int rows = 0;
            int steps = (int)System.Math.Round((to - from) / 0.02);
            for (int i = 0; i <= steps; i++)
            {
                if (recorder.Add(sample(from + i * 0.02)))
                {
                    rows++;
                }
            }
            return rows;
        }

        [Fact]
        public void StableFlightWritesOneRowPerSecond()
        {
            Assert.Equal(6, Rows(new AscentRecorder(), 100, 105, ut => At(ut)));
        }

        [Fact]
        public void UnstableStretchWritesFastAndMarksBothTransitions()
        {
            var recorder = new AscentRecorder();
            var written = new System.Collections.Generic.List<double>();
            for (int i = 0; i <= 500; i++)
            {
                double ut = i * 0.02;
                bool unstable = ut >= 2.01 && ut < 4.01;
                if (recorder.Add(At(ut, aoa: unstable ? 25 : 2)))
                {
                    written.Add(ut);
                }
            }

            Assert.Contains(written, t => System.Math.Abs(t - 2.02) < 1e-6);
            Assert.Contains(written, t => System.Math.Abs(t - 4.02) < 1e-6);
            int inside = written.Count(t => t >= 2.02 && t <= 4.0);
            Assert.InRange(inside, 9, 11);
            Assert.InRange(written.Count(t => t < 2.0 || t > 4.1), 6, 8);
        }

        [Fact]
        public void LowPressureDoesNotCountAsUnstable()
        {
            var recorder = new AscentRecorder();
            Assert.Equal(6, Rows(recorder, 0, 5, ut => At(ut, aoa: 40, q: 500)));
            Assert.EndsWith("stayed stable", recorder.Summary("X"));
        }

        [Fact]
        public void RowUsesDotDecimalsInGermanCulture()
        {
            CultureInfo old = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = new CultureInfo("de-DE");
                var recorder = new AscentRecorder();
                recorder.Add(At(10));
                string row = recorder.Row(At(12.5, aoa: 3.25));

                Assert.Equal(AscentRecorder.Header.Split(',').Length, row.Split(',').Length);
                Assert.StartsWith("2.50,Turn,3000,200.0,150.0,0.60,5.00,3.3,", row);
            }
            finally
            {
                CultureInfo.CurrentCulture = old;
            }
        }

        [Fact]
        public void SummaryReportsMaxQAndFirstUnstableMoment()
        {
            var recorder = new AscentRecorder();
            recorder.Add(At(100, q: 2000, altitude: 1000, speed: 100));
            recorder.Add(At(110, q: 30000, altitude: 8000, speed: 400));
            recorder.Add(At(112, aoa: 30, q: 20000, altitude: 9500, speed: 450, control: 1));
            recorder.Add(At(115, q: 10000, altitude: 12000, speed: 500));

            string summary = recorder.Summary("Dart");

            Assert.Contains("Dart", summary);
            Assert.Contains("max q 30.0 kPa at 8.0 km, 400 m/s", summary);
            Assert.Contains("max AoA 30.0 deg at 9.5 km", summary);
            Assert.Contains("max control 1.00", summary);
            Assert.Contains("first unstable at t+12.0 s, 9.5 km, 450 m/s, q 20.0 kPa", summary);
        }

        [Fact]
        public void CleanRunSaysStayedStable()
        {
            var recorder = new AscentRecorder();
            recorder.Add(At(0));
            recorder.Add(At(1, q: 8000));
            Assert.Contains("stayed stable", recorder.Summary("Heavy"));
        }
    }
}
