namespace MatboHub.Pages;

/// <summary>Which card the Home rows wear. The capture mode renders each one.</summary>
public enum CardStyle
{
    /// <summary>The card the Hub drew before the shelf treatment was chosen.</summary>
    Classic,

    /// <summary>A light paper plate: the icon is the brightest thing on the screen.</summary>
    Plate,

    /// <summary>A dark window with the icon standing in front of it.</summary>
    Window,

    /// <summary>A wide tile whose field is the colour of the app's own icon.</summary>
    Shelf
}

/// <summary>
/// The treatment the Home rows wear. The card itself is built by <see cref="AppCard"/>, which
/// reads this one value; the capture mode sets it before each shot so the treatments can still
/// be photographed side by side.
/// </summary>
public static class CardStyles
{
    /// <summary>The treatment the Home rows use. The capture mode sets it before each shot.</summary>
    public static CardStyle Current { get; set; } = CardStyle.Shelf;
}
