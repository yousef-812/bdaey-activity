using System.Net;
using System.Security.Cryptography;
using System.Text;
using Bdaey.Api.Catalog;
using Xunit;

namespace Bdaey.Api.Tests.Catalog;

/// <summary>
/// The object store implementation, exercised with no network at all: a stub handler records
/// what the storage sent, so the signature can be checked exactly and the secret can be
/// proven absent from everything that leaves the process.
///
/// The keys are the catalog's own, so the tenant scoping is checked here too: a key carries
/// the tenant it belongs to, and nothing that is not that shape is accepted.
/// </summary>
public sealed class R2ObjectStorageTests
{
    private const string Endpoint = "https://account.r2.cloudflarestorage.com";
    private const string Bucket = "bdaey-images";
    private const string AccessKeyId = "the-access-key-id";
    private const string Secret = "the-secret-that-must-never-be-sent";

    private static readonly Guid TenantA = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Product = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid Image = Guid.Parse("33333333-3333-3333-3333-333333333333");

    private static string KeyFor(Guid tenantId) => ImageKey.Create(tenantId, Product, Image, ".jpg");

    [Fact]
    public async Task A_Write_Is_Signed_And_Carries_No_Secret()
    {
        var handler = new RecordingHandler(HttpStatusCode.OK);
        using var storage = new R2ObjectStorage(Options(), new HttpClient(handler));
        var key = KeyFor(TenantA);

        await storage.PutAsync(key, [1, 2, 3], "image/jpeg", CancellationToken.None);

        var request = Assert.Single(handler.Requests);
        Assert.Equal("PUT", request.Method);
        Assert.Equal($"{Endpoint}/{Bucket}/{key}", request.Uri);

        // The credential is the access key id, in the scope of the request; the secret only
        // ever becomes a signing key.
        Assert.StartsWith($"AWS4-HMAC-SHA256 Credential={AccessKeyId}/", request.Authorization, StringComparison.Ordinal);
        Assert.Contains("SignedHeaders=host;x-amz-content-sha256;x-amz-date", request.Authorization, StringComparison.Ordinal);
        Assert.Equal(Hex(SHA256.HashData([1, 2, 3])), request.ContentSha256);
        Assert.DoesNotContain(Secret, request.Uri, StringComparison.Ordinal);
        Assert.All(request.HeaderValues, value => Assert.DoesNotContain(Secret, value, StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_Signature_Changes_With_The_Secret_And_With_The_Payload()
    {
        var first = await SignatureAsync(Secret, [1, 2, 3]);
        var sameSecretSamePayload = await SignatureAsync(Secret, [1, 2, 3]);
        var otherPayload = await SignatureAsync(Secret, [4, 5, 6]);
        var otherSecret = await SignatureAsync("a-different-secret", [1, 2, 3]);

        Assert.Equal(first, sameSecretSamePayload);
        Assert.NotEqual(first, otherPayload);
        Assert.NotEqual(first, otherSecret);
    }

    [Fact]
    public async Task A_Read_Of_Something_That_Is_Not_There_Is_Null()
    {
        var handler = new RecordingHandler(HttpStatusCode.NotFound);
        using var storage = new R2ObjectStorage(Options(), new HttpClient(handler));

        Assert.Null(await storage.GetAsync(KeyFor(TenantA), CancellationToken.None));
    }

    [Fact]
    public async Task A_Delete_Of_Something_That_Is_Not_There_Is_Not_An_Error()
    {
        var handler = new RecordingHandler(HttpStatusCode.NotFound);
        using var storage = new R2ObjectStorage(Options(), new HttpClient(handler));

        await storage.DeleteAsync(KeyFor(TenantA), CancellationToken.None);
        Assert.Equal("DELETE", Assert.Single(handler.Requests).Method);
    }

    [Fact]
    public async Task A_Refused_Write_Is_An_Error_With_The_Status()
    {
        var handler = new RecordingHandler(HttpStatusCode.Forbidden);
        using var storage = new R2ObjectStorage(Options(), new HttpClient(handler));

        var error = await Assert.ThrowsAsync<ObjectStorageException>(
            () => storage.PutAsync(KeyFor(TenantA), [1], "image/jpeg", CancellationToken.None));

        Assert.Equal(HttpStatusCode.Forbidden, error.Status);
    }

    [Fact]
    public async Task A_Read_Returns_The_Bytes_And_Their_Type()
    {
        var handler = new RecordingHandler(HttpStatusCode.OK, [9, 8, 7], "image/webp");
        using var storage = new R2ObjectStorage(Options(), new HttpClient(handler));

        var stored = await storage.GetAsync(KeyFor(TenantA), CancellationToken.None);

        Assert.NotNull(stored);
        Assert.Equal([9, 8, 7], stored!.Content);
        Assert.Equal("image/webp", stored.ContentType);
    }

    [Fact]
    public void A_Key_Carries_Its_Tenant_And_Nothing_Else_Is_A_Key()
    {
        var mine = KeyFor(TenantA);
        var theirs = KeyFor(Guid.Parse("44444444-4444-4444-4444-444444444444"));

        // One tenant's key can never address another tenant's object: the tenant is in the key.
        Assert.StartsWith($"t/{TenantA}/", mine, StringComparison.Ordinal);
        Assert.NotEqual(mine, theirs);
        Assert.True(ImageKey.IsValid(mine));

        foreach (var rejected in new[]
                 {
                     "t/../../etc/passwd",
                     $"t/{TenantA}/{Product}/not-a-guid.jpg",
                     $"t/{TenantA}/{Product}/{Image}.exe",
                     $"x/{TenantA}/{Product}/{Image}.jpg",
                     $"{TenantA}/{Product}/{Image}.jpg",
                 })
        {
            Assert.False(ImageKey.IsValid(rejected));
        }
    }

    private static async Task<string> SignatureAsync(string secret, byte[] payload)
    {
        var handler = new RecordingHandler(HttpStatusCode.OK);
        using var storage = new R2ObjectStorage(Options(secret), new HttpClient(handler));
        await storage.PutAsync(KeyFor(TenantA), payload, "image/jpeg", CancellationToken.None);
        return Assert.Single(handler.Requests).Authorization;
    }

    private static R2Options Options(string secret = Secret) => new()
    {
        Endpoint = Endpoint,
        Bucket = Bucket,
        AccessKeyId = AccessKeyId,
        SecretAccessKey = secret,
        PublicBaseUrl = "https://images.example.test",
    };

    private static string Hex(byte[] bytes) => Convert.ToHexString(bytes).ToLowerInvariant();

    /// <summary>What one request looked like, captured before it is disposed.</summary>
    private sealed record Recorded(string Method, string Uri, string Authorization, string ContentSha256, string[] HeaderValues);

    /// <summary>Answers with a fixed status and records what it was asked.</summary>
    private sealed class RecordingHandler : HttpMessageHandler
    {
        private readonly HttpStatusCode _status;
        private readonly byte[] _body;
        private readonly string _contentType;

        public RecordingHandler(HttpStatusCode status, byte[]? body = null, string contentType = "image/jpeg")
        {
            _status = status;
            _body = body ?? [];
            _contentType = contentType;
        }

        public List<Recorded> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var headers = request.Headers
                .SelectMany(header => header.Value.Prepend(header.Key))
                .ToArray();

            Requests.Add(new Recorded(
                request.Method.Method,
                request.RequestUri!.ToString(),
                request.Headers.TryGetValues("Authorization", out var authorization)
                    ? string.Join(" ", authorization)
                    : string.Empty,
                request.Headers.TryGetValues("x-amz-content-sha256", out var hash)
                    ? string.Join(" ", hash)
                    : string.Empty,
                headers));

            var response = new HttpResponseMessage(_status);
            if (_status == HttpStatusCode.OK)
            {
                response.Content = new ByteArrayContent(_body);
                response.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(_contentType);
            }

            return Task.FromResult(response);
        }
    }
}
