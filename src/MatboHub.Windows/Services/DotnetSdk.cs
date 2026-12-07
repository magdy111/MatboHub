using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;

namespace MatboHub.Services;

/// <summary>
/// The .NET SDK the Builder builds with, brought in when the machine has none.
///
/// It is Microsoft's own install script, per user, into this app's own folder: no admin
/// prompt, no PATH change, no system-wide install, and nothing happens at all unless the
/// marker that identifies his machine is there. A machine that is not his never sees this
/// run, and never sees the button that starts it.
/// </summary>
public static class DotnetSdk
{
    /// <summary>The channel the Hub itself builds with, so a project here matches a release.</summary>
    public const string Channel = "10.0";

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(2) };

    private static string? _exe;

    public static string InstallRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MatboHub", "dotnet");

    /// <summary>
    /// The dotnet this app should run: the one it installed when there is one, and whatever is
    /// on the machine otherwise.
    /// </summary>
    public static string Exe
    {
        get
        {
            if (_exe is not null) return _exe;

            var local = Path.Combine(InstallRoot, "dotnet.exe");
            _exe = File.Exists(local) ? local : "dotnet";
            return _exe;
        }
    }

    /// <summary>The version in hand, or empty when there is no SDK.</summary>
    public static string Version()
    {
        try
        {
            var info = new ProcessStartInfo
            {
                FileName = Exe,
                Arguments = "--version",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            using var process = Process.Start(info);
            if (process is null) return "";
            var text = process.StandardOutput.ReadToEnd().Trim();
            process.WaitForExit(5000);
            return process.ExitCode == 0 ? text : "";
        }
        catch (Exception)
        {
            return "";
        }
    }

    /// <summary>
    /// Makes sure there is an SDK. Answers true when there is one afterwards, whether it was
    /// already there or this call put it there.
    /// </summary>
    public static async Task<bool> EnsureAsync(Action<string> say)
    {
        if (!string.IsNullOrEmpty(Version()))
        {
            say($"SDK {Version()} is already here");
            return true;
        }

        if (!BuilderGate.IsUnlocked())
        {
            say("No SDK on this machine, and this build does not install one");
            return false;
        }

        try
        {
            say($"No SDK found, bringing .NET {Channel} in for this user");

            var script = Path.Combine(Path.GetTempPath(), "matbohub-dotnet-install.ps1");
            var body = await Http.GetStringAsync("https://dot.net/v1/dotnet-install.ps1").ConfigureAwait(false);
            await File.WriteAllTextAsync(script, body).ConfigureAwait(false);

            Directory.CreateDirectory(InstallRoot);

            var info = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -ExecutionPolicy Bypass -File \"{script}\" -Channel {Channel} -InstallDir \"{InstallRoot}\" -NoPath",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            using var process = Process.Start(info);
            if (process is null)
            {
                say("The installer could not be started");
                return false;
            }

            var output = await process.StandardOutput.ReadToEndAsync().ConfigureAwait(false);
            await process.WaitForExitAsync().ConfigureAwait(false);

            _exe = null;
            var version = Version();
            if (process.ExitCode == 0 && !string.IsNullOrEmpty(version))
            {
                say($"SDK {version} installed for this user");
                Log.Info($"Builder: .NET SDK {version} installed into {InstallRoot}");
                return true;
            }

            Log.Warn($"Builder: the SDK install ended {process.ExitCode}: {Tail(output)}");
            say("The SDK install did not finish");
            return false;
        }
        catch (Exception ex)
        {
            Log.Error("Builder: the SDK could not be installed", ex);
            say($"The SDK could not be installed ({ex.Message})");
            return false;
        }
    }

    private static string Tail(string text)
    {
        var trimmed = text.Trim();
        return trimmed.Length <= 300 ? trimmed : trimmed[^300..];
    }
}
