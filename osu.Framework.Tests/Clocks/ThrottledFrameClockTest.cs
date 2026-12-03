// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using NUnit.Framework;
using osu.Framework.Timing;

namespace osu.Framework.Tests.Clocks
{
    [TestFixture]
    public class ThrottledFrameClockTest
    {
        [Test]
        public void TestPreciseFramePacingMaintainsTargetCadenceWithoutCatchUpBurst()
        {
            using var clock = new ThrottledFrameClock
            {
                MaximumUpdateHz = 140.0, // ~7.14 ms target (144 Hz VRR sweet spot)
                PreciseFramePacing = true,
            };

            // Warm-up
            clock.ProcessFrame();
            clock.ProcessFrame();

            // Simulate a 25 ms hiccup (e.g., GC pause)
            Thread.Sleep(25);
            clock.ProcessFrame();

            // Measure the next 20 frames: none should fire a sub-5 ms catch-up burst
            var intervals = new List<double>();
            double prev = clock.CurrentTime;

            for (int i = 0; i < 20; i++)
            {
                clock.ProcessFrame();
                double dt = clock.CurrentTime - prev;
                prev = clock.CurrentTime;
                intervals.Add(dt);
            }

            double minDt = intervals.Min();
            double avgDt = intervals.Average();

            // Target is 7.14 ms; bounded catch-up debt ([-0.5, 0.5] ms) guarantees no frame collapses below 5.5 ms
            Assert.That(minDt, Is.GreaterThanOrEqualTo(5.5), $"Expected no catch-up burst below 5.5 ms, got min={minDt:F3} ms");
            Assert.That(avgDt, Is.InRange(6.5, 9.0), $"Expected average cadence near 7.14 ms, got avg={avgDt:F3} ms");
        }
    }
}
