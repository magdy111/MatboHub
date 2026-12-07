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
    private static bool? _setting;

    /// <summary>The Settings switch for the Hub's animation. Read once, re-read after a save.</summary>
    public static void Refresh() => _setting = null;

    public static bool SettingOn => _setting ??= SettingsStore.Load().HubAnimation;

    /// <summary>Windows' own reduced-motion setting and the Settings switch. Both must allow it.</summary>
    public static bool Enabled => SystemEnabled && SettingOn;

    /// <summary>Whether Windows itself allows animation. Public so the app can say who turned
    /// motion off instead of leaving a switch that looks on and does nothing.</summary>
    public static bool WindowsAllows => SystemEnabled;

    private static bool SystemEnabled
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
    // The pace is the slow one on purpose: at a tenth of a second the movement read as instant
    // to the person watching it, so every move here is long enough to be seen happening.
    public const int Fast = 350;    // the lift under the pointer, and the card's own glow
    public const int Normal = 470;  // a page arriving, forward or back
    public const int Slow = 500;    // a list or a grid landing, one line after another
    public const int Press = 160;   // the give under a finger, the one short move left
    public const int Stagger = 110; // the gap between one reveal and the next

    /// <summary>Every tween in the Hub eases out with this, and nothing uses another curve.</summary>
    public static CubicEase Ease() => new() { EasingMode = EasingMode.EaseOut };

    /// <summary>Hover lift and press on anything clickable. Returns the element for chaining.</summary>
    public static T Lift<T>(T element, double scale = 1.012, double rise = 2, int ms = Fast, bool above = false) where T : FrameworkElement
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

            // A magnified card is drawn over its neighbours while the pointer is on it, so the
            // growth never slides under the card beside it.
            element.PointerEntered += (_, _) =>
            {
                if (above) Microsoft.UI.Xaml.Controls.Canvas.SetZIndex(element, 10);
                Animate(visual, scale, -rise, ms);
            };
            element.PointerExited += (_, _) =>
            {
                Animate(visual, 1, 0, ms);
                if (above) Microsoft.UI.Xaml.Controls.Canvas.SetZIndex(element, 0);
            };
            element.PointerCaptureLost += (_, _) => Animate(visual, 1, 0, ms);
            element.PointerPressed += (_, _) => Animate(visual, scale - 0.02, 0, Press);
            element.PointerReleased += (_, _) => Animate(visual, scale, -rise, ms);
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
                new System.Numerics.Vector2(0.22f, 1f), new System.Numerics.Vector2(0.36f, 1f));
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

    private static Microsoft.UI.Composition.CubicBezierEasingFunction ClipEase(Microsoft.UI.Composition.Compositor c) =>
        c.CreateCubicBezierEasingFunction(new System.Numerics.Vector2(0.22f, 1f), new System.Numerics.Vector2(0.36f, 1f));

    /// <summary>
    /// The clip's entrance: a soft fade up from a small offset and a hair under full size, all on
    /// the compositor so the UI thread is not woken per frame. The element is put back in place by
    /// a timer whatever the animation does, so it can never stay invisible.
    /// </summary>
    private static void Enter(FrameworkElement element, float dx, float dy, float from, int ms, int delay)
    {
        try
        {
            ElementCompositionPreview.SetIsTranslationEnabled(element, true);
            var v = ElementCompositionPreview.GetElementVisual(element);
            var c = v.Compositor;
            var ease = ClipEase(c);
            if (element.ActualWidth < 1) from = 1f;
            v.CenterPoint = new System.Numerics.Vector3((float)element.ActualWidth / 2, (float)element.ActualHeight / 2, 0);
            v.Opacity = 0;
            v.Properties.InsertVector3("Translation", new System.Numerics.Vector3(dx, dy, 0));
            v.Scale = new System.Numerics.Vector3(from, from, 1);

            var length = TimeSpan.FromMilliseconds(ms);
            var wait = TimeSpan.FromMilliseconds(delay);

            var fade = c.CreateScalarKeyFrameAnimation();
            fade.InsertKeyFrame(1f, 1f, ease);
            fade.Duration = length; fade.DelayTime = wait;
            v.StartAnimation("Opacity", fade);

            var move = c.CreateVector3KeyFrameAnimation();
            move.InsertKeyFrame(1f, System.Numerics.Vector3.Zero, ease);
            move.Duration = length; move.DelayTime = wait;
            v.StartAnimation("Translation", move);

            var grow = c.CreateVector3KeyFrameAnimation();
            grow.InsertKeyFrame(1f, new System.Numerics.Vector3(1, 1, 1), ease);
            grow.Duration = length; grow.DelayTime = wait;
            v.StartAnimation("Scale", grow);

            SettleVisual(element, v, ms + delay + 120);
        }
        catch (Exception ex)
        {
            element.Opacity = 1;
            Log.Warn($"Motion: entrance failed ({ex.Message})");
        }
    }

    private static void SettleVisual(FrameworkElement element, Microsoft.UI.Composition.Visual v, int milliseconds)
    {
        try
        {
            var queue = element.DispatcherQueue;
            if (queue is null) return;
            var timer = queue.CreateTimer();
            timer.Interval = TimeSpan.FromMilliseconds(milliseconds);
            timer.IsRepeating = false;
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                v.Opacity = 1;
                v.Properties.InsertVector3("Translation", System.Numerics.Vector3.Zero);
                v.Scale = new System.Numerics.Vector3(1, 1, 1);
            };
            timer.Start();
        }
        catch (Exception ex)
        {
            Log.Warn($"Motion: the settle could not be scheduled ({ex.Message})");
        }
    }

    /// <summary>
    /// The 1.5 second intro played when an app is opened: the app's mark and name come up over a
    /// dim layer, hold, and fade away over the page, which is already usable underneath. The layer
    /// never takes a click.
    /// </summary>
    public static void AppIntro(FrameworkElement layer, FrameworkElement mark)
    {
        if (!Enabled) return;

        try
        {
            var lv = ElementCompositionPreview.GetElementVisual(layer);
            var mv = ElementCompositionPreview.GetElementVisual(mark);
            var c = lv.Compositor;
            var ease = ClipEase(c);

            mv.CenterPoint = new System.Numerics.Vector3((float)mark.ActualWidth / 2, (float)mark.ActualHeight / 2, 0);

            var fade = c.CreateScalarKeyFrameAnimation();
            fade.InsertKeyFrame(0f, 0f);
            fade.InsertKeyFrame(0.18f, 1f, ease);
            fade.InsertKeyFrame(0.62f, 1f);
            fade.InsertKeyFrame(1f, 0f, ease);
            fade.Duration = TimeSpan.FromMilliseconds(1500);
            lv.StartAnimation("Opacity", fade);

            var grow = c.CreateVector3KeyFrameAnimation();
            grow.InsertKeyFrame(0f, new System.Numerics.Vector3(0.86f, 0.86f, 1));
            grow.InsertKeyFrame(0.45f, new System.Numerics.Vector3(1, 1, 1), ease);
            grow.InsertKeyFrame(1f, new System.Numerics.Vector3(1.04f, 1.04f, 1), ease);
            grow.Duration = TimeSpan.FromMilliseconds(1500);
            mv.StartAnimation("Scale", grow);

            var queue = layer.DispatcherQueue;
            var timer = queue?.CreateTimer();
            if (timer is not null)
            {
                timer.Interval = TimeSpan.FromMilliseconds(1650);
                timer.IsRepeating = false;
                timer.Tick += (_, _) => { timer.Stop(); lv.Opacity = 0; mv.Scale = new System.Numerics.Vector3(1, 1, 1); };
                timer.Start();
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Motion: the app intro did not run ({ex.Message})");
        }
    }

    /// <summary>
    /// The same intro without any movement: the mark and the name are put up and taken away.
    /// Used when Windows asks for no animation but the Hub's own switch is on, so opening an app
    /// still says which app it is instead of the Hub going silent on a machine that has Windows'
    /// animation effects turned off.
    /// </summary>
    public static void AppIntroStill(FrameworkElement layer)
    {
        try
        {
            layer.Opacity = 1;
            var timer = layer.DispatcherQueue?.CreateTimer();
            if (timer is null) return;
            timer.Interval = TimeSpan.FromMilliseconds(900);
            timer.IsRepeating = false;
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                layer.Opacity = 0;
            };
            timer.Start();
        }
        catch (Exception ex)
        {
            Log.Warn($"Motion: the still intro did not run ({ex.Message})");
        }
    }

    /// <summary>A soft fade and rise, staggered down a list so it reads as one movement.</summary>
    public static void Reveal(FrameworkElement element, int index = 0)
    {
        if (!Enabled) return;
        Enter(element, 0, 14, 0.985f, Slow, Math.Min(index, 10) * Stagger);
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
                // The bar follows the bytes rather than the page: a page-sized duration here
                // would leave it trailing the number beside it.
                Duration = new Duration(TimeSpan.FromMilliseconds(Press)),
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
    /// Nothing in the Hub snaps into a new geometry. This gives an element's offset, its size and
    /// its scale the compositor's own interpolation, so when a window is resized, a row reflows or
    /// a card changes place, the element travels from where it was to where it now is instead of
    /// appearing there. The final value is the one layout already worked out; the animation only
    /// covers the distance.
    /// </summary>
    public static void Glide(FrameworkElement element)
    {
        if (!Enabled) return;

        try
        {
            var visual = ElementCompositionPreview.GetElementVisual(element);
            var compositor = visual.Compositor;
            if (visual.ImplicitAnimations is not null) return;

            var ease = ClipEase(compositor);
            var length = TimeSpan.FromMilliseconds(Normal);
            var implicitAnimations = compositor.CreateImplicitAnimationCollection();

            var offset = compositor.CreateVector3KeyFrameAnimation();
            offset.InsertExpressionKeyFrame(1f, "this.FinalValue", ease);
            offset.Duration = length;
            offset.Target = "Offset";
            implicitAnimations["Offset"] = offset;

            var size = compositor.CreateVector2KeyFrameAnimation();
            size.InsertExpressionKeyFrame(1f, "this.FinalValue", ease);
            size.Duration = length;
            size.Target = "Size";
            implicitAnimations["Size"] = size;

            var scale = compositor.CreateVector3KeyFrameAnimation();
            scale.InsertExpressionKeyFrame(1f, "this.FinalValue", ease);
            scale.Duration = length;
            scale.Target = "Scale";
            implicitAnimations["Scale"] = scale;

            visual.ImplicitAnimations = implicitAnimations;
        }
        catch (Exception ex)
        {
            Log.Warn($"Motion: the glide could not be attached ({ex.Message})");
        }
    }

    /// <summary>
    /// The card leaves its place and becomes the page: the card's own tile is handed to the frame
    /// as the thing that travels, and the page it opens picks it up on its hero. One continuous
    /// move, so the square visibly becomes the rectangle instead of one being cut for the other.
    /// </summary>
    public static void MorphToPage(FrameworkElement source, string key = "card-to-page")
    {
        if (!Enabled) return;

        try
        {
            _morphPending = true;
            var service = ConnectedAnimationService.GetForCurrentView();
            service.DefaultDuration = TimeSpan.FromMilliseconds(Normal);
            var animation = service.PrepareToAnimate(key, source);
            if (animation is not null) animation.Configuration = new BasicConnectedAnimationConfiguration();
        }
        catch (Exception ex)
        {
            Log.Warn($"Motion: the card could not be handed to the page ({ex.Message})");
        }
    }

    /// <summary>The page takes the card that was handed over and lands it on its own hero.</summary>
    public static void MorphInto(FrameworkElement target, string key = "card-to-page")
    {
        if (!Enabled) return;

        try
        {
            ConnectedAnimationService.GetForCurrentView().GetAnimation(key)?.TryStart(target);
        }
        catch (Exception ex)
        {
            Log.Warn($"Motion: the page could not take the card ({ex.Message})");
        }
    }

    /// <summary>
    /// The one page transition in the Hub, in the reference's style: the page arrives as a heavy
    /// blurred ghost in the centre, growing from about a quarter of its size to nearly full while
    /// the blur goes from about eighteen pixels to nothing, and the sharp page is underneath it
    /// as it goes. Forward and back keep their direction in the ghost's own small drift.
    ///
    /// A card that is being morphed into the page has already been handed over, so the page it
    /// lands on only fades in behind it rather than arriving as a second ghost on top.
    /// </summary>
    public static void PageIn(FrameworkElement element, bool forward)
    {
        if (!Enabled)
        {
            element.Opacity = 1;
            return;
        }

        var arrivingFromCard = _morphPending;
        _morphPending = false;

        if (arrivingFromCard)
        {
            Enter(element, 0, 0, 0.99f, Normal, 0);
            return;
        }

        if (Ghost(element, forward)) return;

        // No ghost possible on this element: the same arrival without the blur, so the page still
        // moves rather than being cut into place.
        Enter(element, forward ? 36 : -36, 0, 0.99f, Normal, 0);
    }

    /// <summary>A card has been handed to the frame and the page it opens will take it.</summary>
    private static bool _morphPending;
    /// <summary>
    /// The ghost itself: the page is captured into a surface on its first layout - a page is
    /// handed to the frame before it has been measured, so there is no picture to blur until
    /// then - and the surface is drawn through a blur that closes as the ghost grows, with the
    /// sharp page underneath it when it goes. Every path out of here leaves the page visible.
    /// </summary>
    private static bool Ghost(FrameworkElement element, bool forward)
    {
        try
        {
            if (VisualTreeHelper.GetParent(element) is not FrameworkElement host) return false;

            var root = ElementCompositionPreview.GetElementVisual(element);
            root.Opacity = 0;

            var started = false;
            var done = false;

            void Finish()
            {
                if (done) return;
                done = true;

                try
                {
                    ElementCompositionPreview.SetElementChildVisual(host, null);
                    root.Opacity = 1;
                }
                catch (Exception ex)
                {
                    Log.Warn($"Motion: the ghost could not be cleared ({ex.Message})");
                }
            }

            // Whatever the animation does, the page is visible again a moment later.
            var guard = element.DispatcherQueue?.CreateTimer();
            if (guard is not null)
            {
                guard.Interval = TimeSpan.FromMilliseconds(Normal + 700);
                guard.IsRepeating = false;
                guard.Tick += (_, _) => { guard.Stop(); Finish(); };
                guard.Start();
            }

            void OnLayout(object? sender, object e)
            {
                if (started) return;
                started = true;
                element.LayoutUpdated -= OnLayout;

                try
                {
                    var width = host.ActualWidth > 2 ? host.ActualWidth : element.ActualWidth;
                    var height = host.ActualHeight > 2 ? host.ActualHeight : element.ActualHeight;
                    if (width < 2 || height < 2)
                    {
                        Finish();
                        return;
                    }

                    var compositor = root.Compositor;
                    var size = new System.Numerics.Vector2((float)width, (float)height);

                    var surface = compositor.CreateVisualSurface();
                    surface.SourceVisual = root;
                    surface.SourceSize = size;

                    var snapshot = compositor.CreateSurfaceBrush(surface);
                    snapshot.Stretch = Microsoft.UI.Composition.CompositionStretch.Fill;

                    var blur = new Microsoft.Graphics.Canvas.Effects.GaussianBlurEffect
                    {
                        Name = "Blur",
                        BlurAmount = 18f,
                        BorderMode = Microsoft.Graphics.Canvas.Effects.EffectBorderMode.Hard,
                        Optimization = Microsoft.Graphics.Canvas.Effects.EffectOptimization.Speed,
                        Source = new Microsoft.UI.Composition.CompositionEffectSourceParameter("source")
                    };

                    var factory = compositor.CreateEffectFactory(blur, new[] { "Blur.BlurAmount" });
                    var brush = factory.CreateBrush();
                    brush.SetSourceParameter("source", snapshot);

                    var ghost = compositor.CreateSpriteVisual();
                    ghost.Brush = brush;
                    ghost.Size = size;
                    ghost.CenterPoint = new System.Numerics.Vector3(size.X / 2, size.Y / 2, 0);
                    ghost.Scale = new System.Numerics.Vector3(0.28f, 0.28f, 1f);
                    ghost.Offset = new System.Numerics.Vector3(forward ? 18f : -18f, 0, 0);
                    ghost.Opacity = 0.92f;

                    ElementCompositionPreview.SetElementChildVisual(host, ghost);

                    var ease = ClipEase(compositor);
                    var length = TimeSpan.FromMilliseconds(Normal);

                    var grow = compositor.CreateVector3KeyFrameAnimation();
                    grow.InsertKeyFrame(0f, new System.Numerics.Vector3(0.28f, 0.28f, 1f));
                    grow.InsertKeyFrame(0.78f, new System.Numerics.Vector3(0.9f, 0.9f, 1f), ease);
                    grow.InsertKeyFrame(1f, new System.Numerics.Vector3(0.93f, 0.93f, 1f), ease);
                    grow.Duration = length;
                    ghost.StartAnimation("Scale", grow);

                    var drift = compositor.CreateVector3KeyFrameAnimation();
                    drift.InsertKeyFrame(1f, System.Numerics.Vector3.Zero, ease);
                    drift.Duration = length;
                    ghost.StartAnimation("Offset", drift);

                    var soften = compositor.CreateScalarKeyFrameAnimation();
                    soften.InsertKeyFrame(0f, 18f);
                    soften.InsertKeyFrame(1f, 0f, ease);
                    soften.Duration = length;
                    brush.StartAnimation("Blur.BlurAmount", soften);

                    var fade = compositor.CreateScalarKeyFrameAnimation();
                    fade.InsertKeyFrame(0.72f, 0.92f);
                    fade.InsertKeyFrame(1f, 0f);
                    fade.Duration = length;
                    ghost.StartAnimation("Opacity", fade);

                    var timer = element.DispatcherQueue?.CreateTimer();
                    if (timer is null)
                    {
                        Finish();
                        return;
                    }

                    timer.Interval = length + TimeSpan.FromMilliseconds(120);
                    timer.IsRepeating = false;
                    timer.Tick += (_, _) => { timer.Stop(); Finish(); };
                    timer.Start();
                }
                catch (Exception ex)
                {
                    Log.Warn($"Motion: the ghost could not run ({ex.Message})");
                    Finish();
                }
            }

            element.LayoutUpdated += OnLayout;
            return true;
        }
        catch (Exception ex)
        {
            Log.Warn($"Motion: the ghost could not be prepared ({ex.Message})");
            try { element.Opacity = 1; } catch { }
            return false;
        }
    }
}
