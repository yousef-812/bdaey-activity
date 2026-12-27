using System.Text.RegularExpressions;

namespace Bdaey.Api.Catalog;

/// <summary>
/// The rules a catalog row has to satisfy, in one place so the API and the import agree.
/// </summary>
public static partial class CatalogRules
{
    public const int MaxOptionsPerProduct = 3;

    public const int MaxImagesPerProduct = 8;

    public const int MaxImageBytes = 5 * 1024 * 1024;

    public const int MaxImportRows = 5000;

    public const int MaxNameLength = 200;

    public const int MaxSlugLength = 120;

    public const int MaxSkuLength = 64;

    public const int MaxBarcodeLength = 64;

    public const int MaxOptionNameLength = 100;

    public const int MaxOptionValueLength = 100;

    public const int MaxDescriptionLength = 4000;

    public const int MaxPageSize = 100;

    public const int DefaultPageSize = 25;

    /// <summary>Lowercase letters, digits and single hyphens between them.</summary>
    [GeneratedRegex("^[a-z0-9]+(-[a-z0-9]+)*$")]
    private static partial Regex SlugPattern();

    /// <summary>
    /// A slug as it is stored: trimmed and lowercased. Arabic product names have no
    /// slug of their own, so the caller supplies one in Latin letters.
    /// </summary>
    public static string NormalizeSlug(string? slug) =>
        (slug ?? string.Empty).Trim().ToLowerInvariant();

    public static bool IsValidSlug(string slug) =>
        slug.Length is > 0 and <= MaxSlugLength && SlugPattern().IsMatch(slug);

    public static string? Trimmed(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }

    /// <summary>The first problem with a required Arabic name, or null.</summary>
    public static string? CheckName(string? name, string field)
    {
        var trimmed = Trimmed(name);
        if (trimmed is null)
        {
            return $"{field} is required";
        }

        return trimmed.Length > MaxNameLength ? $"{field} must be at most {MaxNameLength} characters" : null;
    }

    public static string? CheckOptional(string? value, int maxLength, string field) =>
        Trimmed(value)?.Length > maxLength ? $"{field} must be at most {maxLength} characters" : null;
}
