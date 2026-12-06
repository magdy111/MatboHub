using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;

namespace MatboHub.Services;

/// <summary>
/// Reads a branch off GitHub and unpacks it where the Builder can build it.
///
/// Two requests and nothing else: the branch's head commit, and the branch as a zip from
/// codeload. A public repository needs no token and no git, so there is no dependency to add
/// and nothing for him to install.
/// </summary>
public static class SourceIntake
{
    private static readonly HttpClient Http = Create();

    private static HttpClient Create()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromMinutes(3) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("MatboHub-Builder");
        http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return http;
    }

    /// <summary>Where one commit of one source is unpacked.</summary>
    public static string FolderFor(BuildSource source, string commit) =>
        Path.Combine(BuildStore.Root, "src", source.Id, commit);

    /// <summary>The commit at the head of the branch, or null when it could not be read.</summary>
    public static async Task<string?> HeadAsync(BuildSource source)
    {
        try
        {
            var url = $"https://api.github.com/repos/{source.Repo}/commits/{Uri.EscapeDataString(source.Branch)}";
            using var response = await Http.GetAsync(url);
            if (!response.IsSuccessStatusCode)
            {
                Log.Warn($"Builder: {source.Id} branch {source.Branch} answered {(int)response.StatusCode}");
                return null;
            }

            using var stream = await response.Content.ReadAsStreamAsync();
            using var json = await JsonDocument.ParseAsync(stream);
            return json.RootElement.TryGetProperty("sha", out var sha) ? sha.GetString() : null;
        }
        catch (Exception ex)
        {
            Log.Warn($"Builder: {source.Id} branch could not be checked ({ex.Message})");
            return null;
        }
    }

    /// <summary>Downloads the branch as a zip and unpacks it, then hands back the project folder.</summary>
    public static async Task<(string Folder, string Error)> FetchAsync(BuildSource source, string commit)
    {
        try
        {
            var target = FolderFor(source, commit);
            var project = Path.Combine(target, source.Path.Replace('/', Path.DirectorySeparatorChar));
            if (Directory.Exists(project)) return (project, "");

            var url = $"https://codeload.github.com/{source.Repo}/zip/refs/heads/{Uri.EscapeDataString(source.Branch)}";
            var bytes = await Http.GetByteArrayAsync(url);

            var zip = Path.Combine(Path.GetTempPath(), $"{source.Id}-{commit}.zip");
            await File.WriteAllBytesAsync(zip, bytes);

            Directory.CreateDirectory(target);
            var staging = Path.Combine(target, ".unpack");
            if (Directory.Exists(staging)) Directory.Delete(staging, true);
            ZipFile.ExtractToDirectory(zip, staging);

            // A GitHub zip holds one folder named after the repository and the branch. Its
            // contents are lifted up, so the path he would have picked by hand is the path here.
            var root = Directory.EnumerateDirectories(staging).FirstOrDefault() ?? staging;
            foreach (var folder in Directory.EnumerateDirectories(root))
            {
                Directory.Move(folder, Path.Combine(target, Path.GetFileName(folder)));
            }

            foreach (var file in Directory.EnumerateFiles(root))
            {
                File.Move(file, Path.Combine(target, Path.GetFileName(file)));
            }

            Directory.Delete(staging, true);
            try { File.Delete(zip); } catch (Exception ex) { Log.Warn($"Builder: the zip stayed behind ({ex.Message})"); }

            return Directory.Exists(project)
                ? (project, "")
                : ("", $"the branch has no {source.Path} folder in it");
        }
        catch (Exception ex)
        {
            return ("", ex.Message);
        }
    }
}
