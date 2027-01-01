namespace Bdaey.Api.Onboarding;

/// <summary>
/// What a coupon may be, in one place, so the screen, the API and the tests all refuse the
/// same things with the same words. The messages are shown to the administrator as they are:
/// a person reads them, not a log.
/// </summary>
public static class CouponRules
{
    public const int MinDiscountPercent = 1;

    public const int MaxDiscountPercent = 100;

    public const int MinUses = 1;

    public const int MaxUses = 10000;

    public const int MinCodeLength = 3;

    public const int MaxCodeLength = 40;

    /// <summary>How long a coupon may run. Two years is generous; ten is a typo.</summary>
    public const int MaxDaysAhead = 730;

    public const string PercentMessage = "The discount has to be a whole number from 1 to 100.";

    public const string UsesMessage = "A coupon has to be usable at least once, and at most 10000 times.";

    public const string ExpiryMessage = "Choose the last day the coupon works: today or later, within two years.";

    public const string CodeMessage = "A code is 3 to 40 characters: letters, digits and dashes.";

    // The refusals below are read by the person filling the signup form, which is in Arabic,
    // the same as the storefront. The rules above are read by the administrator issuing a
    // coupon, which is the platform's English screen.
    public const string UnknownMessage = "الكود ده مش معروف عندنا. راجعه معانا تاني.";

    public const string UsedUpMessage = "الكود ده استعمل حدوده. كلمنا وهنبعتلك واحد جديد.";

    public const string ExpiredMessage = "الكود ده انتهت مدته. كلمنا وهنبعتلك واحد جديد.";

    /// <summary>A code as it is stored: no spaces, upper case, so it is typed either way.</summary>
    public static string NormalizeCode(string? code) =>
        (code ?? string.Empty).Trim().ToUpperInvariant();

    public static bool IsValidPercent(int percent) =>
        percent is >= MinDiscountPercent and <= MaxDiscountPercent;

    public static bool IsValidUses(int uses) => uses is >= MinUses and <= MaxUses;

    /// <summary>Letters, digits and dashes, and a length a person can retype from a card.</summary>
    public static bool IsValidCode(string normalizedCode) =>
        normalizedCode.Length is >= MinCodeLength and <= MaxCodeLength &&
        normalizedCode.All(c => char.IsAsciiLetterOrDigit(c) || c == '-');

    public static bool IsValidExpiry(DateOnly expiresOn, DateOnly today) =>
        expiresOn >= today && expiresOn <= today.AddDays(MaxDaysAhead);

    /// <summary>
    /// A code nobody has to spell out: four letters and four digits in two groups, from a
    /// generator that cannot produce the confusable pairs (no O/0, no I/1).
    /// </summary>
    public static string GenerateCode()
    {
        const string letters = "ABCDEFGHJKLMNPQRSTUVWXYZ";
        const string digits = "23456789";

        Span<char> buffer = stackalloc char[9];
        buffer[4] = '-';

        for (var i = 0; i < 2; i++)
        {
            buffer[i] = letters[Random.Shared.Next(letters.Length)];
        }

        for (var i = 2; i < 4; i++)
        {
            buffer[i] = digits[Random.Shared.Next(digits.Length)];
        }

        for (var i = 5; i < 9; i++)
        {
            buffer[i] = i < 7
                ? letters[Random.Shared.Next(letters.Length)]
                : digits[Random.Shared.Next(digits.Length)];
        }

        return new string(buffer);
    }

    /// <summary>The state a list shows, worked out from the row itself.</summary>
    public static string StateOf(int usedCount, int maxUses, DateOnly expiresOn, DateOnly today)
    {
        if (usedCount >= maxUses)
        {
            return "used_up";
        }

        return expiresOn < today ? "expired" : "active";
    }
}
