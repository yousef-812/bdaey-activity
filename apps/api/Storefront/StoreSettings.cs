using System.Text.Json;
using System.Text.Json.Serialization;

namespace Bdaey.Api.Storefront;

// ---- the parts of a shop's face that are not a colour ----
// Every block here is optional, and a shop that sets none of them still gets a page that works:
// the storefront renders a section only when its block carries something to render. Nothing here
// can hold a price, a cost or a stock count, so a settings document can never become the shop's
// business by accident.

/// <summary>One line across the top of the shop, which a guest may dismiss.</summary>
public sealed record AnnouncementSettings(string? Text, bool Enabled)
{
    public static readonly AnnouncementSettings Empty = new(null, false);
}

/// <summary>The band at the top of the home page. An image, a line, or both; a button is optional.</summary>
/// <param name="ImageUrl">
/// The address the browser loads, worked out by the server from <paramref name="ImageKey"/>. The
/// client renders this and never builds a path of its own, so the day the uploader changes how a
/// key maps to a URL, nothing on the page has to know.
/// </param>
public sealed record HeroSettings(string? ImageKey, string? Line, string? ButtonLabel, string? ButtonHref, string? ImageUrl = null)
{
    public static readonly HeroSettings Empty = new(null, null, null, null);
}

/// <summary>The band that gives a small catalogue a reason to exist.</summary>
public sealed record EditorialSettings(string? ImageKey, string? Heading, string? Body, string? ImageUrl = null)
{
    public static readonly EditorialSettings Empty = new(null, null, null);
}

/// <summary>Copy-only promises: delivery, exchange, WhatsApp. Never images.</summary>
public sealed record TrustSettings(List<string> Lines)
{
    public static readonly TrustSettings Empty = new(new List<string>());
}

/// <summary>Where else the shop lives. WhatsApp is the profile's; Instagram is this document's.</summary>
public sealed record SocialSettings(string? Instagram)
{
    public static readonly SocialSettings Empty = new((string?)null);
}

/// <summary>The delivery promise the product page shows above the image. Copy, not a computed fee.</summary>
public sealed record DeliverySettings(string? Estimate)
{
    public static readonly DeliverySettings Empty = new((string?)null);
}

/// <summary>Every block at once, as a guest or the dashboard reads it.</summary>
public sealed record StoreFaceView(
    AnnouncementSettings Announcement,
    HeroSettings Hero,
    EditorialSettings Editorial,
    TrustSettings Trust,
    SocialSettings Social,
    DeliverySettings Delivery)
{
    public static readonly StoreFaceView Empty = new(
        AnnouncementSettings.Empty,
        HeroSettings.Empty,
        EditorialSettings.Empty,
        TrustSettings.Empty,
        SocialSettings.Empty,
        DeliverySettings.Empty);
}

/// <summary>What a shop sends to change its face. A null block leaves that block alone.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record StoreFaceInput(
    AnnouncementInput? Announcement,
    HeroInput? Hero,
    EditorialInput? Editorial,
    TrustInput? Trust,
    SocialInput? Social,
    DeliveryInput? Delivery);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AnnouncementInput(string? Text, bool? Enabled);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record HeroInput(string? ImageKey, string? Line, string? ButtonLabel, string? ButtonHref);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record EditorialInput(string? ImageKey, string? Heading, string? Body);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record TrustInput(List<string>? Lines);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SocialInput(string? Instagram);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record DeliveryInput(string? Estimate);

/// <summary>
/// What a settings document may say. Every rule here refuses rather than repairs, for the same
/// reason the palette refuses a clashing pair: a silently trimmed banner line is the owner's
/// sentence changed without telling them.
/// </summary>
public static class StoreFaceRules
{
    public const int AnnouncementTextMax = 120;
    public const int HeroLineMax = 80;
    public const int HeroButtonLabelMax = 24;
    public const int EditorialHeadingMax = 80;
    public const int EditorialBodyMax = 600;
    public const int TrustLineMax = 60;
    public const int TrustLinesMax = 4;
    public const int DeliveryEstimateMax = 120;
    public const int InstagramMax = 30;

    /// <summary>The refusals for one document, in the order a person would fix them.</summary>
    public static List<string> Validate(StoreFaceInput input)
    {
        var refusals = new List<string>();

        if (input.Announcement is { } announcement)
        {
            if (announcement.Text is { } text)
            {
                if (text.Length > AnnouncementTextMax)
                {
                    refusals.Add($"the announcement is at most {AnnouncementTextMax} characters");
                }

                if (text.Contains('<') || text.Contains('>'))
                {
                    refusals.Add("the announcement is text, not HTML");
                }

                if (announcement.Enabled is null)
                {
                    refusals.Add("an announcement with text must say whether it is enabled");
                }
            }
        }

        if (input.Hero is { } hero)
        {
            if (hero.Line is { } line)
            {
                if (line.Length > HeroLineMax)
                {
                    refusals.Add($"the hero line is at most {HeroLineMax} characters");
                }

                if (line.Contains('<') || line.Contains('>'))
                {
                    refusals.Add("the hero line is text, not HTML");
                }
            }

            if (hero.ButtonLabel is { } label && label.Length > HeroButtonLabelMax)
            {
                refusals.Add($"a hero button is at most {HeroButtonLabelMax} characters");
            }

            // A button with a label and nowhere to go is a dead control on the shop's most
            // prominent element, so the two are refused together rather than rendered together.
            if (hero.ButtonLabel is { Length: > 0 } && string.IsNullOrWhiteSpace(hero.ButtonHref))
            {
                refusals.Add("a hero button needs a link");
            }

            // Whitespace is not a link: it is the same as no link, and is refused by the rule above
            // rather than twice.
            if (hero.ButtonHref is { Length: > 0 } href && !string.IsNullOrWhiteSpace(href) && !IsSafeHref(href))
            {
                refusals.Add("a hero button link must start with / or https://");
            }
        }

        if (input.Editorial is { } editorial)
        {
            if (editorial.Heading is { } heading)
            {
                if (heading.Length > EditorialHeadingMax)
                {
                    refusals.Add($"the editorial heading is at most {EditorialHeadingMax} characters");
                }

                if (heading.Contains('<') || heading.Contains('>'))
                {
                    refusals.Add("the editorial heading is text, not HTML");
                }
            }

            if (editorial.Body is { } body)
            {
                if (body.Length > EditorialBodyMax)
                {
                    refusals.Add($"the editorial body is at most {EditorialBodyMax} characters");
                }

                if (body.Contains('<') || body.Contains('>'))
                {
                    refusals.Add("the editorial body is text, not HTML");
                }
            }
        }

        if (input.Trust is { } trust && trust.Lines is { } lines)
        {
            if (lines.Count > TrustLinesMax)
            {
                refusals.Add($"the trust strip carries at most {TrustLinesMax} lines");
            }

            if (lines.Any(line => line.Length > TrustLineMax))
            {
                refusals.Add($"a trust line is at most {TrustLineMax} characters");
            }

            if (lines.Any(line => line.Contains('<') || line.Contains('>')))
            {
                refusals.Add("the trust strip is text, not HTML");
            }
        }

        if (input.Social is { } social && social.Instagram is { Length: > 0 } instagram)
        {
            if (instagram.Length > InstagramMax)
            {
                refusals.Add($"an Instagram handle is at most {InstagramMax} characters");
            }

            if (!instagram.All(character => char.IsLetterOrDigit(character) || character is '.' or '_'))
            {
                refusals.Add("an Instagram handle carries no @ and no link, only the handle");
            }
        }

        if (input.Delivery is { } delivery && delivery.Estimate is { } estimate)
        {
            if (estimate.Length > DeliveryEstimateMax)
            {
                refusals.Add($"the delivery line is at most {DeliveryEstimateMax} characters");
            }

            if (estimate.Contains('<') || estimate.Contains('>'))
            {
                refusals.Add("the delivery line is text, not HTML");
            }
        }

        return refusals;
    }

    /// <summary>A link is either a path inside this shop or an absolute https address.</summary>
    public static bool IsSafeHref(string href) =>
        href.StartsWith('/') && !href.StartsWith("//") || href.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
}
