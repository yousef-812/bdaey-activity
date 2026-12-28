using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;

namespace Bdaey.Api.Catalog;

/// <summary>
/// Where the object store is and what it is called. Every value comes from configuration
/// (environment variables in a deployment); empty means "no object store", and the catalog
/// keeps its images on local disk.
/// </summary>
public sealed class R2Options
{
    public const string SectionName = "Storage:R2";

    /// <summary>The account's S3 endpoint, for example https://&lt;account&gt;.r2.cloudflarestorage.com.</summary>
    public string? Endpoint { get; set; }

    public string? Bucket { get; set; }

    public string? AccessKeyId { get; set; }

    public string? SecretAccessKey { get; set; }

    /// <summary>
    /// Where a browser reads an object: the bucket's public host, a custom domain in front of
    /// it, or nothing when the bucket is not public. With this set, image requests are sent
    /// there instead of being streamed through the API.
    /// </summary>
    public string? PublicBaseUrl { get; set; }

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(Endpoint)
        && !string.IsNullOrWhiteSpace(Bucket)
        && !string.IsNullOrWhiteSpace(AccessKeyId)
        && !string.IsNullOrWhiteSpace(SecretAccessKey);
}

/// <summary>An object store call that did not succeed, with the status it answered.</summary>
public sealed class ObjectStorageException : Exception
{
    public ObjectStorageException(string message, HttpStatusCode? status = null, Exception? inner = null)
        : base(message, inner) => Status = status;

    public HttpStatusCode? Status { get; }
}

/// <summary>
/// The production implementation: Cloudflare R2 over its S3-compatible API, signed with
/// SigV4. It is written against <see cref="HttpClient"/> rather than an S3 client library,
/// because the repository takes no new dependencies and the three calls the catalog needs
/// (put, get, delete) are a canonical request each.
///
/// The access key is sent in the Authorization header and the secret is only ever used to
/// derive a signing key: it appears in no request, no URL and no log.
/// </summary>
public sealed class R2ObjectStorage : IObjectStorage, IDisposable
{
    /// <summary>R2 has no regions; SigV4 needs one, and this is the one R2 documents.</summary>
    private const string Region = "auto";

    private const string Service = "s3";

    private const string SignedHeaders = "host;x-amz-content-sha256;x-amz-date";

    private static readonly string EmptyPayloadHash = Hex(SHA256.HashData([]));

    private readonly R2Options _options;
    private readonly HttpClient _http;
    private readonly bool _ownsClient;

    public R2ObjectStorage(R2Options options, HttpClient? http = null)
    {
        if (!options.IsConfigured)
        {
            throw new ArgumentException("the object store is not configured", nameof(options));
        }

        _options = options;
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        _ownsClient = http is null;
    }

    public async Task PutAsync(string key, byte[] content, string contentType, CancellationToken cancellationToken)
    {
        using var request = Signed(HttpMethod.Put, key, content);
        request.Content = new ByteArrayContent(content);
        request.Content.Headers.ContentType = new MediaTypeHeaderValue(contentType);

        using var response = await _http.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new ObjectStorageException(
                $"the object store refused a write to {key}: {(int)response.StatusCode}", response.StatusCode);
        }
    }

    public async Task<StoredObject?> GetAsync(string key, CancellationToken cancellationToken)
    {
        using var request = Signed(HttpMethod.Get, key, null);
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        if (!response.IsSuccessStatusCode)
        {
            throw new ObjectStorageException(
                $"the object store refused a read of {key}: {(int)response.StatusCode}", response.StatusCode);
        }

        var content = await response.Content.ReadAsByteArrayAsync(cancellationToken);
        var contentType = response.Content.Headers.ContentType?.MediaType
                          ?? ImageInspector.ContentTypeFor(Path.GetExtension(key));
        return new StoredObject(content, contentType);
    }

    public async Task DeleteAsync(string key, CancellationToken cancellationToken)
    {
        using var request = Signed(HttpMethod.Delete, key, null);
        using var response = await _http.SendAsync(request, cancellationToken);

        // A delete of something that is not there is the state the caller wanted.
        if (response.StatusCode == HttpStatusCode.NotFound || response.IsSuccessStatusCode)
        {
            return;
        }

        throw new ObjectStorageException(
            $"the object store refused a delete of {key}: {(int)response.StatusCode}", response.StatusCode);
    }

    public void Dispose()
    {
        if (_ownsClient)
        {
            _http.Dispose();
        }
    }

    /// <summary>
    /// The request, with the headers SigV4 signs. Path style, because R2 answers
    /// &lt;endpoint&gt;/&lt;bucket&gt;/&lt;key&gt; and a bucket name is not a host to resolve.
    /// </summary>
    private HttpRequestMessage Signed(HttpMethod method, string key, byte[]? payload)
    {
        var uri = new Uri($"{_options.Endpoint!.TrimEnd('/')}/{_options.Bucket}/{key}");
        var request = new HttpRequestMessage(method, uri);

        var now = DateTime.UtcNow;
        var amzDate = now.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        var dateStamp = now.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        var payloadHash = payload is null ? EmptyPayloadHash : Hex(SHA256.HashData(payload));

        request.Headers.Host = uri.Host;
        request.Headers.TryAddWithoutValidation("x-amz-content-sha256", payloadHash);
        request.Headers.TryAddWithoutValidation("x-amz-date", amzDate);

        var canonicalRequest = string.Join(
            "\n",
            method.Method,
            uri.AbsolutePath,
            string.Empty,
            $"host:{uri.Host}\nx-amz-content-sha256:{payloadHash}\nx-amz-date:{amzDate}\n",
            SignedHeaders,
            payloadHash);

        var scope = $"{dateStamp}/{Region}/{Service}/aws4_request";
        var stringToSign = string.Join(
            "\n",
            "AWS4-HMAC-SHA256",
            amzDate,
            scope,
            Hex(SHA256.HashData(Encoding.UTF8.GetBytes(canonicalRequest))));

        var signature = Hex(Hmac(SigningKey(dateStamp), stringToSign));

        request.Headers.TryAddWithoutValidation(
            "Authorization",
            $"AWS4-HMAC-SHA256 Credential={_options.AccessKeyId}/{scope}, SignedHeaders={SignedHeaders}, Signature={signature}");

        return request;
    }

    /// <summary>The key chain: the secret signs the date, the date the region, and so on.</summary>
    private byte[] SigningKey(string dateStamp)
    {
        var secret = Encoding.UTF8.GetBytes($"AWS4{_options.SecretAccessKey}");
        var date = Hmac(secret, dateStamp);
        var region = Hmac(date, Region);
        var service = Hmac(region, Service);
        return Hmac(service, "aws4_request");
    }

    private static byte[] Hmac(byte[] key, string value) =>
        HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(value));

    private static string Hex(byte[] bytes) => Convert.ToHexString(bytes).ToLowerInvariant();
}
