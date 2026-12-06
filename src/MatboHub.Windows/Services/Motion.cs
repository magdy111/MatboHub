using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;

namespace MatboHub.Services;

/// <summary>
/// The Hub's motion, short and light: a small lift under the pointer, a press that gives,
/// a reveal when a list or a grid lands, and a slide when a panel swaps its contents.
/// Everything here is off when Windows says animations are off, and nothing waits on it:
/// the click does its work first, the movement follows.
/// </summary>
public static class Motion
{
    private static bool? _enabled;

    /// <summary>Windows' own reduced-motion setting. Read once.</summary>
    public static bool Enabled
    {
        get
        {
            if (_enabled is { } known) return known;
            try
            {
                var settings = new Windows.UI.ViewManagement.UISettings();
                _enabled = settings.AnimationsEnabled;
            }
            catch (Exception ex)
            {
                Log.Warn($"Motion: could not read the system animation setting ({ex.Message})");
                _enabled = true;
            }

            return _enabled.Value;
        }
    }

    // One set of timings for the whole Hub: the same numbers the lift, the reveals, the
    // carousel and the progress bar all use, so nothing feels like it came from another app.
    public const int Fast = 110;
    public const int Normal = 150;
    public const int Slow = 260;

    /// <summary>Every tween in the Hub eases out with this, and nothing uses another curve.</summary>
    public static CubicEase Ease() => new() { EasingMode = EasingMode.EaseOut };

    /// <summary>Hover lift and press on anything clickable. Returns the element for chaining.</summary>
    public static T Lift<T>(T element, double scale = 1.012, double rise = 2) where T : FrameworkElement
    {
        if (!Enabled) return element;

        try
        {
            // The lift runs on the compositor, not the UI thread. A Storyboard over
            // ScaleTransform and TranslateTransform is a dependent animation: it re-renders the
            // element on the UI thread every frame, and every card on the page pays that while
            // the pointer moves. The visual's Scale and Translation are animated by the
            // compositor instead, so the UI thread is not woken at all. It is the same pattern
            // the hero carousel already uses through OpacityTransition and TranslationTransition.
            ElementCompositionPreview.SetIsTranslationEnabled(element, true);

            var visual = ElementCompositionPreview.GetElementVisual(element);

            // Scale grows from the middle. The size is not known until the element is laid out,
            // so the centre is set when the size arrives rather than read as zero here - a
            // zero centre point grows the card out of its top-left corner.
            element.SizeChanged += (_, e) =>
            {
                try
                {
                    visual.CenterPoint = new System.Numerics.Vector3(
                        (float)e.NewSize.Width / 2, (float)e.NewSize.Height / 2, 0);
                }
                catch (Exception ex)
                {
                    Log.Warn($"Motion: the scale centre could not be set ({ex.Message})");
                }
            };

            element.PointerEntered += (_, _) => Animate(visual, scale, -rise, Fast);
            element.PointerExited += (_, _) => Animate(visual, 1, 0, Fast);
            element.PointerCaptureLost += (_, _) => Animate(visual, 1, 0, Fast);
            element.PointerPressed += (_, _) => Animate(visual, scale - 0.02, 0, 80);
            element.PointerReleased += (_, _) => Animate(visual, scale, -rise, Fast);
        }
        catch (Exception ex)
        {
            Log.Warn($"Motion: lift could not be attached ({ex.Message})");
        }

        return element;
    }

    /// <summary>
    /// One lift or one return, on the compositor. The curve matches <see cref="Ease"/> so the
    /// lift and the rest of the Hub still move the same way.
    /// </summary>
    private static void Animate(Microsoft.UI.Composition.Visual visual, double scale, double rise, int ms)
    {
        if (!Enabled) return;

        try
        {
            var compositor = visual.Compositor;
            var ease = compositor.CreateCubicBezierEasingFunction(
                new System.Numerics.Vector2(0.1f, 0.9f), new System.Numerics.Vector2(0.2f, 1f));
            var length = TimeSpan.FromMilliseconds(ms);

            var grow = compositor.CreateVector3KeyFrameAnimation();
            grow.InsertKeyFrame(1f, new System.Numerics.Vector3((float)scale, (float)scale, 1f), ease);
            grow.Duration = length;
            visual.StartAnimation("Scale", grow);

            var move = compositor.CreateVector3KeyFrameAnimation();
            move.InsertKeyFrame(1f, new System.Numerics.Vector3(0f, (float)rise, 0f), ease);
            move.Duration = length;
            visual.StartAnimation("Translation", move);
        }
        catch (Exception ex)
        {
            Log.Warn($"Motion: animation failed ({ex.Message})");
        }
    }

    /// <summary>
    /// Puts an element back to visible and in place after its animation should have finished.
    /// Cheap, silent, and the reason a page cannot come up blank when the animation does not run.
    /// </summary>
    private static void Settle(FrameworkElement element, TranslateTransform move, int milliseconds)
    {
        try
        {
            var queue = element.DispatcherQueue;
            if (queue is null) return;

            var timer = queue.CreateTimer();
            timer.Interval = TimeSpan.FromMilliseconds(milliseconds + 120);
            timer.IsRepeating = false;
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                element.Opacity = 1;
                move.X = 0;
                move.Y = 0;
            };
            timer.Start();
        }
        catch (Exception ex)
        {
            Log.Warn($"Motion: the settle could not be scheduled ({ex.Message})");
        }
    }

    private static DoubleAnimation Tween(DependencyObject target, string property, double to, int ms)
    {
        var animation = new DoubleAnimation
        {
            To = to,
            Duration = new Duration(TimeSpan.FromMilliseconds(ms)),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            EnableDependentAnimation = true
        };
        Storyboard.SetTarget(animation, target);
        Storyboard.SetTargetProperty(animation, property);
        return animation;
    }

    /// <summary>A short fade and rise, staggered down a list so it reads as one movement.</summary>
    public static void Reveal(FrameworkElement element, int index = 0)
    {
        if (!Enabled) return;

        try
        {
            var move = new TranslateTransform { Y = 10 };
            element.RenderTransform = move;
            element.Opacity = 0;

            // The element starts hidden, so something has to put it back even if the animation
            // never runs. On a session where the composition does not tick - a locked screen, a
            // build machine - the storyboard is created and never advances, and without this the
            // page comes up with its headings and card names missing.
            Settle(element, move, Normal + Math.Min(index, 10) * 24);

            var story = new Storyboard();
            var fade = new DoubleAnimation
            {
                To = 1,
                Duration = new Duration(TimeSpan.FromMilliseconds(Normal)),
                BeginTime = TimeSpan.FromMilliseconds(Math.Min(index, 10) * 24),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            Storyboard.SetTarget(fade, element);
            Storyboard.SetTargetProperty(fade, "Opacity");

            var slide = new DoubleAnimation
            {
                To = 0,
                Duration = new Duration(TimeSpan.FromMilliseconds(Normal)),
                BeginTime = TimeSpan.FromMilliseconds(Math.Min(index, 10) * 24),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                EnableDependentAnimation = true
            };
            Storyboard.SetTarget(slide, move);
            Storyboard.SetTargetProperty(slide, "Y");

            story.Children.Add(fade);
            story.Children.Add(slide);
            story.Begin();
        }
        catch (Exception ex)
        {
            element.Opacity = 1;
            Log.Warn($"Motion: reveal failed ({ex.Message})");
        }
    }

    /// <summary>
    /// A download bar that follows the bytes instead of jumping between them. The value is a
    /// layout property, so the animation is a dependent one and the bar still ends where the
    /// download actually is if the animation is dropped.
    /// </summary>
    public static void Progress(ProgressBar bar, double to)
    {
        if (!Enabled || Math.Abs(bar.Value - to) < 0.5)
        {
            bar.Value = to;
            return;
        }

        try
        {
            var story = new Storyboard();
            var move = new DoubleAnimation
            {
                To = to,
                Duration = new Duration(TimeSpan.FromMilliseconds(Normal)),
                EasingFunction = Ease(),
                EnableDependentAnimation = true
            };
            Storyboard.SetTarget(move, bar);
            Storyboard.SetTargetProperty(move, "Value");
            story.Children.Add(move);
            story.Begin();
        }
        catch (Exception ex)
        {
            bar.Value = to;
            Log.Warn($"Motion: the progress bar did not animate ({ex.Message})");
        }
    }

    /// <summary>Something that has just become true lands with the same short fade and rise.</summary>
    public static void Landed(FrameworkElement element) => Reveal(element);

    /// <summary>A short fade to a value, used by the card's own states. Silent when motion is off.</summary>
    public static void Fade(FrameworkElement element, double to, int ms)
    {
        if (!Enabled)
        {
            element.Opacity = to;
            return;
        }

        try
        {
            var story = new Storyboard();
            var fade = new DoubleAnimation
            {
                To = to,
                Duration = new Duration(TimeSpan.FromMilliseconds(ms)),
                EasingFunction = Ease()
            };
            Storyboard.SetTarget(fade, element);
            Storyboard.SetTargetProperty(fade, "Opacity");
            story.Children.Add(fade);
            story.Begin();
        }
        catch (Exception ex)
        {
            element.Opacity = to;
            Log.Warn($"Motion: fade failed ({ex.Message})");
        }
    }

    /// <summary>
    /// The one page transition in the Hub: a short directional slide with a fade, so a page
    /// arrives from the side he is going towards - forward from the right, back from the left -
    /// instead of the page appearing as a cut. Only the content region moves, never the window,
    /// and the system's reduced-motion setting stops it the way he asked.
    /// </summary>
    public static void PageIn(FrameworkElement element, bool forward)
    {
        if (!Enabled)
        {
            element.Opacity = 1;
            return;
        }

        const int ms = 170;
        try
        {
            var move = new TranslateTransform { X = forward ? 32 : -32, Y = 0 };
            element.RenderTransform = move;
            element.Opacity = 0;

            // A page that never finishes its slide must not stay invisible: the settle puts it
            // back in place and fully opaque whatever happens to the storyboard.
            Settle(element, move, ms);

            var story = new Storyboard();
            var fade = new DoubleAnimation
            {
                To = 1,
                Duration = new Duration(TimeSpan.FromMilliseconds(ms)),
                EasingFunction = Ease()
            };
            Storyboard.SetTarget(fade, element);
            Storyboard.SetTargetProperty(fade, "Opacity");

            var slide = Tween(move, "X", 0, ms);

            story.Children.Add(fade);
            story.Children.Add(slide);
            story.Begin();
        }
        catch (Exception ex)
        {
            element.Opacity = 1;
            Log.Warn($"Motion: page transition failed ({ex.Message})");
        }
    }

    /// <summary>The panel on the right slides its contents in when the scene changes.</summary>
    public static void SwapIn(FrameworkElement element, bool fromRight = false)
    {
        if (!Enabled)
        {
            element.Opacity = 1;
            return;
        }

        try
        {
            var move = new TranslateTransform { X = fromRight ? 14 : 0, Y = fromRight ? 0 : 8 };
            element.RenderTransform = move;
            element.Opacity = 0;

            // Same rule as the reveal: a page that never finishes its slide must not stay invisible.
            Settle(element, move, Normal);

            var story = new Storyboard();
            var fade = new DoubleAnimation
            {
                To = 1,
                Duration = new Duration(TimeSpan.FromMilliseconds(Normal)),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            Storyboard.SetTarget(fade, element);
            Storyboard.SetTargetProperty(fade, "Opacity");

            var slide = new DoubleAnimation
            {
                To = 0,
                Duration = new Duration(TimeSpan.FromMilliseconds(Normal)),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                EnableDependentAnimation = true
            };
            Storyboard.SetTarget(slide, move);
            Storyboard.SetTargetProperty(slide, fromRight ? "X" : "Y");

            story.Children.Add(fade);
            story.Children.Add(slide);
            story.Begin();
        }
        catch (Exception ex)
        {
            element.Opacity = 1;
            Log.Warn($"Motion: swap failed ({ex.Message})");
        }
    }
}
