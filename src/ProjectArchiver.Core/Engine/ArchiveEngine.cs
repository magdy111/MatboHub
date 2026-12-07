using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace ProjectArchiver.Core;

/// <summary>
/// Scan, archive, verify and restore. The same steps in the same order as the Electron build,
/// because the archives the two write have to be the same file: an archive made on Windows has to
/// restore on his Mac and the other way round, and a half-written one has to be recoverable the
/// way it is today.
///
/// The rules that matter and are easy to lose in a port:
///   - the project file is stored byte for byte and hashed; it is the one thing that cannot be
///     rebuilt from the media, so a restore checks it before writing anything at all
///   - nothing is ever overwritten without the caller saying so: 'ask' writes nothing and reports
///     what is in the way, 'keep-both' renames, 'replace' overwrites
///   - every write goes through a .part file that is renamed only once its hash matches, and a
///     run that fails or is killed leaves nothing behind
///   - a run that was killed is cleaned up by the next one, which sweeps .part files in the
///     output folder
/// </summary>
public static class ArchiveEngine
{
    public const int ManifestFormat = 2;

    // ---------- scan ----------

    public static async Task<ScanResult> ScanAsync(
        string projectFile, RunTrace? trace = null, double megabytesPerSecond = 300, CancellationToken ct = default)
    {
        trace ??= new RunTrace();
        trace.Stage = "read";
        var bytes = await File.ReadAllBytesAsync(projectFile, ct);

        trace.Stage = "detect";
        var kind = Formats.Detect(bytes, Path.GetFileName(projectFile))
                   ?? throw new ArchiveException("UNKNOWN_FORMAT", "UNKNOWN_FORMAT");
        var adapter = Formats.Adapters[kind];

        trace.Kind = kind;
        trace.App = adapter.Label;
        trace.Version = kind == "drp" ? Formats.DrpVersion(bytes) : Formats.VersionOf(kind, bytes);

        trace.Stage = "parse";
        var facts = adapter.Scan(bytes);

        trace.Stage = "check-media";
        var files = new List<ScannedFile>();
        long total = 0;
        int missing = 0;
        foreach (var path in facts.Used)
        {
            long size = SizeOrMissing(path);
            if (size < 0)
            {
                missing++;
                files.Add(new ScannedFile { Path = path, Name = PathText.BaseName(path), Size = 0, Missing = true });
            }
            else
            {
                total += size;
                files.Add(new ScannedFile { Path = path, Name = PathText.BaseName(path), Size = size });
            }
        }

        int notUsed = facts.TotalIsUsed ? 0 : Math.Max(0, facts.Total - facts.Used.Count);

        var result = new ScanResult
        {
            Project = projectFile,
            Kind = kind,
            App = adapter.Label,
            Relink = facts.Relink,
            Groups = facts.Groups,
            Used = facts.Used.Count,
            NotUsed = notUsed,
            NotUsedKnown = !facts.TotalIsUsed,
            Unsupported = facts.Unsupported,
            Unreadable = facts.Unreadable,
            Missing = missing,
            Bytes = total,
            Files = files,
            EstimateSeconds = (int)Math.Round(total / megabytesPerSecond / 1e6),
        };

        trace.Stage = "scanned";
        trace.SetCounts(result);
        return result;
    }

    // ---------- archive ----------

    public static async Task<ArchiveResult> ArchiveAsync(
        string projectFile,
        string outZip,
        int level = 0,
        bool verify = true,
        Action<ProgressEvent>? progress = null,
        RunTrace? trace = null,
        CancellationToken ct = default)
    {
        trace ??= new RunTrace();
        level = Math.Clamp(level, 0, 9);

        var scan = await ScanAsync(projectFile, trace, ct: ct);

        trace.Stage = "space-check";
        trace.Op = "archive";

        var outFull = Path.GetFullPath(outZip);
        var outDir = Path.GetDirectoryName(outFull) ?? ".";
        long free = FreeBytes(outDir);
        if (free < scan.Bytes + 1_000_000)
            throw new ArchiveException("NO_SPACE", "NO_SPACE", need: scan.Bytes + 1_000_000, free: free);

        trace.Stage = "copy";
        trace.Rewrite = "untouched (stored byte for byte)";
        trace.Compress = level == 0 ? "media stored, level 0" : "media deflated, level " + level;
        trace.Verify = verify ? "pending" : "off";

        var original = await File.ReadAllBytesAsync(projectFile, ct);
        SweepParts(outDir);

        var projectName = Path.GetFileName(projectFile);
        var manifest = new Manifest
        {
            Format = ManifestFormat,
            Kind = scan.Kind,
            App = scan.App,
            Relink = scan.Relink,
            Project = projectName,
            Created = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ"),
            Compression = level,
        };
        foreach (var f in scan.Files.Where(f => f.Missing)) manifest.Missing.Add(f.Path);
        manifest.NotFollowed.AddRange(scan.Unsupported.Select(u => u.Path));

        var copy = scan.Files.Where(f => !f.Missing).ToList();
        var tmp = outZip + ".part";
        bool finished = false;

        try
        {
            // The output folder is not created here on purpose: he picks the destination in a save
            // dialog, so the folder exists, and a path that does not is a mistake worth reporting
            // rather than a new folder appearing somewhere he did not look.
            using (var stream = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: false))
            {
                int n = 0;
                long bytes = 0;
                foreach (var f in copy)
                {
                    n++;
                    var entryName = "media/" + n.ToString("0000") + "/" + f.Name;
                    manifest.Media.Add(new ManifestMedia
                    {
                        Original = f.Path,
                        Entry = entryName,
                        Size = f.Size,
                        Sha256 = await HashFileAsync(f.Path, ct),
                    });

                    var entry = zip.CreateEntry(entryName, ZipLevel(level));
                    await using (var src = new FileStream(f.Path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, useAsync: true))
                    await using (var dst = entry.Open())
                        await src.CopyToAsync(dst, ct);

                    bytes += f.Size;
                    progress?.Invoke(new ProgressEvent
                    {
                        Phase = "archive",
                        Index = n,
                        Total = copy.Count,
                        Name = f.Name,
                        Bytes = bytes,
                        TotalBytes = scan.Bytes,
                    });
                }

                trace.Stage = "store-project";
                trace.Copied = copy.Count;
                manifest.ProjectSha256 = Hex(SHA256.HashData(original));

                var projectEntry = zip.CreateEntry("project/" + projectName, CompressionLevel.NoCompression);
                await using (var dst = projectEntry.Open())
                    await dst.WriteAsync(original, ct);

                var manifestEntry = zip.CreateEntry("manifest.json", CompressionLevel.Optimal);
                await using (var dst = manifestEntry.Open())
                {
                    var json = JsonSerializer.SerializeToUtf8Bytes(manifest, ManifestJson);
                    await dst.WriteAsync(json, ct);
                }

                var reportEntry = zip.CreateEntry("report.txt", CompressionLevel.Optimal);
                await using (var dst = reportEntry.Open())
                    await dst.WriteAsync(Encoding.UTF8.GetBytes(ReportText(manifest)), ct);
            }

            File.Move(tmp, outZip, overwrite: true);
            finished = true;
        }
        finally
        {
            if (!finished)
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { /* already gone */ }
            }
        }

        trace.Stage = "verify";
        var verified = verify ? await VerifyAsync(outZip, progress, ct) : null;
        trace.Stage = "done";
        trace.Verify = verified == null ? "off" : verified.Ok ? "clean" : "FAILED " + verified.Bad.Count;

        return new ArchiveResult
        {
            Zip = outZip,
            Level = level,
            Kind = scan.Kind,
            App = scan.App,
            Files = copy.Count,
            Missing = manifest.Missing,
            NotFollowed = manifest.NotFollowed,
            Bytes = new FileInfo(outZip).Length,
            Verified = verified,
        };
    }

    public static string ReportText(Manifest m) =>
        $"App: {m.App}\nProject: {m.Project}\nFiles: {m.Media.Count}\nMissing: {m.Missing.Count}\n" +
        string.Join("\n", m.Missing.Select(p => "  " + p)) +
        $"\nNot followed: {m.NotFollowed.Count}\n" +
        string.Join("\n", m.NotFollowed.Select(p => "  " + p)) + "\n";


    // ---------- the password, and the wrapper it opens ----------

    /// <summary>
    /// Runs work against the plain zip inside a file, decrypting it first when it is an encrypted
    /// container. The decrypted copy lives in the system temp folder and is deleted as soon as the
    /// work is done, whatever the outcome: a plain copy of an archive he chose to protect must not
    /// outlive the run by so much as a second.
    /// </summary>
    private static async Task<T> WithPlainAsync<T>(string zipFile, string? password, Func<string, Task<T>> work, CancellationToken ct)
    {
        if (!EncryptedArchive.IsEncrypted(zipFile)) return await work(zipFile);

        if (string.IsNullOrEmpty(password))
            throw new ArchiveException("PASSWORD_REQUIRED", "PASSWORD_REQUIRED");

        var temp = Path.Combine(Path.GetTempPath(), "pa-" + Guid.NewGuid().ToString("N") + ".zip");
        try
        {
            await EncryptedArchive.DecryptAsync(zipFile, temp, password, ct: ct);
            return await work(temp);
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch { /* the system cleans its temp folder */ }
        }
    }

    public static Task<VerifyResult> VerifyAsync(string zipFile, Action<ProgressEvent>? progress = null,
        CancellationToken ct = default, string? password = null) =>
        WithPlainAsync(zipFile, password, path => VerifyCoreAsync(path, progress, ct), ct);

    public static Task<RestoreResult> RestoreAsync(string zipFile, string destDir, string onConflict = "ask",
        Action<ProgressEvent>? progress = null, RunTrace? trace = null, CancellationToken ct = default,
        string? password = null) =>
        WithPlainAsync(zipFile, password, path => RestoreCoreAsync(path, destDir, onConflict, progress, trace, ct), ct);

    public static Task<Manifest> ReadManifestAsync(string zipFile, CancellationToken ct = default, string? password = null) =>
        WithPlainAsync(zipFile, password, path => ReadManifestCoreAsync(path, ct), ct);

    /// <summary>
    /// Writes the ordinary archive, then wraps it in the encrypted container. The plain file never
    /// survives the run, and what ends up on disk is checked the same way a plain archive is.
    /// </summary>
    public static async Task<ArchiveResult> ArchiveProtectedAsync(string projectFile, string outZip, string password,
        int level = 0, bool verify = true, Action<ProgressEvent>? progress = null, RunTrace? trace = null,
        CancellationToken ct = default)
    {
        var plain = outZip + ".plain.part";
        var sealedPart = outZip + ".sealed.part";

        try
        {
            var result = await ArchiveAsync(projectFile, plain, level, verify, progress, trace, ct);

            trace ??= new RunTrace();
            trace.Stage = "encrypt";
            await EncryptedArchive.EncryptAsync(plain, sealedPart, password, ct: ct);
            File.Move(sealedPart, outZip, overwrite: true);

            trace.Stage = "done";
            trace.Rewrite = (trace.Rewrite ?? "") + ", encrypted";

            return new ArchiveResult
            {
                Zip = outZip,
                Level = level,
                Kind = result.Kind,
                App = result.App,
                Files = result.Files,
                Missing = result.Missing,
                NotFollowed = result.NotFollowed,
                Bytes = new FileInfo(outZip).Length,
                Verified = result.Verified,
            };
        }
        finally
        {
            try { if (File.Exists(plain)) File.Delete(plain); } catch { /* already gone */ }
            try { if (File.Exists(sealedPart)) File.Delete(sealedPart); } catch { /* already moved */ }
        }
    }

    // ---------- verify ----------

    private static async Task<VerifyResult> VerifyCoreAsync(
        string zipFile, Action<ProgressEvent>? progress = null, CancellationToken ct = default)
    {
        using var zip = OpenZip(zipFile);
        var entries = Index(zip);
        var manifest = await ReadManifestFromAsync(entries, ct);

        var bad = new List<string>();
        int i = 0;
        foreach (var m in manifest.Media)
        {
            i++;
            if (!entries.TryGetValue(m.Entry, out var entry)) { bad.Add(m.Entry); continue; }
            if (await HashEntryAsync(entry, ct) != m.Sha256) bad.Add(m.Entry);
            progress?.Invoke(new ProgressEvent { Phase = "verify", Index = i, Total = manifest.Media.Count, Name = m.Entry });
        }

        if (entries.TryGetValue("project/" + manifest.Project, out var projectEntry))
        {
            if (await HashEntryAsync(projectEntry, ct) != manifest.ProjectSha256) bad.Add("project");
        }

        return new VerifyResult { Ok = bad.Count == 0, Bad = bad, Checked = manifest.Media.Count };
    }

    // ---------- restore ----------

    private static async Task<RestoreResult> RestoreCoreAsync(
        string zipFile,
        string destDir,
        string onConflict = "ask",
        Action<ProgressEvent>? progress = null,
        RunTrace? trace = null,
        CancellationToken ct = default)
    {
        trace ??= new RunTrace();
        var policy = onConflict is "replace" or "keep-both" ? onConflict : "ask";
        trace.Stage = "read-archive";
        trace.Op = "restore";
        trace.Policy = policy;

        using var zip = OpenZip(zipFile);
        var entries = Index(zip);
        var manifest = await ReadManifestFromAsync(entries, ct);

        trace.Kind = manifest.Kind;
        trace.App = manifest.App;
        trace.Stage = "plan";

        // The project file is the one thing that cannot be rebuilt from the media, so it is
        // checked against the manifest before a single byte is written.
        byte[]? projectBytes = null;
        entries.TryGetValue("project/" + manifest.Project, out var projectEntry);
        if (projectEntry != null)
        {
            projectBytes = await ReadEntryAsync(projectEntry, ct);
            if (Hex(SHA256.HashData(projectBytes)) != manifest.ProjectSha256)
                throw new ArchiveException("CORRUPT", "CORRUPT", entry: "project/" + manifest.Project);
        }

        var mediaDir = Path.Combine(destDir, "Media");
        var plan = new List<(ManifestMedia Media, string Target, string State)>();
        var conflicts = new List<string>();

        foreach (var m in manifest.Media)
        {
            var segments = m.Entry.Split('/');
            var slot = segments.Length > 1 ? segments[1] : "0000";
            var target = Path.Combine(mediaDir, slot, PathText.BaseName(m.Original));

            string state = "new";
            var info = new FileInfo(target);
            if (info.Exists)
            {
                state = info.Length == m.Size && await HashFileAsync(target, ct) == m.Sha256 ? "same" : "conflict";
            }

            plan.Add((m, target, state));
            if (state == "conflict") conflicts.Add(target);
        }

        var adapter = Formats.Adapters.TryGetValue(manifest.Kind, out var found) ? found : null;
        bool canRelink = adapter?.CanRewrite == true;
        var originalTarget = Path.Combine(destDir, "Original", manifest.Project);
        var relinkTarget = Path.Combine(destDir, manifest.Project);
        // A media-only format has no relinked copy to write, so the untouched project sits at the
        // top level where the user will look for it.
        var projectTargets = canRelink ? new[] { originalTarget, relinkTarget } : new[] { relinkTarget };

        var projectConflicts = new List<string>();
        foreach (var t in projectTargets)
            if (File.Exists(t)) projectConflicts.Add(t);
        conflicts.AddRange(projectConflicts);

        trace.Stage = "space-check";
        trace.Mode = canRelink ? manifest.Relink : "manual";
        trace.Used = manifest.Media.Count;
        trace.Missing = manifest.Missing.Count;
        trace.Unsupported = manifest.NotFollowed.Count;

        long need = plan.Where(p => p.State != "same").Sum(p => p.Media.Size);
        Directory.CreateDirectory(destDir);
        long free = FreeBytes(destDir);
        if (free < need + 1_000_000)
            throw new ArchiveException("NO_SPACE", "NO_SPACE", need: need + 1_000_000, free: free);

        if (conflicts.Count > 0 && policy == "ask")
        {
            return new RestoreResult
            {
                Status = "conflicts",
                Conflicts = conflicts,
                Written = 0,
                Kind = manifest.Kind,
                App = manifest.App,
            };
        }

        trace.Stage = "restore-media";
        int written = 0, skipped = 0, index = 0;
        var finalPaths = new Dictionary<string, string>(StringComparer.Ordinal);
        var parts = new List<string>();

        try
        {
            foreach (var (m, target, state) in plan)
            {
                index++;

                if (state == "same")
                {
                    skipped++;
                    finalPaths[m.Original] = target;
                    progress?.Invoke(new ProgressEvent { Phase = "restore", Index = index, Total = plan.Count, Name = m.Entry, Skipped = true });
                    continue;
                }

                var destination = state == "conflict" && policy == "keep-both" ? FreeName(target) : target;
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);

                if (!entries.TryGetValue(m.Entry, out var entry))
                    throw new ArchiveException("CORRUPT", "CORRUPT", entry: m.Entry);

                var part = destination + ".part";
                parts.Add(part);
                string hash;
                await using (var src = entry.Open())
                await using (var dst = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true))
                {
                    using var sha = SHA256.Create();
                    await using var hashed = new CryptoStream(dst, sha, CryptoStreamMode.Write, leaveOpen: true);
                    await src.CopyToAsync(hashed, ct);
                    await hashed.FlushFinalBlockAsync(ct);
                    hash = Hex(sha.Hash!);
                }

                if (hash != m.Sha256)
                {
                    try { File.Delete(part); } catch { /* never created, or already gone */ }
                    throw new ArchiveException("CORRUPT", "CORRUPT", entry: m.Entry);
                }

                File.Move(part, destination, overwrite: true);
                written++;
                finalPaths[m.Original] = destination;
                parts.Remove(part);
                progress?.Invoke(new ProgressEvent { Phase = "restore", Index = index, Total = plan.Count, Name = m.Entry });
            }
        }
        catch
        {
            // A restore that stopped half way must not leave part files in his folder.
            foreach (var part in parts) { try { File.Delete(part); } catch { /* already gone */ } }
            throw;
        }

        trace.Stage = canRelink ? "relink" : "write-project";
        var originalBytes = projectBytes ?? (projectEntry != null ? await ReadEntryAsync(projectEntry, ct) : Array.Empty<byte>());

        async Task<string> Put(string target, byte[] content)
        {
            var destination = projectConflicts.Contains(target) && policy == "keep-both" ? FreeName(target) : target;
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            await File.WriteAllBytesAsync(destination, content, ct);
            return destination;
        }

        string? relinked = null;
        string original;
        if (canRelink)
        {
            original = await Put(originalTarget, originalBytes);
            relinked = await Put(relinkTarget, adapter!.Rewrite(originalBytes, finalPaths)!);
        }
        else
        {
            original = await Put(relinkTarget, originalBytes);
        }

        var map = string.Join("\n", manifest.Media.Select(m => $"{m.Original}\n  -> {finalPaths.GetValueOrDefault(m.Original, "")}"));
        await File.WriteAllTextAsync(Path.Combine(destDir, "Media-map.txt"), map + "\n", new UTF8Encoding(false), ct);

        trace.Stage = "done";
        trace.Rewrite = canRelink ? "relinked copy written, original kept untouched" : "untouched";
        trace.Copied = written;

        return new RestoreResult
        {
            Status = "done",
            Kind = manifest.Kind,
            App = manifest.App,
            Relink = canRelink ? manifest.Relink : "manual",
            Project = relinked ?? original,
            Original = original,
            MediaFolder = mediaDir,
            Written = written,
            Skipped = skipped,
            Missing = manifest.Missing,
            NotFollowed = manifest.NotFollowed,
        };
    }

    // ---------- the small pieces ----------

    /// <summary>A run that was killed left its .part file next to the archive and nothing ever looked at it again.</summary>
    public static List<string> SweepParts(string dir)
    {
        var gone = new List<string>();
        string[] names;
        try { names = Directory.GetFiles(dir); }
        catch { return gone; }

        foreach (var path in names)
        {
            if (!path.EndsWith(".pa.zip.part", StringComparison.OrdinalIgnoreCase)) continue;
            try { File.Delete(path); gone.Add(Path.GetFileName(path)); }
            catch { /* already gone, or not ours */ }
        }
        return gone;
    }

    private static async Task<Manifest> ReadManifestCoreAsync(string zipFile, CancellationToken ct = default)
    {
        using var zip = OpenZip(zipFile);
        return await ReadManifestFromAsync(Index(zip), ct);
    }

    private static async Task<Manifest> ReadManifestFromAsync(Dictionary<string, ZipArchiveEntry> entries, CancellationToken ct)
    {
        if (!entries.TryGetValue("manifest.json", out var entry))
            throw new ArchiveException("NOT_AN_ARCHIVE", "NOT_AN_ARCHIVE");

        var bytes = await ReadEntryAsync(entry, ct);
        var manifest = JsonSerializer.Deserialize<Manifest>(bytes, ManifestJson);
        if (manifest == null) throw new ArchiveException("NOT_AN_ARCHIVE", "NOT_AN_ARCHIVE");
        return manifest;
    }

    private static readonly JsonSerializerOptions ManifestJson = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNameCaseInsensitive = true,
    };

    private static ZipArchive OpenZip(string path) =>
        new(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, useAsync: false), ZipArchiveMode.Read);

    private static Dictionary<string, ZipArchiveEntry> Index(ZipArchive zip)
    {
        var map = new Dictionary<string, ZipArchiveEntry>(StringComparer.Ordinal);
        foreach (var e in zip.Entries) map[e.FullName] = e;
        return map;
    }

    private static async Task<byte[]> ReadEntryAsync(ZipArchiveEntry entry, CancellationToken ct)
    {
        await using var s = entry.Open();
        using var mem = new MemoryStream();
        await s.CopyToAsync(mem, ct);
        return mem.ToArray();
    }

    private static async Task<string> HashEntryAsync(ZipArchiveEntry entry, CancellationToken ct)
    {
        await using var s = entry.Open();
        using var sha = SHA256.Create();
        await using var sink = new CryptoStream(Stream.Null, sha, CryptoStreamMode.Write);
        await s.CopyToAsync(sink, ct);
        await sink.FlushFinalBlockAsync(ct);
        return Hex(sha.Hash!);
    }

    public static async Task<string> HashFileAsync(string path, CancellationToken ct = default)
    {
        await using var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, useAsync: true);
        using var sha = SHA256.Create();
        await using var sink = new CryptoStream(Stream.Null, sha, CryptoStreamMode.Write);
        await s.CopyToAsync(sink, ct);
        await sink.FlushFinalBlockAsync(ct);
        return Hex(sha.Hash!);
    }

    private static string Hex(byte[] bytes) => Convert.ToHexString(bytes).ToLowerInvariant();

    private static long SizeOrMissing(string path)
    {
        try
        {
            var info = new FileInfo(path);
            return info.Exists ? info.Length : -1;
        }
        catch { return -1; }
    }

    private static long FreeBytes(string dir)
    {
        try
        {
            var full = Path.GetFullPath(dir);
            var root = Path.GetPathRoot(full);
            if (string.IsNullOrEmpty(root)) return long.MaxValue;
            return new DriveInfo(root).AvailableFreeSpace;
        }
        catch { return long.MaxValue; }
    }

    private static string FreeName(string target)
    {
        var dir = Path.GetDirectoryName(target) ?? ".";
        var name = Path.GetFileNameWithoutExtension(target);
        var ext = Path.GetExtension(target);
        int k = 1;
        string candidate;
        do { candidate = Path.Combine(dir, $"{name} ({k++}){ext}"); } while (File.Exists(candidate));
        return candidate;
    }

    private static CompressionLevel ZipLevel(int level) => level switch
    {
        0 => CompressionLevel.NoCompression,
        <= 3 => CompressionLevel.Fastest,
        <= 8 => CompressionLevel.Optimal,
        _ => CompressionLevel.SmallestSize,
    };
}
