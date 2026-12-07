using System;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace MatboHub.Services;

/// <summary>
/// The half of the signing key the Hub carries, and the check that uses it.
///
/// The private half never exists here: it lives in the release pipeline as a secret and signs
/// the catalog file. The public half is embedded at build time from assets/catalog-public-key.pem.
/// An empty file is a real state, not a broken one: until the secret exists nothing is signed,
/// the Hub says so plainly, and everything else works on the checksum path.
/// </summary>
public static class CatalogKey
{
    private const string Resource = "MatboHub.catalog-public-key.pem";

    private static string? _pem;
    private static bool _read;

    /// <summary>The public key, or empty when this build carries none.</summary>
    public static string Pem()
    {
        if (_read) return _pem ?? "";
        _read = true;
        try
        {
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(Resource);
            if (stream is not null)
            {
                using var reader = new StreamReader(stream, Encoding.UTF8);
                _pem = reader.ReadToEnd().Trim();
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Catalog: the built-in key could not be read ({ex.Message})");
        }

        return _pem ?? "";
    }

    public static bool IsConfigured => Pem().Length > 0;

    /// <summary>
    /// True only when the signature is over these exact bytes. Anything else, a wrong key, a
    /// truncated file or a mangled signature, answers false and is never treated as a pass.
    /// </summary>
    public static bool Verify(byte[] bytes, string signatureBase64)
    {
        if (bytes.Length == 0 || string.IsNullOrWhiteSpace(signatureBase64)) return false;

        try
        {
            var signature = Convert.FromBase64String(signatureBase64.Trim());
            using var rsa = RSA.Create();
            rsa.ImportFromPem(Pem());
            return rsa.VerifyData(bytes, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        }
        catch (Exception ex)
        {
            Log.Warn($"Catalog: the signature could not be checked ({ex.Message})");
            return false;
        }
    }
}
