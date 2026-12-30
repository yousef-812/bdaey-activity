using Bdaey.Api.Storefront;
using Xunit;

namespace Bdaey.Api.Tests.Storefront;

/// <summary>
/// Every block of a shop's face is optional, and the rules refuse rather than repair: a banner
/// line that is too long is the owner's sentence, so it comes back with a reason instead of being
/// trimmed without telling them. A shop that sends nothing is valid, which is what lets the
/// storefront render a plain page for a shop that has set nothing yet.
/// </summary>
public sealed class StoreFaceRulesTests
{
    private static StoreFaceInput Face(
        AnnouncementInput? announcement = null,
        HeroInput? hero = null,
        EditorialInput? editorial = null,
        TrustInput? trust = null,
        SocialInput? social = null,
        DeliveryInput? delivery = null) =>
        new(announcement, hero, editorial, trust, social, delivery);

    [Fact]
    public void A_shop_that_sets_nothing_is_valid()
    {
        Assert.Empty(StoreFaceRules.Validate(Face()));
    }

    [Fact]
    public void An_empty_block_is_valid()
    {
        var refusals = StoreFaceRules.Validate(Face(
            new AnnouncementInput(null, false),
            new HeroInput(null, null, null, null),
            new EditorialInput(null, null, null),
            new TrustInput(new List<string>()),
            new SocialInput(null),
            new DeliveryInput(null)));

        Assert.Empty(refusals);
    }

    [Fact]
    public void An_announcement_over_the_limit_is_refused_with_the_limit()
    {
        var refusals = StoreFaceRules.Validate(Face(
            new AnnouncementInput(new string('ا', StoreFaceRules.AnnouncementTextMax + 1), true)));

        Assert.Single(refusals);
        Assert.Contains(StoreFaceRules.AnnouncementTextMax.ToString(), refusals[0]);
    }

    [Fact]
    public void An_announcement_is_text_and_not_html()
    {
        var refusals = StoreFaceRules.Validate(Face(new AnnouncementInput("<b>خصم</b>", true)));

        Assert.Single(refusals);
        Assert.Contains("not HTML", refusals[0]);
    }

    [Fact]
    public void An_announcement_with_text_says_whether_it_is_enabled()
    {
        var refusals = StoreFaceRules.Validate(Face(new AnnouncementInput("خصم ٢٠٪", null)));

        Assert.Single(refusals);
        Assert.Contains("enabled", refusals[0]);
    }

    [Fact]
    public void A_hero_line_over_the_limit_is_refused()
    {
        var refusals = StoreFaceRules.Validate(Face(
            hero: new HeroInput(null, new string('ا', StoreFaceRules.HeroLineMax + 1), null, null)));

        Assert.Single(refusals);
        Assert.Contains(StoreFaceRules.HeroLineMax.ToString(), refusals[0]);
    }

    [Fact]
    public void A_hero_button_with_a_label_and_no_link_is_refused()
    {
        var refusals = StoreFaceRules.Validate(Face(
            hero: new HeroInput(null, "وصل حديثًا", "تسوق الآن", "  ")));

        Assert.Single(refusals);
        Assert.Contains("needs a link", refusals[0]);
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("//elsewhere.example")]
    [InlineData("http://insecure.example")]
    public void A_hero_button_link_must_stay_inside_the_shop_or_be_https(string href)
    {
        var refusals = StoreFaceRules.Validate(Face(
            hero: new HeroInput(null, null, "تسوق", href)));

        Assert.Single(refusals);
        Assert.Contains("must start with", refusals[0]);
    }

    [Theory]
    [InlineData("/shop")]
    [InlineData("/shop?sort=new")]
    [InlineData("https://example.com/collection")]
    public void A_safe_hero_button_link_is_accepted(string href)
    {
        Assert.True(StoreFaceRules.IsSafeHref(href));
        Assert.Empty(StoreFaceRules.Validate(Face(hero: new HeroInput(null, null, "تسوق", href))));
    }

    [Fact]
    public void An_editorial_body_over_the_limit_is_refused()
    {
        var refusals = StoreFaceRules.Validate(Face(
            editorial: new EditorialInput(null, "قصتنا", new string('ا', StoreFaceRules.EditorialBodyMax + 1))));

        Assert.Single(refusals);
        Assert.Contains(StoreFaceRules.EditorialBodyMax.ToString(), refusals[0]);
    }

    [Fact]
    public void The_trust_strip_carries_at_most_four_lines()
    {
        var refusals = StoreFaceRules.Validate(Face(
            trust: new TrustInput(new List<string> { "توصيل", "استبدال", "واتساب", "دفع", "خامس" })));

        Assert.Single(refusals);
        Assert.Contains(StoreFaceRules.TrustLinesMax.ToString(), refusals[0]);
    }

    [Fact]
    public void A_trust_line_over_the_limit_is_refused()
    {
        var refusals = StoreFaceRules.Validate(Face(
            trust: new TrustInput(new List<string> { new string('ا', StoreFaceRules.TrustLineMax + 1) })));

        Assert.Single(refusals);
        Assert.Contains(StoreFaceRules.TrustLineMax.ToString(), refusals[0]);
    }

    [Fact]
    public void An_instagram_handle_carries_no_at_sign()
    {
        var refusals = StoreFaceRules.Validate(Face(social: new SocialInput("@bdaey")));

        Assert.Single(refusals);
        Assert.Contains("handle", refusals[0]);
    }

    [Fact]
    public void An_instagram_handle_is_not_a_link()
    {
        var refusals = StoreFaceRules.Validate(Face(social: new SocialInput("https://instagram.com/bdaey")));

        Assert.NotEmpty(refusals);
    }

    [Fact]
    public void A_plain_instagram_handle_is_accepted()
    {
        Assert.Empty(StoreFaceRules.Validate(Face(social: new SocialInput("bdaey.shop"))));
    }

    [Fact]
    public void The_delivery_line_over_the_limit_is_refused()
    {
        var refusals = StoreFaceRules.Validate(Face(
            delivery: new DeliveryInput(new string('ا', StoreFaceRules.DeliveryEstimateMax + 1))));

        Assert.Single(refusals);
        Assert.Contains(StoreFaceRules.DeliveryEstimateMax.ToString(), refusals[0]);
    }

    [Fact]
    public void Every_refusal_in_a_bad_document_is_reported_together()
    {
        var refusals = StoreFaceRules.Validate(Face(
            announcement: new AnnouncementInput(new string('ا', StoreFaceRules.AnnouncementTextMax + 1), true),
            social: new SocialInput("@bdaey"),
            delivery: new DeliveryInput(new string('ا', StoreFaceRules.DeliveryEstimateMax + 1))));

        Assert.Equal(3, refusals.Count);
    }
}
