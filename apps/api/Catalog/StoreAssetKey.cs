namespace Bdaey.Api.Catalog;

/// <summary>
/// The key a shop's own picture is stored under: the hero image and the editorial one. It
/// belongs to the shop rather than to a product, so it has its own prefix and three parts where
/// a product image has four. Serving checks this the same way it checks a product key.
/// </summary>
public static class StoreAssetKey
{
    public const string Prefix = "s";

    private static readonly string[] Extensions = [".jpg", ".png", ".webp"];

    public static string Create(Guid tenantId, Guid assetId, string extension) =>
        $"{Prefix}/{tenantId}/{assetId}{extension}";

    public static bool IsValid(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return false;
        }

        var parts = key.Split('/');
        if (parts.Length != 3 || parts[0] != Prefix)
        {
            return false;
        }

        if (!Guid.TryParse(parts[1], out _))
        {
            return false;
        }

        var dot = parts[2].LastIndexOf('.');
        if (dot <= 0)
        {
            return false;
        }

        return Guid.TryParse(parts[2][..dot], out _)
            && Extensions.Contains(parts[2][dot..], StringComparer.OrdinalIgnoreCase);
    }
}
