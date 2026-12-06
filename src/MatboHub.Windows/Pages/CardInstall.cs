using System;
using Matbo.Design;
using MatboHub.Models;
using MatboHub.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace MatboHub.Pages;

/// <summary>
/// The progress strip a card or a tile wears while its app is coming down. It shows the same
/// things the Updates page shows - the step, a bar on a visible track, the bytes, the speed and
/// the time left, and Cancel - because a person who pressed Install on a card should not have
/// to go and find the page to see how it is going.
/// </summary>
internal sealed class CardInstall
{
    private readonly AppRow _row;
    private readonly StackPanel _root;
    private readonly TextBlock _title;
    private readonly TextBlock _line;
    private readonly Grid _track;
    private readonly Border _fill;
    private readonly Button _cancel;

    private bool _watching;

    public CardInstall(AppRow row)
    {
        _row = row;

        _title = new TextBlock
        {
            FontSize = Tokens.TypeBodySize,
            FontWeight = Tokens.TypeBodyWeight,
            TextWrapping = TextWrapping.Wrap
        };

        _line = new TextBlock
        {
            FontSize = Tokens.TypeCaptionSize,
            Opacity = 0.72,
            TextWrapping = TextWrapping.Wrap
        };

        _fill = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            CornerRadius = new CornerRadius(2),
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0x4C, 0xC2, 0xFF))
        };

        _track = new Grid
        {
            Height = 4,
            CornerRadius = new CornerRadius(2),
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0x3A, 0x3A, 0x3A)),
            Margin = new Thickness(0, 4, 0, 0)
        };
        _track.Children.Add(_fill);
        _track.SizeChanged += (_, _) => Paint();

        _cancel = new Button
        {
            Content = Localization.T("transfer.cancel"),
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 4, 0, 0)
        };
        _cancel.Click += (_, args) =>
        {
            args.Handled = true;

            var state = TransferService.Current;
            if (state is null || !state.Cancellable || !TransferService.Cancel())
            {
                _line.Text = Localization.T("transfer.toolate");
                return;
            }

            _cancel.IsEnabled = false;
            _cancel.Content = Localization.T("transfer.cancelling");
            _line.Text = Localization.T("transfer.cancelling");
        };

        _root = new StackPanel
        {
            Spacing = 0,
            Margin = new Thickness(0, Tokens.SpaceM, 0, 0),
            Visibility = Visibility.Collapsed
        };
        _root.Children.Add(_title);
        _root.Children.Add(_track);
        _root.Children.Add(_line);
        _root.Children.Add(_cancel);

        _root.Unloaded += (_, _) => Stop();
    }

    public FrameworkElement Panel => _root;

    /// <summary>True when this card's app is the one in flight.</summary>
    public static bool IsComingDown(string appId) =>
        TransferService.Current is { Running: true } state &&
        string.Equals(state.AppId, appId, StringComparison.OrdinalIgnoreCase);

    public void Show()
    {
        _root.Visibility = Visibility.Visible;

        if (_watching) return;
        _watching = true;
        TransferService.Changed += OnChanged;
        Render();
    }

    public void Stop()
    {
        if (!_watching) return;
        _watching = false;
        TransferService.Changed -= OnChanged;
    }

    private void OnChanged()
    {
        // The transfer raises from its own thread; the card is drawn on the UI thread.
        _root.DispatcherQueue?.TryEnqueue(Render);
    }

    private void Render()
    {
        var state = TransferService.Current;
        if (state is null || !string.Equals(state.AppId, _row.Id, StringComparison.OrdinalIgnoreCase))
        {
            _root.Visibility = Visibility.Collapsed;
            Stop();
            return;
        }

        _root.Visibility = Visibility.Visible;
        _title.Text = TransferWords.Title(state);
        _line.Text = TransferWords.Line(state);

        _cancel.Visibility = state.Running && state.Cancellable ? Visibility.Visible : Visibility.Collapsed;
        _cancel.IsEnabled = !state.CancelRequested;

        Paint();

        // A finished transfer leaves its outcome on the card for a few seconds, then the card
        // goes back to its button - the outcome is not something to catch at a glance.
        if (!state.Running)
        {
            Stop();
            _root.DispatcherQueue?.TryEnqueue(async () =>
            {
                await System.Threading.Tasks.Task.Delay(5000);
                if (TransferService.Current is null || !TransferService.Current.Running)
                {
                    _root.Visibility = Visibility.Collapsed;
                    ShellState.RaiseChanged();
                }
            });
        }
    }

    private void Paint()
    {
        var width = _track.ActualWidth;
        if (width <= 0) return;

        var state = TransferService.Current;
        var fraction = state is null
            ? 0
            : state.Stage is TransferStage.Downloading or TransferStage.Cancelled
                ? state.Fraction
                : 1;
        _fill.Width = Math.Round(width * Math.Clamp(fraction, 0, 1));
    }
}
