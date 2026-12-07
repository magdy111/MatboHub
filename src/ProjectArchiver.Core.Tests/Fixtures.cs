using System.Security.Cryptography;
using System.Text;
using ProjectArchiver.Core;
using Xunit;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace ProjectArchiver.Core.Tests;

/// <summary>Where the real project files live, and a scratch folder per test.</summary>
public static class Fixtures
{
    public static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "src", "ProjectArchiver", "test", "real")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new InvalidOperationException("The repository root could not be found from " + AppContext.BaseDirectory);
    }

    public static string Real(string name) =>
        Path.Combine(RepoRoot(), "src", "ProjectArchiver", "test", "real", name);

    public static string NewFolder(string prefix = "pa-")
    {
        var path = Path.Combine(Path.GetTempPath(), prefix + Guid.NewGuid().ToString("N")[..10]);
        Directory.CreateDirectory(path);
        return path;
    }
}

public sealed class Sample
{
    public required string Project { get; init; }
    public required List<string> Used { get; init; }
    public required List<string> Unused { get; init; }
    public required List<string> Missing { get; init; }
}

/// <summary>
/// The same synthetic project the Electron tests build: a gzipped Premiere file in the shape
/// Premiere writes, with object references chaining a sequence to its clips to their media, plus
/// media that is in the bin but unused and media whose file is gone.
/// </summary>
public static class SampleProject
{
    public static Sample Make(string root, int clips = 300, int unused = 40, int missing = 4)
    {
        Directory.CreateDirectory(Path.Combine(root, "footage"));
        var used = new List<string>();
        var unusedFiles = new List<string>();
        var missingFiles = new List<string>();
        int id = 100;
        var xml = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\" ?>\n<PremiereData Version=\"3\">\n");
        var random = new Random(1234);

        string MakeFile(int i, string tag)
        {
            var path = Path.Combine(root, "footage", $"{tag}_{i:D4} & é.mov");
            var bytes = new byte[2000 + i * 13];
            random.NextBytes(bytes);
            File.WriteAllBytes(path, bytes);
            return path;
        }

        static string Escape(string p) => p.Replace("&", "&amp;", StringComparison.Ordinal);

        void Media(string uid, string path) => xml.Append(
            $"<Media ObjectUID=\"{uid}\" ClassID=\"x\"><FilePath>{Escape(path)}</FilePath>" +
            $"<ActualMediaFilePath>{Escape(path)}</ActualMediaFilePath>" +
            $"<RelativePath>footage/{Escape(Path.GetFileName(path))}</RelativePath></Media>\n");

        (string Top, int SubClip) Chain(int i, string uid)
        {
            int master = id++, sub = id++, video = id++, clip = id++, source = id++;
            var top =
                $"<MasterClip ObjectUID=\"mc{i}\"><Clips><Clip ObjectRef=\"{video}\"/></Clips></MasterClip>\n" +
                $"<VideoClip ObjectID=\"{video}\"><Clip ObjectRef=\"{clip}\"/></VideoClip>\n" +
                $"<Clip ObjectID=\"{clip}\"><Source ObjectRef=\"{source}\"/></Clip>\n" +
                $"<VideoMediaSource ObjectID=\"{source}\"><Media ObjectURef=\"{uid}\"/></VideoMediaSource>\n";
            _ = master;
            return (top, sub);
        }

        var items = new StringBuilder();
        for (int i = 0; i < clips; i++)
        {
            var path = MakeFile(i, "used");
            used.Add(path);
            var uid = "m" + i;
            Media(uid, path);
            var (top, sub) = Chain(i, uid);
            xml.Append(top);
            xml.Append($"<SubClip ObjectID=\"{sub}\"><MasterClip ObjectURef=\"mc{i}\"/></SubClip>\n");
            items.Append($"<TrackItem><SubClip ObjectRef=\"{sub}\"/></TrackItem>");
        }

        for (int i = 0; i < unused; i++)
        {
            var path = MakeFile(i, "unused");
            unusedFiles.Add(path);
            Media("u" + i, path);
            xml.Append($"<MasterClip ObjectUID=\"umc{i}\"><Media ObjectURef=\"u{i}\"/></MasterClip>\n");
        }

        for (int i = 0; i < missing; i++)
        {
            var path = Path.Combine(root, "gone-drive", $"missing_{i}.mp4");
            missingFiles.Add(path);
            var uid = "x" + i;
            Media(uid, path);
            var (top, sub) = Chain(1000 + i, uid);
            xml.Append(top);
            xml.Append($"<SubClip ObjectID=\"{sub}\"><MasterClip ObjectURef=\"mc{1000 + i}\"/></SubClip>\n");
            items.Append($"<TrackItem><SubClip ObjectRef=\"{sub}\"/></TrackItem>");
        }

        xml.Append($"<Sequence ObjectUID=\"seq1\"><TrackGroups>{items}</TrackGroups></Sequence>\n</PremiereData>\n");

        var project = Path.Combine(root, "Sample.prproj");
        File.WriteAllBytes(project, GzipIo.Compress(Encoding.UTF8.GetBytes(xml.ToString())));

        return new Sample { Project = project, Used = used, Unused = unusedFiles, Missing = missingFiles };
    }
}
