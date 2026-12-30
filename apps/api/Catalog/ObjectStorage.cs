namespace Bdaey.Api.Catalog;

/// <summary>
/// Where product images live. A key, in and out: the caller never chooses a path, and the
/// implementation never sees one from a client. The development build keeps them on local
/// disk; production binds an object store. Nothing else in the code knows which.
/// </summary>
public interface IObjectStorage
{
    Task PutAsync(string key, byte[] content, string contentType, CancellationToken cancellationToken);

    Task<StoredObject?> GetAsync(string key, CancellationToken cancellationToken);

    Task DeleteAsync(string key, CancellationToken cancellationToken);
}

/// <summary>One stored object as it comes back.</summary>
public sealed record StoredObject(byte[] Content, string ContentType);

/// <summary>
/// The development implementation: a directory under the configured root. It is the same
/// contract the object store implements, so nothing in the catalog can depend on which one
/// is bound.
/// </summary>
public sealed class LocalDiskObjectStorage : IObjectStorage
{
    private readonly string _root;

    public LocalDiskObjectStorage(IConfiguration configuration)
    {
        var configured = configuration["Storage:Root"];
        _root = string.IsNullOrWhiteSpace(configured)
            ? Path.Combine(AppContext.BaseDirectory, "storage")
            : configured;
        Directory.CreateDirectory(_root);
    }

    public async Task PutAsync(string key, byte[] content, string contentType, CancellationToken cancellationToken)
    {
        var path = PathFor(key);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllBytesAsync(path, content, cancellationToken);
    }

    public async Task<StoredObject?> GetAsync(string key, CancellationToken cancellationToken)
    {
        var path = PathFor(key);
        if (!File.Exists(path))
        {
            return null;
        }

        var content = await File.ReadAllBytesAsync(path, cancellationToken);
        return new StoredObject(content, ImageInspector.ContentTypeFor(Path.GetExtension(key)));
    }

    public Task DeleteAsync(string key, CancellationToken cancellationToken)
    {
        var path = PathFor(key);
        if (File.Exists(path))
        {
            File.Delete(path);
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// The key is checked against the shape the catalog generates before it becomes a
    /// path: three ids and an extension. That is what makes a traversal attempt a bad
    /// request rather than a file read, and it is checked here as well as at the edge so
    /// no future caller can skip it.
    /// </summary>
    private string PathFor(string key)
    {
        if (!ImageKey.IsValid(key) && !StoreAssetKey.IsValid(key))
        {
            throw new ArgumentException("the object key is not a catalog key", nameof(key));
        }

        var path = Path.GetFullPath(Path.Combine(_root, key.Replace('/', Path.DirectorySeparatorChar)));
        var root = Path.GetFullPath(_root);
        if (!path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            throw new ArgumentException("the object key leaves the storage root", nameof(key));
        }

        return path;
    }
}

/// <summary>
/// The keys the catalog generates: t/{tenantId}/{productId}/{imageId}.{ext}. Server
/// generated, so a client cannot choose one, and strict, so a stored key can be trusted as
/// a path.
/// </summary>
public static class ImageKey
{
    public const string Prefix = "t";

    private static readonly string[] Extensions = [".jpg", ".png", ".webp"];

    public static string Create(Guid tenantId, Guid productId, Guid imageId, string extension) =>
        $"{Prefix}/{tenantId}/{productId}/{imageId}{extension}";

    public static bool IsValid(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return false;
        }

        var parts = key.Split('/');
        if (parts.Length != 4 || parts[0] != Prefix)
        {
            return false;
        }

        if (!Guid.TryParse(parts[1], out _) || !Guid.TryParse(parts[2], out _))
        {
            return false;
        }

        var name = parts[3];
        var extension = Path.GetExtension(name);
        if (!Extensions.Contains(extension, StringComparer.Ordinal))
        {
            return false;
        }

        return Guid.TryParse(Path.GetFileNameWithoutExtension(name), out _);
    }
}

/// <summary>Where an image is served from. Not the API surface, and not tenant scoped.</summary>
public static class ImageUrl
{
    public const string Path = "/images";

    public static string For(string objectKey) => $"{Path}/{objectKey}";
}

/// <summary>
/// What a file is, decided by its bytes and never by its name or its declared type. A
/// caller can call a shell script image/jpeg; it cannot make it start with a JPEG header.
/// </summary>
public static class ImageInspector
{
    /// <summary>The format and the pixel size, or null when this is not an image we take.</summary>
    public static DetectedImage? Detect(byte[] bytes)
    {
        if (bytes.Length >= 8
            && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47
            && bytes[4] == 0x0D && bytes[5] == 0x0A && bytes[6] == 0x1A && bytes[7] == 0x0A)
        {
            return DetectPng(bytes);
        }

        if (bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF)
        {
            return DetectJpeg(bytes);
        }

        if (bytes.Length >= 12
            && bytes[0] == 'R' && bytes[1] == 'I' && bytes[2] == 'F' && bytes[3] == 'F'
            && bytes[8] == 'W' && bytes[9] == 'E' && bytes[10] == 'B' && bytes[11] == 'P')
        {
            return DetectWebp(bytes);
        }

        return null;
    }

    public static string ContentTypeFor(string extension) => extension switch
    {
        ".png" => "image/png",
        ".webp" => "image/webp",
        _ => "image/jpeg",
    };

    private static DetectedImage? DetectPng(byte[] bytes)
    {
        if (bytes.Length < 24)
        {
            return null;
        }

        var width = ReadInt32BigEndian(bytes, 16);
        var height = ReadInt32BigEndian(bytes, 20);
        return width > 0 && height > 0 ? new DetectedImage(".png", "image/png", width, height) : null;
    }

    private static DetectedImage? DetectJpeg(byte[] bytes)
    {
        var index = 2;
        while (index + 9 < bytes.Length)
        {
            if (bytes[index] != 0xFF)
            {
                index++;
                continue;
            }

            var marker = bytes[index + 1];
            // SOF0..SOF15, minus the four that are not frame headers.
            if (marker is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC)
            {
                var height = (bytes[index + 5] << 8) | bytes[index + 6];
                var width = (bytes[index + 7] << 8) | bytes[index + 8];
                return width > 0 && height > 0 ? new DetectedImage(".jpg", "image/jpeg", width, height) : null;
            }

            if (marker is 0xD8 or 0xD9 or 0x01 or (>= 0xD0 and <= 0xD7))
            {
                index += 2;
                continue;
            }

            var length = (bytes[index + 2] << 8) | bytes[index + 3];
            if (length < 2)
            {
                return null;
            }

            index += 2 + length;
        }

        return null;
    }

    private static DetectedImage? DetectWebp(byte[] bytes)
    {
        if (bytes.Length < 30)
        {
            return null;
        }

        var chunk = System.Text.Encoding.ASCII.GetString(bytes, 12, 4);
        switch (chunk)
        {
            case "VP8X":
            {
                var width = 1 + (bytes[24] | (bytes[25] << 8) | (bytes[26] << 16));
                var height = 1 + (bytes[27] | (bytes[28] << 8) | (bytes[29] << 16));
                return new DetectedImage(".webp", "image/webp", width, height);
            }

            case "VP8L":
            {
                if (bytes.Length < 25)
                {
                    return null;
                }

                var bits = bytes[21] | (bytes[22] << 8) | (bytes[23] << 16) | (bytes[24] << 24);
                var width = (bits & 0x3FFF) + 1;
                var height = ((bits >> 14) & 0x3FFF) + 1;
                return new DetectedImage(".webp", "image/webp", width, height);
            }

            case "VP8 ":
            {
                if (bytes.Length < 30)
                {
                    return null;
                }

                var width = (bytes[26] | (bytes[27] << 8)) & 0x3FFF;
                var height = (bytes[28] | (bytes[29] << 8)) & 0x3FFF;
                return width > 0 && height > 0 ? new DetectedImage(".webp", "image/webp", width, height) : null;
            }

            default:
                return null;
        }
    }

    private static int ReadInt32BigEndian(byte[] bytes, int offset) =>
        (bytes[offset] << 24) | (bytes[offset + 1] << 16) | (bytes[offset + 2] << 8) | bytes[offset + 3];
}

/// <summary>What the bytes turned out to be.</summary>
public sealed record DetectedImage(string Extension, string ContentType, int Width, int Height);
