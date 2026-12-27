using System.Net;
using System.Text;
using System.Text.Json;
using Ares.Launcher.Core.Accounts;
using Ares.Launcher.Core.Profiles;
using Ares.Launcher.Core.Servers;

namespace Ares.Launcher.Core.Tests;

public sealed class RegistrationTests : IDisposable
{
    private readonly TemporaryFolder _data = new();
    private readonly FakeServer _server = new();
    private readonly ServerProfile _profile;

    public RegistrationTests()
    {
        ProfileStore store = new(new LauncherPaths(_data.Path));
        _profile = store.Add(null, "192.0.2.1", SettingsMode.Shared);
    }

    public void Dispose() => _data.Dispose();

    [Theory]
    [InlineData("""{"protocol":1}""", "off")]
    [InlineData("""{"protocol":1,"registration":"off"}""", "off")]
    [InlineData("""{"protocol":1,"registration":"invite"}""", "invite")]
    [InlineData("""{"protocol":1,"registration":"open"}""", "open")]
    [InlineData("""{"protocol":1,"registration":"unknown"}""", "off")]
    public void Status_document_reports_effective_registration_mode(string json, string expected)
    {
        ServerStatusDocument doc = JsonSerializer.Deserialize<ServerStatusDocument>(json)!;
        Assert.Equal(expected, doc.EffectiveRegistration);
    }

    [Fact]
    public void CreateVerifier_produces_expected_salt_and_verifier_lengths()
    {
        (byte[] salt, byte[] verifier, int iterations) = SrpClient.CreateVerifier("correct-horse");

        Assert.Equal(SrpClient.SaltBytes, salt.Length);
        Assert.Equal(32, salt.Length);
        Assert.Equal(256, verifier.Length);
        Assert.Equal(SrpClient.DefaultIterations, iterations);
        Assert.Equal(210000, iterations);
    }

    [Fact]
    public async Task RegisterAsync_posts_expected_payload_and_returns_canonical_name()
    {
        _server.Reply = _ => (HttpStatusCode.Created, """{"name":"alice"}""");
        using SignInClient client = new(_server);

        string canonical = await client.RegisterAsync(_profile, "  Alice  ", "strongpass", " INV-123 ", TestContext.Current.CancellationToken);

        Assert.Equal("alice", canonical);
        Assert.Equal("http://192.0.2.1:18080/ares/v1/register", _server.Url);
        using JsonDocument body = JsonDocument.Parse(_server.Body!);
        Assert.Equal("Alice", body.RootElement.GetProperty("name").GetString());
        Assert.Equal(32, Convert.FromBase64String(body.RootElement.GetProperty("salt").GetString()!).Length);
        Assert.Equal(256, Convert.FromBase64String(body.RootElement.GetProperty("verifier").GetString()!).Length);
        Assert.Equal(210000, body.RootElement.GetProperty("iterations").GetInt32());
        Assert.Equal("INV-123", body.RootElement.GetProperty("invite").GetString());
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, """{"error":"invalid_invite"}""", "Invalid or expired invite code.")]
    [InlineData(HttpStatusCode.Conflict, """{"error":"name_taken"}""", "That account name is already taken.")]
    [InlineData(HttpStatusCode.TooManyRequests, """{"error":"rate_limited","retry_after":45}""", "Too many registration attempts. Try again in 45 seconds.")]
    [InlineData(HttpStatusCode.TooManyRequests, """{"error":"rate_limited","retry_after":1}""", "Too many registration attempts. Try again in 1 second.")]
    [InlineData(HttpStatusCode.TooManyRequests, """{"error":"rate_limited"}""", "Too many registration attempts. Try again later.")]
    public async Task RegisterAsync_maps_server_errors_cleanly(HttpStatusCode status, string json, string expectedMessage)
    {
        _server.Reply = _ => (status, json);
        using SignInClient client = new(_server);

        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            client.RegisterAsync(_profile, "alice", "strongpass", "bad-code", TestContext.Current.CancellationToken));

        Assert.Equal(expectedMessage, error.Message);
    }

    private sealed class FakeServer : HttpMessageHandler
    {
        public Func<HttpRequestMessage, (HttpStatusCode Status, string Json)> Reply { get; set; } = _ => (HttpStatusCode.OK, "{}");

        public string? Url { get; private set; }

        public string? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Url = request.RequestUri?.ToString();
            Body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            (HttpStatusCode status, string json) = Reply(request);
            return new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }
    }
}
