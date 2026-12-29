using System.Text.Json;
using Bdaey.Api.Storefront;
using Xunit;

namespace Bdaey.Api.Tests.Storefront;

/// <summary>
/// The palette a shop picks is stored as it is and rendered as it is. Nothing is corrected on the
/// way to the screen: a combination that would not read is refused when it is saved, with the pair
/// and the ratio named, so the owner fixes it while they are still choosing. The one value that is
/// not theirs to pick is the button text, which is black or white by the button colour's own
/// luminance.
/// </summary>
public sealed class StorePaletteTests
{
    private static JsonElement Colors(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private static double Contrast(string first, string second)
    {
        var a = Luminance(first);
        var b = Luminance(second);
        var lighter = Math.Max(a, b);
        var darker = Math.Min(a, b);
        return (lighter + 0.05) / (darker + 0.05);
    }

    private static double Luminance(string hex)
    {
        var packed = Convert.ToInt32(hex.TrimStart('#'), 16);
        var channels = new[]
        {
            ((packed >> 16) & 0xFF) / 255.0,
            ((packed >> 8) & 0xFF) / 255.0,
            (packed & 0xFF) / 255.0,
        };

        var linear = channels.Select(channel =>
            channel <= 0.03928 ? channel / 12.92 : Math.Pow((channel + 0.055) / 1.055, 2.4)).ToArray();

        return (0.2126 * linear[0]) + (0.7152 * linear[1]) + (0.0722 * linear[2]);
    }

    [Fact]
    public void A_Light_Primary_Gets_Dark_Button_Text()
    {
        var palette = StorePalette.From(Colors("""
            { "primary": "#f7e07a" }
            """));

        Assert.Equal("#000000", palette.OnPrimary);
        Assert.True(Contrast(palette.OnPrimary, palette.Primary) >= 4.5);
    }

    [Fact]
    public void A_Dark_Primary_Gets_Light_Button_Text()
    {
        var palette = StorePalette.From(Colors("""
            { "primary": "#101010" }
            """));

        Assert.Equal("#ffffff", palette.OnPrimary);
        Assert.True(Contrast(palette.OnPrimary, palette.Primary) >= 4.5);
    }

    [Fact]
    public void The_Owners_Colours_Come_Through_Untouched()
    {
        var palette = StorePalette.From(Colors("""
            { "primary": "#8a4b2a", "background": "#f6efe4", "surface": "#fffaf2", "text": "#2a2320", "muted": "#6b5f56" }
            """));

        Assert.Equal("#8a4b2a", palette.Primary);
        Assert.Equal("#f6efe4", palette.Background);
        Assert.Equal("#fffaf2", palette.Surface);
        Assert.Equal("#2a2320", palette.Text);
        Assert.Equal("#6b5f56", palette.Muted);
    }

    [Fact]
    public void A_Palette_That_Reads_Is_Accepted()
    {
        Assert.Null(StorePalette.Validate(Colors("""
            { "primary": "#1f6f4a", "background": "#faf9f7", "surface": "#ffffff", "text": "#1b1b1b", "muted": "#5c5c5c" }
            """)));
    }

    [Fact]
    public void Text_That_Is_Too_Close_To_The_Background_Is_Refused_With_The_Pair_And_The_Ratio()
    {
        var refusal = StorePalette.Validate(Colors("""
            { "background": "#f4f4f0", "text": "#e8e8e2" }
            """));

        Assert.NotNull(refusal);
        Assert.Contains("#e8e8e2", refusal);
        Assert.Contains("#f4f4f0", refusal);
        Assert.Contains("4.5:1", refusal);
    }

    [Fact]
    public void Muted_Text_That_Is_Too_Close_Is_Refused()
    {
        var refusal = StorePalette.Validate(Colors("""
            { "background": "#ffffff", "muted": "#f0f0f0" }
            """));

        Assert.NotNull(refusal);
        Assert.Contains("#f0f0f0", refusal);
        Assert.Contains("secondary", refusal);
    }

    [Fact]
    public void A_Surface_That_Matches_The_Background_Is_Refused()
    {
        var refusal = StorePalette.Validate(Colors("""
            { "background": "#ffffff", "surface": "#fefefe" }
            """));

        Assert.NotNull(refusal);
        Assert.Contains("cards", refusal);
    }

    [Fact]
    public void An_Empty_Document_Is_Accepted_And_Renders_The_Defaults()
    {
        Assert.Null(StorePalette.Validate(Colors("{}")));
        Assert.Equal(StorePalette.Default, StorePalette.From(null));
        Assert.Equal(StorePalette.Default, StorePalette.From(Colors("{}")));
    }
}
