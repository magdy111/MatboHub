using System.Text;
using ProjectArchiver.Core;

namespace ProjectArchiver.Services;

/// <summary>
/// A small, self-consistent Premiere project for the capture pass to photograph: a gzipped file
/// in the shape Premiere writes, with a sequence that references clips that reference media, plus
/// one clip in the bin that is not used and one whose file is gone.
///
/// It is built rather than borrowed because a real project's media is not in the repository: a
/// real file would photograph as eight missing clips and say nothing about whether the page can
/// show a scan that found something. The shape is the same one the engine's tests use.
/// </summary>
public static class CaptureSample
{
    public static string Build(string root, int used = 6, int unused = 1, int missing = 1)
    {
        Directory.CreateDirectory(Path.Combine(root, "footage"));

        int id = 100;
        var xml = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\" ?>\n<PremiereData Version=\"3\">\n");
        var random = new Random(1234);

        string MakeFile(int i, string tag)
        {
            var path = Path.Combine(root, "footage", $"{tag}_{i:D4}.mov");
            var bytes = new byte[20_000 + i * 3_000];
            random.NextBytes(bytes);
            File.WriteAllBytes(path, bytes);
            return path;
        }

        void Media(string uid, string path) => xml.Append(
            $"<Media ObjectUID=\"{uid}\" ClassID=\"x\"><FilePath>{path}</FilePath>" +
            $"<ActualMediaFilePath>{path}</ActualMediaFilePath>" +
            $"<RelativePath>footage/{Path.GetFileName(path)}</RelativePath></Media>\n");

        int Chain(int i, string uid)
        {
            int sub = id++, video = id++, clip = id++, source = id++;
            xml.Append(
                $"<MasterClip ObjectUID=\"mc{i}\"><Clips><Clip ObjectRef=\"{video}\"/></Clips></MasterClip>\n" +
                $"<VideoClip ObjectID=\"{video}\"><Clip ObjectRef=\"{clip}\"/></VideoClip>\n" +
                $"<Clip ObjectID=\"{clip}\"><Source ObjectRef=\"{source}\"/></Clip>\n" +
                $"<VideoMediaSource ObjectID=\"{source}\"><Media ObjectURef=\"{uid}\"/></VideoMediaSource>\n");
            return sub;
        }

        var items = new StringBuilder();
        for (int i = 0; i < used; i++)
        {
            var path = MakeFile(i, "used");
            Media("m" + i, path);
            var sub = Chain(i, "m" + i);
            xml.Append($"<SubClip ObjectID=\"{sub}\"><MasterClip ObjectURef=\"mc{i}\"/></SubClip>\n");
            items.Append($"<TrackItem><SubClip ObjectRef=\"{sub}\"/></TrackItem>");
        }

        for (int i = 0; i < unused; i++)
        {
            var path = MakeFile(i, "unused");
            Media("u" + i, path);
            xml.Append($"<MasterClip ObjectUID=\"umc{i}\"><Media ObjectURef=\"u{i}\"/></MasterClip>\n");
        }

        for (int i = 0; i < missing; i++)
        {
            var path = Path.Combine(root, "gone-drive", $"missing_{i}.mp4");
            Media("x" + i, path);
            var sub = Chain(1000 + i, "x" + i);
            xml.Append($"<SubClip ObjectID=\"{sub}\"><MasterClip ObjectURef=\"mc{1000 + i}\"/></SubClip>\n");
            items.Append($"<TrackItem><SubClip ObjectRef=\"{sub}\"/></TrackItem>");
        }

        xml.Append($"<Sequence ObjectUID=\"seq1\"><TrackGroups>{items}</TrackGroups></Sequence>\n</PremiereData>\n");

        var project = Path.Combine(root, "Sample.prproj");
        File.WriteAllBytes(project, GzipIo.Compress(Encoding.UTF8.GetBytes(xml.ToString())));
        return project;
    }
}
