// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Diagnostics;
using System.Threading;
using osu.Framework.Platform;
using osu.Framework.Platform.Linux.Native;
using osu.Framework.Platform.Windows.Native;

namespace osu.Framework.Timing
{
    /// <summary>
    /// A FrameClock which will limit the number of frames processed by adding Thread.Sleep calls on each ProcessFrame.
    /// </summary>
    public class ThrottledFrameClock : FramedClock, IDisposable
    {
        /// <summary>
        /// The target number of updates per second. Only used when <see cref="Throttling"/> is <c>true</c>.
        /// </summary>
        /// <remarks>
        /// A value of 0 is treated the same as "unlimited" or <see cref="double.MaxValue"/>.
        /// </remarks>
        public double MaximumUpdateHz = 1000.0;

        /// <summary>
        /// Whether throttling should be enabled. Defaults to <c>true</c>.
        /// </summary>
        public bool Throttling = true;

        /// <summary>
        /// Torii: when enabled (used on DrawThread while active under <see cref="Configuration.FrameSync.VSyncVRR"/>),
        /// replaces pure OS timer sleep with hybrid OS sleep + short high-resolution spin tail and bounds catch-up debt.
        /// This removes the ~0.5-1.5 ms timer jitter and catch-up bursts that collide with the VSync ceiling on VRR panels.
        /// </summary>
        public bool PreciseFramePacing;

        /// <summary>
        /// The time spent in a Thread.Sleep state during the last frame.
        /// </summary>
        public double TimeSlept { get; private set; }

        private readonly INativeSleep? nativeSleep;

        internal ThrottledFrameClock()
        {
            if (RuntimeInfo.OS == RuntimeInfo.Platform.Windows)
                nativeSleep = new WindowsNativeSleep();
            else if (RuntimeInfo.IsUnix && UnixNativeSleep.Available)
                nativeSleep = new UnixNativeSleep();
        }

        public override void ProcessFrame()
        {
            Debug.Assert(MaximumUpdateHz >= 0);

            base.ProcessFrame();

            if (Throttling && MaximumUpdateHz > 0 && MaximumUpdateHz < double.MaxValue)
                throttle();
            else
                TimeSlept = 0;

            Debug.Assert(TimeSlept <= ElapsedFrameTime);
        }

        private double accumulatedSleepError;

        private void throttle()
        {
            double excessFrameTime = 1000d / MaximumUpdateHz - ElapsedFrameTime;

            TimeSlept = sleepAndUpdateCurrent(Math.Max(0, excessFrameTime + accumulatedSleepError));

            accumulatedSleepError += excessFrameTime - TimeSlept;

            if (PreciseFramePacing)
            {
                // Under VRR, never bank multi-frame catch-up debt: catch-up bursts run faster than the VRR cap
                // and slam into the display's VSync ceiling, causing multi-frame micro-stutter cascades.
                accumulatedSleepError = Math.Clamp(accumulatedSleepError, -0.5, 0.5);
            }
            else
            {
                // Never allow the sleep error to become too negative and induce too many catch-up frames
                accumulatedSleepError = Math.Max(-1000 / 30.0, accumulatedSleepError);
            }
        }

        private double sleepAndUpdateCurrent(double milliseconds)
        {
            // By returning here, in cases where the game is not keeping up, we don't yield.
            // Not 100% sure if we want to do this, but let's give it a try.
            if (milliseconds <= 0)
                return 0;

            double before = CurrentTime;

            if (PreciseFramePacing)
            {
                const double spin_margin_ms = 1.5;
                double targetTime = before + milliseconds;
                double sleepMs = milliseconds - spin_margin_ms;

                if (sleepMs > 0.5)
                {
                    TimeSpan sleepSpan = TimeSpan.FromMilliseconds(sleepMs);

                    if (nativeSleep?.Sleep(sleepSpan) != true)
                        Thread.Sleep(sleepSpan);
                }

                while (SourceTime < targetTime)
                    Thread.SpinWait(1);

                return (CurrentTime = SourceTime) - before;
            }

            TimeSpan timeSpan = TimeSpan.FromMilliseconds(milliseconds);

            if (nativeSleep?.Sleep(timeSpan) != true)
                Thread.Sleep(timeSpan);

            return (CurrentTime = SourceTime) - before;
        }

        public void Dispose()
        {
            nativeSleep?.Dispose();
        }
    }
}
