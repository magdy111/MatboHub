using MatboHub.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MatboHub.Pages;

/// <summary>
/// An empty page, and nothing else. It exists so a capture can ask one question with one
/// navigation: if this page kills the process too, the frame and its transition are the cause
/// and the page that was being blamed is innocent.
/// </summary>
public sealed class ProbePage : Page
{
    public ProbePage()
    {
        CaptureMode.Note("probe A: the empty page was constructed");
        Content = new TextBlock { Text = "probe" };
        CaptureMode.Note("probe A: the empty page has content");
    }
}
