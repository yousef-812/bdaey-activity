namespace Bdaey.Api.Onboarding;

/// <summary>
/// What a signup enquiry may be, in one place. The messages are what the form shows under the
/// field that was refused, so they are written for the person filling it in.
/// </summary>
public static class EnquiryRules
{
    public const int MaxShopNameLength = 120;

    public const int MaxOwnerNameLength = 120;

    public const int MinPhoneDigits = 8;

    public const int MaxPhoneDigits = 15;

    // The signup form is Arabic, like the storefront: these sentences are read by the person
    // filling it in, under the field that was refused.
    public const string ShopNameMessage = "قولنا اسم المحل.";

    public const string OwnerNameMessage = "قولنا اسمك، عشان نعرف نسأل عن مين.";

    public const string PhoneMessage =
        "رقم الموبايل شكله مش مظبوط. اكتبه بكود البلد، زي 01012345678 أو +201012345678.";

    /// <summary>
    /// A phone number as it is stored: digits, and a leading + when the person wrote one.
    /// Spaces, dashes and brackets are how people write numbers, not part of the number.
    /// </summary>
    public static string NormalizePhone(string? phone)
    {
        var trimmed = (phone ?? string.Empty).Trim();
        var international = trimmed.StartsWith('+');
        var digits = new string(trimmed.Where(char.IsAsciiDigit).ToArray());

        return digits.Length == 0 ? string.Empty : international ? $"+{digits}" : digits;
    }

    public static bool IsValidPhone(string normalizedPhone)
    {
        var digits = normalizedPhone.StartsWith('+') ? normalizedPhone[1..] : normalizedPhone;
        return digits.Length is >= MinPhoneDigits and <= MaxPhoneDigits && digits.All(char.IsAsciiDigit);
    }

    public static string? ValidateShopName(string? shopName) =>
        string.IsNullOrWhiteSpace(shopName) ? ShopNameMessage
        : shopName.Trim().Length > MaxShopNameLength ? "That shop name is too long."
        : null;

    public static string? ValidateOwnerName(string? ownerName) =>
        string.IsNullOrWhiteSpace(ownerName) ? OwnerNameMessage
        : ownerName.Trim().Length > MaxOwnerNameLength ? "That name is too long."
        : null;
}
