namespace MatboHub.Services;

/// <summary>How far the catalog in hand can be trusted, in the order it is earned.</summary>
public enum CatalogTrust
{
    /// <summary>Nothing has been read yet.</summary>
    None,

    /// <summary>The official catalog, and its signature checked against the built-in key.</summary>
    OfficialSigned,

    /// <summary>The official catalog from a build that carries no key yet.</summary>
    OfficialUnsigned,

    /// <summary>An address the person typed. Trusted by its checksums only, and said so.</summary>
    Pasted,

    /// <summary>The official catalog failed its check, so the last verified copy is in use.</summary>
    Unverified
}

public static class CatalogTrustText
{
    public static string Title(CatalogTrust trust) => trust switch
    {
        CatalogTrust.OfficialSigned => Localization.T("catalog.trust.signed"),
        CatalogTrust.OfficialUnsigned => Localization.T("catalog.trust.unsigned"),
        CatalogTrust.Pasted => Localization.T("catalog.trust.pasted"),
        CatalogTrust.Unverified => Localization.T("catalog.trust.unverified"),
        _ => ""
    };
}
