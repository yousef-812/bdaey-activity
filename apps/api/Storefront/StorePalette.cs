using System.Text.Json;

namespace Bdaey.Api.Storefront;

/// <summary>
/// The shop's colours, as the storefront renders them.
///
/// What the owner picks is stored unchanged in <c>store_profile.colors</c> and rendered unchanged:
/// the shop never sees a colour it did not choose. The one value that is not theirs to pick is the
/// button text, because that is the legibility of their own choice rather than a choice, so
/// <see cref="OnPrimary"/> is black or white by the primary's luminance.
///
/// A palette that would not read is refused when it is saved (see <see cref="StorePalette.Validate"/>),
/// not corrected on the way to the screen: the owner is told which two colours clash and what the
/// pair needs, while they are still choosing.
/// </summary>
public sealed record StorePaletteView(
    string Primary,
    string OnPrimary,
    string Background,
    string Surface,
    string Text,
    string Muted);

/// <summary>How a picked palette is checked, and what the storefront renders from it.</summary>
public static class StorePalette
{
    /// <summary>
    /// What every shop that has never touched the setting sees. Deliberate on purpose: a shop's
    /// first day is this palette, so it cannot look like a placeholder.
    /// </summary>
    public static readonly StorePaletteView Default = new(
        Primary: "#1f6f4a",
        OnPrimary: "#ffffff",
        Background: "#faf9f7",
        Surface: "#ffffff",
        Text: "#1b1b1b",
        Muted: "#5c5c5c");

    /// <summary>The contrast body and muted text must reach against the background.</summary>
    public const double BodyContrast = 4.5;

    /// <summary>
    /// How close a surface may get to the background before the two stop reading as separate
    /// planes. Deliberately small: a card and a page are allowed to be near neighbours (the
    /// default palette's white on off-white is 1.05), and only a pair that is the same colour is
    /// refused.
    /// </summary>
    public const double SurfaceContrast = 1.02;

    /// <summary>
    /// The palette to render: the owner's values as they are, with the button text computed.
    /// Anything missing or unreadable falls back to the default for that one token rather than
    /// failing the page.
    /// </summary>
    public static StorePaletteView From(JsonElement? colors)
    {
        var primary = Token(colors, "primary") ?? Default.Primary;

        return new StorePaletteView(
            Primary: primary,
            OnPrimary: ReadableOn(primary),
            Background: Token(colors, "background") ?? Default.Background,
            Surface: Token(colors, "surface") ?? Default.Surface,
            Text: Token(colors, "text") ?? Default.Text,
            Muted: Token(colors, "muted") ?? Default.Muted);
    }

    /// <summary>
    /// Whether a shop may save this palette. A null refusal means it may.
    ///
    /// The message names the two colours that clash, the ratio they reach and the ratio they need,
    /// because "invalid" tells an owner nothing they can act on. Colours that are absent are not
    /// checked: a shop that has only picked an accent keeps the defaults for the rest.
    /// </summary>
    public static string? Validate(JsonElement? colors)
    {
        if (colors is not { ValueKind: JsonValueKind.Object } document)
        {
            return null;
        }

        var background = Token(document, "background") ?? Default.Background;
        var surface = Token(document, "surface") ?? Default.Surface;
        var text = Token(document, "text") ?? Default.Text;
        var muted = Token(document, "muted") ?? Default.Muted;

        var textContrast = Contrast(text, background);
        if (textContrast < BodyContrast)
        {
            return $"text {text} on background {background} reaches {textContrast:0.0}:1, and body text needs at least {BodyContrast:0.0}:1. Pick a darker text colour, or a background it reads on.";
        }

        var mutedContrast = Contrast(muted, background);
        if (mutedContrast < BodyContrast)
        {
            return $"muted text {muted} on background {background} reaches {mutedContrast:0.0}:1, and secondary text needs at least {BodyContrast:0.0}:1. Pick a darker muted colour, or a background it reads on.";
        }

        var surfaceContrast = Contrast(surface, background);
        if (surfaceContrast < SurfaceContrast)
        {
            return $"surface {surface} on background {background} is {surfaceContrast:0.00}:1, so cards would not read as cards. Move the surface away from the background, or the background away from the surface.";
        }

        return null;
    }

    private static string? Token(JsonElement? colors, string name)
    {
        if (colors is not { ValueKind: JsonValueKind.Object } document
            || !document.TryGetProperty(name, out var value)
            || value.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        var raw = value.GetString();
        return TryParse(raw, out _) ? Normalize(raw!) : null;
    }

    /// <summary>Black or white, whichever gives the better ratio on this colour.</summary>
    private static string ReadableOn(string background)
    {
        TryParse(background, out var colour);
        var luminance = Luminance(colour);

        var onWhite = Contrast(luminance, 1.0);
        var onBlack = Contrast(luminance, 0.0);
        return onWhite >= onBlack ? "#ffffff" : "#000000";
    }

    private readonly record struct Rgb(double R, double G, double B);

    private static bool TryParse(string? value, out Rgb colour)
    {
        colour = default;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var text = value.Trim().TrimStart('#');
        if (text.Length != 6
            || !int.TryParse(text, System.Globalization.NumberStyles.HexNumber, null, out var packed))
        {
            return false;
        }

        colour = new Rgb(
            ((packed >> 16) & 0xFF) / 255.0,
            ((packed >> 8) & 0xFF) / 255.0,
            (packed & 0xFF) / 255.0);
        return true;
    }

    private static string Normalize(string value) => $"#{value.Trim().TrimStart('#').ToLowerInvariant()}";

    /// <summary>The contrast between two hex colours, or 1.0 when either is unreadable.</summary>
    private static double Contrast(string first, string second) =>
        TryParse(first, out var a) && TryParse(second, out var b)
            ? Contrast(Luminance(a), Luminance(b))
            : 1.0;

    /// <summary>WCAG relative luminance.</summary>
    private static double Luminance(Rgb colour) =>
        (0.2126 * Linear(colour.R)) + (0.7152 * Linear(colour.G)) + (0.0722 * Linear(colour.B));

    private static double Linear(double channel) =>
        channel <= 0.03928 ? channel / 12.92 : Math.Pow((channel + 0.055) / 1.055, 2.4);

    private static double Contrast(double first, double second)
    {
        var lighter = Math.Max(first, second);
        var darker = Math.Min(first, second);
        return (lighter + 0.05) / (darker + 0.05);
    }
}
