// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Runtime.Versioning;
using Android.Content;
using Android.Runtime;
using Org.Libsdl.App;
using osu.Framework.Graphics;
using osu.Framework.Platform;
using osu.Framework.Bindables;
using Android.Views;
using AndroidX.Core.View;
using AndroidX.Window.Layout;

namespace osu.Framework.Android
{
    internal class AndroidGameSurface : SDLSurface, ViewTreeObserver.IOnGlobalFocusChangeListener, View.IOnCapturedPointerListener
    {
        private AndroidGameActivity activity { get; } = null!;

        public BindableSafeArea SafeAreaPadding { get; } = new BindableSafeArea();

        public AndroidGameSurface(AndroidGameActivity activity, Context? context)
            : base(context)
        {
            init();
            this.activity = activity;
        }

        protected AndroidGameSurface(IntPtr javaReference, JniHandleOwnership transfer)
            : base(javaReference, transfer)
        {
            init();
        }

        private void init()
        {
            if (OperatingSystem.IsAndroidVersionAtLeast(26))
            {
                // disable ugly green border when view is focused via hardware keyboard/mouse.
                DefaultFocusHighlightEnabled = false;

                ViewTreeObserver?.AddOnGlobalFocusChangeListener(this);
            }
        }

        private volatile bool isSurfaceReady;

        public bool IsSurfaceReady => isSurfaceReady;

        protected override void HandlePause()
        {
            base.HandlePause();
            isSurfaceReady = false;
        }

        protected override void HandleResume()
        {
            base.HandleResume();
            isSurfaceReady = true;
        }

        #region Captured mouse

        /*
         * Torii: passes the events of a captured mouse (SDL's relative mouse mode, see View.RequestPointerCapture) on to SDL.
         *
         * SDL only takes hover moves and scrolls from them, but a captured mouse moves with ACTION_MOVE (buttons held or not) and clicks with
         * ACTION_BUTTON_PRESS and ACTION_BUTTON_RELEASE, so everything but its wheel was lost. Meta Quest exposes mice only as relative devices,
         * which reach an immersive app this way alone.
         *
         * Android hands captured events to the focused view, which while text is input is SDL's hidden text field rather than this surface,
         * so whichever view of the window takes focus passes them here too.
         */

        [SupportedOSPlatform("android26.0")]
        public override bool OnCapturedPointerEvent(MotionEvent? e) => handleCapturedPointerEvent(e);

        [SupportedOSPlatform("android26.0")]
        bool View.IOnCapturedPointerListener.OnCapturedPointer(View? view, MotionEvent? e) => handleCapturedPointerEvent(e);

        void ViewTreeObserver.IOnGlobalFocusChangeListener.OnGlobalFocusChanged(View? oldFocus, View? newFocus)
        {
            if (OperatingSystem.IsAndroidVersionAtLeast(26) && newFocus != null && newFocus != this)
                newFocus.SetOnCapturedPointerListener(this);
        }

        [SupportedOSPlatform("android26.0")]
        private static bool handleCapturedPointerEvent(MotionEvent? e)
        {
            if (e == null)
                return false;

            switch (e.ActionMasked)
            {
                case MotionEventActions.Move:
                case MotionEventActions.HoverMove:
                    // The coordinates of a captured event are the movement since the last one.
                    SDLActivity.OnNativeMouse(0, (int)MotionEventActions.Move, e.GetX(0), e.GetY(0), true);
                    return true;

                case MotionEventActions.ButtonPress:
                case MotionEventActions.ButtonRelease:
                    // SDL tells which button changed from the new button state, and takes presses and releases as down and up.
                    var action = e.ActionMasked == MotionEventActions.ButtonPress ? MotionEventActions.Down : MotionEventActions.Up;
                    SDLActivity.OnNativeMouse((int)e.ButtonState, (int)action, 0, 0, true);
                    return true;

                case MotionEventActions.Down:
                case MotionEventActions.Up:
                    // Followed by the button press or release, which is what's handled.
                    return true;

                case MotionEventActions.Scroll:
                    SDLActivity.OnNativeMouse(0, (int)MotionEventActions.Scroll, e.GetAxisValue(Axis.Hscroll, 0), e.GetAxisValue(Axis.Vscroll, 0), false);
                    return true;

                default:
                    return false;
            }
        }

        #endregion

        public override WindowInsets? OnApplyWindowInsets(View? view, WindowInsets? insets)
        {
            updateSafeArea(insets);
            return base.OnApplyWindowInsets(view, insets);
        }

        /// <summary>
        /// Updates the <see cref="IWindow.SafeAreaPadding"/>, taking into account screen insets that may be obstructing this <see cref="AndroidGameSurface"/>.
        /// </summary>
        private void updateSafeArea(WindowInsets? windowInsets)
        {
            var metrics = WindowMetricsCalculator.Companion.OrCreate.ComputeCurrentWindowMetrics(activity);
            var windowArea = metrics.Bounds.ToRectangleI();
            var usableWindowArea = windowArea;

            if (OperatingSystem.IsAndroidVersionAtLeast(28))
            {
                var cutout = windowInsets?.DisplayCutout;

                if (cutout != null)
                    usableWindowArea = usableWindowArea.Shrink(cutout.SafeInsetLeft, cutout.SafeInsetRight, cutout.SafeInsetTop, cutout.SafeInsetBottom);
            }

            if (OperatingSystem.IsAndroidVersionAtLeast(31) && windowInsets != null)
            {
                var topLeftCorner = windowInsets.GetRoundedCorner((int)RoundedCornerPosition.TopLeft);
                var topRightCorner = windowInsets.GetRoundedCorner((int)RoundedCornerPosition.TopRight);
                var bottomLeftCorner = windowInsets.GetRoundedCorner((int)RoundedCornerPosition.BottomLeft);
                var bottomRightCorner = windowInsets.GetRoundedCorner((int)RoundedCornerPosition.BottomRight);

                int cornerInsetLeft = Math.Max(topLeftCorner?.Radius ?? 0, bottomLeftCorner?.Radius ?? 0);
                int cornerInsetRight = Math.Max(topRightCorner?.Radius ?? 0, bottomRightCorner?.Radius ?? 0);
                int cornerInsetTop = Math.Max(topLeftCorner?.Radius ?? 0, topRightCorner?.Radius ?? 0);
                int cornerInsetBottom = Math.Max(bottomLeftCorner?.Radius ?? 0, bottomRightCorner?.Radius ?? 0);

                var radiusInsetArea = windowArea.Width >= windowArea.Height
                    ? windowArea.Shrink(cornerInsetLeft, cornerInsetRight, 0, 0)
                    : windowArea.Shrink(0, 0, cornerInsetTop, cornerInsetBottom);

                usableWindowArea = usableWindowArea.Intersect(radiusInsetArea);
            }

            if (OperatingSystem.IsAndroidVersionAtLeast(24) && activity.IsInMultiWindowMode && windowInsets != null)
            {
                // if we are in multi-window mode, the status bar is always visible (even if we request to hide it) and could be obstructing our view.
                // if multi-window mode is not active, we can assume the status bar is hidden so we shouldn't consider it for safe area calculations.
                var insetsCompat = WindowInsetsCompat.ToWindowInsetsCompat(windowInsets, this);
                int statusBarHeight = insetsCompat.GetInsets(WindowInsetsCompat.Type.StatusBars()).Top;
                usableWindowArea = usableWindowArea.Intersect(windowArea.Shrink(0, 0, statusBarHeight, 0));
            }

            SafeAreaPadding.Value = new MarginPadding
            {
                Left = usableWindowArea.Left - windowArea.Left,
                Top = usableWindowArea.Top - windowArea.Top,
                Right = windowArea.Right - usableWindowArea.Right,
                Bottom = windowArea.Bottom - usableWindowArea.Bottom,
            };
        }
    }
}
