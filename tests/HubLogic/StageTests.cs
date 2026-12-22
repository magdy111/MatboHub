using MatboHub.Services;

namespace HubLogic;

// The hang watch: a step is named while it runs, and a step that takes too long is written down
// once. A step that is a wait is never called a hang.
public static class StageTests
{
    public static void All()
    {
        T.Run("a finished step is not current any more", () =>
        {
            Stage.Begin("test.one");
            T.True(Stage.Current(out var name, out _, out _, out _), "running");
            T.Eq("test.one", name, "name");
            Stage.End("test.one");
            T.True(!Stage.Current(out _, out _, out _, out _), "not running");
        });

        T.Run("ending a step that is not the current one changes nothing", () =>
        {
            Stage.Begin("test.two");
            Stage.End("test.other");
            T.True(Stage.Current(out var name, out _, out _, out _), "still running");
            T.Eq("test.two", name, "name");
            Stage.End("test.two");
        });

        T.Run("a step says whether it is a wait", () =>
        {
            Stage.Begin("download", wait: true);
            Stage.Current(out _, out _, out var wait, out _);
            T.True(wait, "a download is a wait");
            Stage.End("download");

            Stage.Begin("window", wait: false);
            Stage.Current(out _, out _, out wait, out _);
            T.True(!wait, "opening a window is not a wait");
            Stage.End("window");
        });

        T.Run("two seconds is the line between slow and hung", () =>
        {
            T.True(HangWatch.SlowSeconds > 1.5, "not so low that every step is a hang");
            T.True(HangWatch.SlowSeconds <= 3, "not so high that a stuck window is never reported");
        });

        T.Run("a process that will not go is reported, one that goes is not", () =>
        {
            T.Eq(ProcessWaitRules.Verdict.Wait, ProcessWaitRules.Decide(1, 1, 20), "one second in");
            T.Eq(ProcessWaitRules.Verdict.Free, ProcessWaitRules.Decide(0, 1, 20), "it closed");
            T.Eq(ProcessWaitRules.Verdict.StillRunning, ProcessWaitRules.Decide(2, 20, 20), "twenty seconds in");
            T.Eq(ProcessWaitRules.Verdict.StillRunning, ProcessWaitRules.Decide(1, 21, 20), "past the time");
        });

        T.Run("the process asking is never one of the processes waited for", () =>
        {
            // The installer runs inside MatboHub.exe, so waiting for that name must not wait for
            // itself: the list is asked for the current process's own name and must not contain it.
            var name = System.Diagnostics.Process.GetCurrentProcess().ProcessName;
            var left = ProcessWait.Running(name);
            T.True(Array.IndexOf(left, $"{name} ({Environment.ProcessId})") < 0, "the caller is not in the list");
        });
    }
}
