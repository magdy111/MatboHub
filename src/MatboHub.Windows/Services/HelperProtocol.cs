using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace MatboHub.Services;

/// <summary>What the Hub asks the elevated helper to do. Never trusted on its own.</summary>
public sealed class HelperRequest
{
    public string Op { get; set; } = "";
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Version { get; set; } = "";
    public string ZipPath { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public string ExePath { get; set; } = "";
    public string KeepVersion { get; set; } = "";
    public string KeepWhilePending { get; set; } = "";
}

/// <summary>A signed request. The signature covers the body, the nonce and the time.</summary>
public sealed class HelperEnvelope
{
    public string Body { get; set; } = "";
    public string Nonce { get; set; } = "";
    public long At { get; set; }
    public string Sig { get; set; } = "";
}

public sealed class HelperReply
{
    public bool Ok { get; set; }
    public string Message { get; set; } = "";
    public string Folder { get; set; } = "";
    public string ExePath { get; set; } = "";

    /// <summary>
    /// What this helper can do. An older helper answers a ping without this list, which the
    /// Hub reads as "nothing beyond the four ops it always had", so the two versions never
    /// have to be upgraded together and the pipe name never changes.
    /// </summary>
    public List<string> Ops { get; set; } = new();
}

/// <summary>
/// The wire format between the Hub and its elevated helper. Every request is signed with a
/// key that only this Windows user can read, carries a single-use nonce and a timestamp,
/// so a process that cannot read the key cannot make the elevated side do anything.
/// </summary>
public static class HelperProtocol
{
    /// <summary>
    /// The Hub creates this pipe and the elevated helper connects to it, which is the opposite
    /// of how it worked through 0.1.26. The name changed with the direction on purpose: the old
    /// name is held by whatever helper an earlier build left running, and a name nobody holds
    /// cannot be refused.
    /// </summary>
    public const string PipeName = "MatboHub-helper-v2";

    /// <summary>Everything this build's helper understands. Advertised in the ping reply.</summary>
    public static readonly string[] SupportedOps = { "ping", "install", "prune", "register-task", "uninstall" };
    public const int MaxSkewSeconds = 120;
    private const int MaxMessage = 64 * 1024;

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    /// <summary>In the user's own folder, so the unelevated Hub can create it.</summary>
    public static string KeyFile => Path.Combine(Log.DataDirectory, "helper.key");

    public static byte[]? LoadKey()
    {
        try
        {
            if (!File.Exists(KeyFile)) return null;
            var key = Convert.FromBase64String(File.ReadAllText(KeyFile).Trim());
            return key.Length >= 32 ? key : null;
        }
        catch (Exception ex)
        {
            Log.Warn($"Helper: the key could not be read ({ex.Message})");
            return null;
        }
    }

    /// <summary>
    /// The Hub makes the key the first time it needs it; the helper only ever reads it, so
    /// a helper that starts before the Hub has nothing to verify against and refuses.
    /// </summary>
    public static byte[] LoadOrCreateKey()
    {
        var existing = LoadKey();
        if (existing is not null) return existing;

        var key = RandomNumberGenerator.GetBytes(32);
        Directory.CreateDirectory(Log.DataDirectory);
        File.WriteAllText(KeyFile, Convert.ToBase64String(key));
        Log.Info($"Helper: wrote a new key to {KeyFile}");
        return key;
    }

    public static string Sign(byte[] key, string body, string nonce, long at)
    {
        var payload = Encoding.UTF8.GetBytes($"v1|{nonce}|{at}|{body}");
        return Convert.ToBase64String(HMACSHA256.HashData(key, payload));
    }

    public static bool Verify(byte[] key, HelperEnvelope envelope)
    {
        try
        {
            var expected = Encoding.UTF8.GetBytes(Sign(key, envelope.Body, envelope.Nonce, envelope.At));
            var actual = Encoding.UTF8.GetBytes(envelope.Sig ?? "");
            return expected.Length == actual.Length && CryptographicOperations.FixedTimeEquals(expected, actual);
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// The type, the Windows error code and the message, so a failure in the report names
    /// exactly what Windows refused instead of only its sentence.
    /// </summary>
    public static string Describe(Exception ex) =>
        $"{ex.GetType().Name} 0x{ex.HResult:X8}: {ex.Message}";

    public static string SerializeRequest(HelperRequest request) => JsonSerializer.Serialize(request, Options);

    public static string SerializeEnvelope(HelperEnvelope envelope) => JsonSerializer.Serialize(envelope, Options);

    public static string SerializeReply(HelperReply reply) => JsonSerializer.Serialize(reply, Options);

    public static HelperRequest? ParseRequest(string body) => Parse<HelperRequest>(body);

    public static HelperReply? ParseReply(string body) => Parse<HelperReply>(body);

    public static HelperEnvelope? ParseEnvelope(string json) => Parse<HelperEnvelope>(json);

    private static T? Parse<T>(string json) where T : class
    {
        try
        {
            return string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<T>(json, Options);
        }
        catch (Exception ex)
        {
            Log.Warn($"Helper: could not read a message ({ex.Message})");
            return null;
        }
    }

    /// <summary>Length-prefixed frames, so neither side has to guess where a message ends.</summary>
    public static void WriteFrame(Stream stream, string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        var header = BitConverter.GetBytes(bytes.Length);
        stream.Write(header, 0, header.Length);
        stream.Write(bytes, 0, bytes.Length);
        stream.Flush();
    }

    public static string? ReadFrame(Stream stream)
    {
        var header = new byte[4];
        if (!ReadExactly(stream, header, header.Length)) return null;
        var length = BitConverter.ToInt32(header, 0);
        if (length <= 0 || length > MaxMessage) return null;

        var body = new byte[length];
        if (!ReadExactly(stream, body, body.Length)) return null;
        return Encoding.UTF8.GetString(body);
    }

    private static bool ReadExactly(Stream stream, byte[] buffer, int count)
    {
        var read = 0;
        while (read < count)
        {
            var got = stream.Read(buffer, read, count - read);
            if (got <= 0) return false;
            read += got;
        }

        return true;
    }
}
