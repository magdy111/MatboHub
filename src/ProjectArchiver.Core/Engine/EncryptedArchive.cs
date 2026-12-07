using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace ProjectArchiver.Core;

/// <summary>
/// The optional outer wrapper. An ordinary .pa.zip, encrypted whole, inside a container that says
/// what it is: the plain format stays the default and stays the one the Mac app reads, and an
/// encrypted archive is a different file, not a different zip.
///
/// Layout, all integers little-endian, written in docs/encrypted-archive-format.md:
///
///   0    8   magic "PAENC1\r\n"
///   8    1   version (1)
///   9    1   key derivation (1 = PBKDF2-HMAC-SHA256)
///   10   4   iterations
///   14  16   salt
///   30   8   nonce base
///   38   8   chunk size in bytes
///   46   8   payload length in bytes (the plain zip)
///   54  ...  chunks: AES-256-GCM, each followed by its 16-byte tag
///   end      a terminator chunk of zero length, so a container with its tail cut off does not
///            open as a shorter archive
///
/// The header is authenticated as associated data, so a changed iteration count or a swapped salt
/// fails to open rather than quietly changing the key.
/// </summary>
public static class EncryptedArchive
{
    public static readonly byte[] Magic = { 0x50, 0x41, 0x45, 0x4E, 0x43, 0x31, 0x0D, 0x0A };
    public const byte Version = 1;
    public const byte KdfPbkdf2Sha256 = 1;
    public const int SaltLength = 16;
    public const int NonceBaseLength = 8;
    public const int NonceLength = 12;
    public const int TagLength = 16;
    public const int HeaderLength = 54;
    public const int DefaultIterations = 600_000;
    public const int ChunkSize = 1024 * 1024;

    public static bool IsEncrypted(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            var head = new byte[Magic.Length];
            if (stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false) < head.Length) return false;
            return head.AsSpan().SequenceEqual(Magic);
        }
        catch { return false; }
    }

    public static async Task EncryptAsync(
        string plainPath, string outPath, string password,
        int iterations = DefaultIterations,
        Action<long, long>? progress = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(password))
            throw new ArchiveException("PASSWORD_REQUIRED", "PASSWORD_REQUIRED");

        var salt = RandomNumberGenerator.GetBytes(SaltLength);
        var nonceBase = RandomNumberGenerator.GetBytes(NonceBaseLength);
        long plainLength = new FileInfo(plainPath).Length;

        var header = new byte[HeaderLength];
        Magic.CopyTo(header, 0);
        header[8] = Version;
        header[9] = KdfPbkdf2Sha256;
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(10), (uint)iterations);
        salt.CopyTo(header, 14);
        nonceBase.CopyTo(header, 30);
        BinaryPrimitives.WriteUInt64LittleEndian(header.AsSpan(38), (ulong)ChunkSize);
        BinaryPrimitives.WriteUInt64LittleEndian(header.AsSpan(46), (ulong)plainLength);

        using var key = new AesGcm(Derive(password, salt, (int)iterations), TagLength);
        await using var input = new FileStream(plainPath, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, true);
        await using var output = new FileStream(outPath, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, true);
        await output.WriteAsync(header, ct);

        var buffer = new byte[ChunkSize];
        var tag = new byte[TagLength];
        long done = 0;
        uint counter = 0;

        while (done < plainLength)
        {
            int want = (int)Math.Min(ChunkSize, plainLength - done);
            int got = await input.ReadAtLeastAsync(buffer.AsMemory(0, want), want, throwOnEndOfStream: false, ct);
            if (got <= 0) break;

            var cipher = new byte[got];
            key.Encrypt(Nonce(nonceBase, counter), buffer.AsSpan(0, got), cipher, tag, header);
            await output.WriteAsync(cipher, ct);
            await output.WriteAsync(tag, ct);

            done += got;
            counter++;
            progress?.Invoke(done, plainLength);
        }

        var endTag = new byte[TagLength];
        key.Encrypt(Nonce(nonceBase, counter), ReadOnlySpan<byte>.Empty, Span<byte>.Empty, endTag, header);
        await output.WriteAsync(endTag, ct);
    }

    public static async Task DecryptAsync(
        string encryptedPath, string outPath, string password,
        Action<long, long>? progress = null,
        CancellationToken ct = default)
    {
        await using var input = new FileStream(encryptedPath, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, true);

        var header = new byte[HeaderLength];
        if (await input.ReadAtLeastAsync(header, HeaderLength, throwOnEndOfStream: false, ct) < HeaderLength)
            throw Corrupt();

        if (!header.AsSpan(0, Magic.Length).SequenceEqual(Magic) || header[8] != Version || header[9] != KdfPbkdf2Sha256)
            throw new ArchiveException("NOT_ENCRYPTED", "NOT_ENCRYPTED");

        uint iterations = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(10));
        var salt = header.AsSpan(14, SaltLength).ToArray();
        var nonceBase = header.AsSpan(30, NonceBaseLength).ToArray();
        long chunkSize = (long)BinaryPrimitives.ReadUInt64LittleEndian(header.AsSpan(38));
        long plainLength = (long)BinaryPrimitives.ReadUInt64LittleEndian(header.AsSpan(46));

        if (iterations < 100_000 || iterations > 20_000_000) throw Corrupt();
        if (chunkSize <= 0 || chunkSize > 64L * 1024 * 1024) throw Corrupt();

        using var key = new AesGcm(Derive(password, salt, (int)iterations), TagLength);
        await using var output = new FileStream(outPath, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, true);

        var buffer = new byte[chunkSize + TagLength];
        long done = 0;
        uint counter = 0;

        while (done < plainLength)
        {
            int want = (int)Math.Min(chunkSize, plainLength - done);
            int need = want + TagLength;
            if (await input.ReadAtLeastAsync(buffer.AsMemory(0, need), need, throwOnEndOfStream: false, ct) < need)
                throw Corrupt();

            var plain = new byte[want];
            try { key.Decrypt(Nonce(nonceBase, counter), buffer.AsSpan(0, want), buffer.AsSpan(want, TagLength), plain, header); }
            catch (CryptographicException) { throw WrongPassword(); }

            await output.WriteAsync(plain, ct);
            done += want;
            counter++;
            progress?.Invoke(done, plainLength);
        }

        var endTag = new byte[TagLength];
        if (await input.ReadAtLeastAsync(endTag, TagLength, throwOnEndOfStream: false, ct) < TagLength)
            throw Corrupt();

        try { key.Decrypt(Nonce(nonceBase, counter), ReadOnlySpan<byte>.Empty, endTag, Span<byte>.Empty, header); }
        catch (CryptographicException) { throw Corrupt(); }
    }

    private static byte[] Derive(string password, byte[] salt, int iterations) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, iterations, HashAlgorithmName.SHA256, 32);

    private static byte[] Nonce(byte[] baseNonce, uint counter)
    {
        var nonce = new byte[NonceLength];
        baseNonce.CopyTo(nonce, 0);
        BinaryPrimitives.WriteUInt32BigEndian(nonce.AsSpan(NonceBaseLength), counter);
        return nonce;
    }

    private static ArchiveException Corrupt() =>
        new("CORRUPT", "The archive is damaged, or it was not written by this app.");

    private static ArchiveException WrongPassword() =>
        new("PASSWORD_WRONG", "That password does not open this archive, or the file is damaged.");
}
