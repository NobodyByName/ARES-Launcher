using System.Net;
using System.Text.Json;
using Ares.Launcher.Core.Accounts;
using Ares.Launcher.Core.Profiles;
using Ares.Launcher.Core.Servers;
using Ares.Launcher.Core.Social;

namespace Ares.Launcher.Core.Tests;

public sealed class FriendsTests : IDisposable
{
    private readonly TemporaryFolder _data = new();
    private readonly FakeServer _server = new();
    private readonly ServerProfile _profile;
    private readonly ProfileStore _store;

    public FriendsTests()
    {
        _store = new ProfileStore(new LauncherPaths(_data.Path));
        _profile = _store.Add(null, "192.0.2.1", SettingsMode.Shared);
    }

    public void Dispose() => _data.Dispose();

    [Theory]
    [InlineData("""{"protocol":1}""", false)]
    [InlineData("""{"protocol":1,"features":[]}""", false)]
    [InlineData("""{"protocol":1,"features":["friends","later"]}""", true)]
    public void The_status_document_tells_whether_friends_are_served(string json, bool friends)
    {
        Assert.Equal(friends, JsonSerializer.Deserialize<ServerStatusDocument>(json)!.Supports(ServerStatusDocument.FriendsFeature));
    }

    [Fact]
    public async Task The_list_is_read_with_the_token()
    {
        _server.Reply = _ => (HttpStatusCode.OK, """{"friends":[{"name":"bob","online":true,"since":5}],"incoming":[{"name":"eve","since":6}],"outgoing":[]}""");
        using FriendsClient client = new(_server);

        FriendList list = await client.ListAsync(_profile, "token-1", TestContext.Current.CancellationToken);

        Assert.Equal("Bearer token-1", _server.Authorization);
        Assert.Equal("http://192.0.2.1:18080/ares/v1/friends", _server.Url);
        Friend bob = Assert.Single(list.Friends);
        Assert.Equal(new Friend("bob", Online: true), bob);
        Assert.Equal("eve", Assert.Single(list.Incoming).Name);
        Assert.Empty(list.Outgoing);
    }

    [Theory]
    [InlineData("requested", FriendActionResult.Requested)]
    [InlineData("accepted", FriendActionResult.Accepted)]
    [InlineData("not_friends", FriendActionResult.NotFriends)]
    [InlineData("something_new", FriendActionResult.Unknown)]
    public async Task Actions_send_the_trimmed_name_and_read_the_result(string result, FriendActionResult expected)
    {
        _server.Reply = _ => (HttpStatusCode.OK, $$"""{"result":"{{result}}"}""");
        using FriendsClient client = new(_server);

        Assert.Equal(expected, await client.RequestAsync(_profile, "token", "  bob ", TestContext.Current.CancellationToken));
        Assert.Equal("""{"name":"bob"}""", _server.Body);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, "There is no account named bob on this server.")]
    [InlineData(HttpStatusCode.Forbidden, "You can't add bob as a friend.")]
    [InlineData(HttpStatusCode.BadRequest, "You can't add yourself as a friend.")]
    public async Task Refused_actions_explain_why(HttpStatusCode status, string message)
    {
        _server.Reply = _ => (status, "{}");
        using FriendsClient client = new(_server);

        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            client.RequestAsync(_profile, "token", "bob", TestContext.Current.CancellationToken));
        Assert.Equal(message, error.Message);
    }

    [Fact]
    public async Task Without_a_token_or_saved_sign_in_the_player_must_sign_in()
    {
        using FriendsClient client = new(_server);
        using SignInClient signIn = new();
        FriendsAccess access = new(_store, signIn, client, TimeProvider.System);

        await Assert.ThrowsAsync<FriendsSignInRequiredException>(() => access.ListAsync(_profile, TestContext.Current.CancellationToken));
        Assert.Equal(0, _server.Calls);
    }

    [Fact]
    public async Task A_refused_token_is_dropped_and_replaced_from_the_saved_sign_in()
    {
        _server.Reply = _ => (HttpStatusCode.Unauthorized, "{}");
        using FriendsClient client = new(_server);
        using SignInClient signIn = new();
        FriendsAccess access = new(_store, signIn, client, TimeProvider.System);
        access.Keep(_profile, new LauncherToken("old", TimeSpan.FromHours(1)));

        // No saved sign-in to get a new token from, so the player is asked to sign in.
        await Assert.ThrowsAsync<FriendsSignInRequiredException>(() => access.ListAsync(_profile, TestContext.Current.CancellationToken));
        Assert.Equal(1, _server.Calls);
        await Assert.ThrowsAsync<FriendsSignInRequiredException>(() => access.ListAsync(_profile, TestContext.Current.CancellationToken));
        Assert.Equal(1, _server.Calls);
    }

    [Fact]
    public async Task A_token_about_to_expire_is_not_used()
    {
        _server.Reply = _ => (HttpStatusCode.OK, "{}");
        using FriendsClient client = new(_server);
        using SignInClient signIn = new();
        FriendsAccess access = new(_store, signIn, client, TimeProvider.System);
        access.Keep(_profile, new LauncherToken("short", TimeSpan.FromSeconds(30)));

        await Assert.ThrowsAsync<FriendsSignInRequiredException>(() => access.ListAsync(_profile, TestContext.Current.CancellationToken));
        Assert.Equal(0, _server.Calls);
    }

    private sealed class FakeServer : HttpMessageHandler
    {
        public Func<HttpRequestMessage, (HttpStatusCode Status, string Json)> Reply { get; set; } = _ => (HttpStatusCode.OK, "{}");

        public int Calls { get; private set; }

        public string? Url { get; private set; }

        public string? Authorization { get; private set; }

        public string? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            Url = request.RequestUri?.ToString();
            Authorization = request.Headers.Authorization?.ToString();
            Body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            (HttpStatusCode status, string json) = Reply(request);
            return new HttpResponseMessage(status) { Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json") };
        }
    }
}
