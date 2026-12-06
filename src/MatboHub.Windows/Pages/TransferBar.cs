using System;
using System.Numerics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using MatboHub.Services;

namespace MatboHub.Pages;

/// <summary>
/// The download bar. The fill is a full-width strip whose Scale is moved on the compositor, so
/// a page change, a click anywhere else or a layout pass never makes it jump: nothing here is a
/// layout property. Value is 0 to 100. Indeterminate shows a slow breathing fill instead of a
/// number, for the steps that have no byte count.
/// </summary>
public sealed class TransferBar : Grid
{
    private readonly Border _fill;
    private readonly Microsoft.UI.Composition.Visual _visual;
    private double _value;
    private bool _indeterminate;

    public TransferBar()
    {
        Height = 4;
        CornerRadius = new CornerRadius(2);
        HorizontalAlignment = HorizontalAlignment.Stretch;
        Background = new SolidColorBrush(Color.FromArgb(0xFF, 0x3A, 0x3A, 0x3A));

        _fill = new Border
        {
            CornerRadius = new CornerRadius(2),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Background = new SolidColorBrush(Color.FromArgb(0xFF, 0x4C, 0xC2, 0xFF))
        };
        Children.Add(_fill);

        _visual = ElementCompositionPreview.GetElementVisual(_fill);
        _visual.Scale = new Vector3(0, 1, 1);
        SizeChanged += (_, _) => Anchor();
        Loaded += (_, _) => { Anchor(); Apply(false); };
    }

    public double Value
    {
        get => _value;
        set
        {
            _value = Math.Clamp(value, 0, 100);
            if (_indeterminate) return;
            Apply(true);
        }
    }

    public bool IsIndeterminate
    {
        get => _indeterminate;
        set
        {
            if (_indeterminate == value) return;
            _indeterminate = value;
            Apply(false);
        }
    }

    /// <summary>The fill grows from the start edge, which is the right in an Arabic layout.</summary>
    private void Anchor()
    {
        try
        {
            var w = (float)ActualWidth;
            _visual.CenterPoint = new Vector3(FlowDirection == FlowDirection.RightToLeft ? w : 0, 0, 0);
        }
        catch (Exception ex)
        {
            Log.Warn($"TransferBar: anchor failed ({ex.Message})");
        }
    }

    private void Apply(bool animate)
    {
        try
        {
            var c = _visual.Compositor;
            _visual.StopAnimation("Scale");
            _visual.StopAnimation("Opacity");

            if (_indeterminate)
            {
                _visual.Scale = new Vector3(0.3f, 1, 1);
                if (!Motion.Enabled)
                {
                    _visual.Opacity = 0.7f;
                    return;
                }

                var pulse = c.CreateScalarKeyFrameAnimation();
                pulse.InsertKeyFrame(0f, 0.35f);
                pulse.InsertKeyFrame(0.5f, 1f);
                pulse.InsertKeyFrame(1f, 0.35f);
                pulse.Duration = TimeSpan.FromMilliseconds(1400);
                pulse.IterationBehavior = Microsoft.UI.Composition.AnimationIterationBehavior.Forever;
                _visual.StartAnimation("Opacity", pulse);
                return;
            }

            _visual.Opacity = 1f;
            var to = new Vector3((float)(_value / 100d), 1, 1);
            if (!animate || !Motion.Enabled)
            {
                _visual.Scale = to;
                return;
            }

            var grow = c.CreateVector3KeyFrameAnimation();
            grow.InsertKeyFrame(1f, to, c.CreateCubicBezierEasingFunction(new Vector2(0.22f, 1f), new Vector2(0.36f, 1f)));
            grow.Duration = TimeSpan.FromMilliseconds(Motion.Normal);
            _visual.StartAnimation("Scale", grow);
        }
        catch (Exception ex)
        {
            Log.Warn($"TransferBar: update failed ({ex.Message})");
        }
    }
}
