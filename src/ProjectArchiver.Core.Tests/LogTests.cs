using ProjectArchiver.Core;
using Xunit;

namespace ProjectArchiver.Core.Tests;

public class LogTests
{
    [Fact]
    public async Task A_failure_is_reported_without_leaking_anything()
    {
        var data = Fixtures.NewFolder("pad-");
        AppLog.DataDirectory = data;
        Environment.SetEnvironmentVariable("PA_ENDPOINT", "https://127.0.0.1:9");
        AppLog.Init("9.9.9");

        var trace = new RunTrace { Op = "archive", Stage = "copy" };
        var root = Fixtures.NewFolder("pl-");
        var sample = SampleProject.Make(Path.Combine(root, "Secret Client"), clips: 2, unused: 0, missing: 0);

        ArchiveException? error = null;
        try
        {
            await ArchiveEngine.ArchiveAsync(sample.Project, "/nonexistent-dir/Secret Client out.zip", trace: trace);
        }
        catch (Exception e)
        {
            error = e as ArchiveException ?? new ArchiveException("ERR", e.Message);
        }
        Assert.NotNull(error);
        Assert.Equal("copy", trace.Stage);

        AppLog.Report(trace, error);

        var state = File.ReadAllText(Path.Combine(data, "autoreport.json"));
        using (var doc = System.Text.Json.JsonDocument.Parse(state))
        {
            var pending = doc.RootElement.GetProperty("pending");
            Assert.Equal(1, pending.GetArrayLength());
            var summary = pending[0].GetProperty("summary").GetString()!;
            Assert.Contains("kind: failure", summary);
            Assert.Contains("stage reached: copy", summary);
        }

        var everything = state + AppLog.Tail(200);
        Assert.DoesNotContain("Secret Client", everything);
        Assert.DoesNotContain("/tmp/", everything);
        var user = Environment.UserName;
        if (user.Length > 2) Assert.DoesNotContain(user, everything);

        // the same failure again is not queued twice
        AppLog.Report(trace, error);
        using (var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(data, "autoreport.json"))))
            Assert.Equal(1, doc.RootElement.GetProperty("pending").GetArrayLength());

        // a success carries the short form
        var ok = new RunTrace
        {
            Op = "restore", Stage = "done", Kind = "aep", App = "After Effects", Version = "head 0001",
            Mode = "full", Rewrite = "relinked copy written, original kept untouched",
            Used = 3, Missing = 0, Copied = 3, Bytes = 5_000_000_000,
        };
        AppLog.Report(ok);
        using (var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(data, "autoreport.json"))))
        {
            var pending = doc.RootElement.GetProperty("pending");
            Assert.Equal(2, pending.GetArrayLength());
            var summary = pending[1].GetProperty("summary").GetString()!;
            Assert.Contains("kind: success", summary);
            Assert.Contains("media size: 1-10GB", summary);
        }

        // switched off in settings, nothing is queued
        AppLog.SetSettings(s => s.AutoReport = false);
        AppLog.Report(new RunTrace { Op = "restore", Stage = "done", Kind = "drp" });
        using (var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(data, "autoreport.json"))))
            Assert.Equal(2, doc.RootElement.GetProperty("pending").GetArrayLength());

        // and the log can be switched off on its own
        AppLog.SetSettings(s => s.Log = false);
        var before = AppLog.Tail(1000);
        AppLog.Info("should not appear");
        Assert.Equal(before, AppLog.Tail(1000));

        // the log rotates above a megabyte instead of growing without end
        AppLog.SetSettings(s => s.Log = true);
        for (int i = 0; i < 9000; i++) AppLog.Info(new string('x', 120));
        Assert.True(File.Exists(Path.Combine(data, "logs", "archiver.log.1")));
    }
}
