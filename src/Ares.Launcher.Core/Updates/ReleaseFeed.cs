using System.Text.Json;

namespace Ares.Launcher.Core.Updates;

/// <summary>One published release: its tag, whether it is a pre-release, and where each asset is.</summary>
public sealed record ReleaseEntry(string Tag, bool Prerelease, IReadOnlyDictionary<string, string> Assets);

/// <summary>Where releases are listed and downloaded from.</summary>
public interface IReleaseFeed
{
    Task<IReadOnlyList<ReleaseEntry>> ListAsync(CancellationToken cancellationToken);

    /// <summary>Opens an asset by its location from <see cref="ReleaseEntry.Assets"/>.</summary>
    Task<Stream> OpenAsync(string location, CancellationToken cancellationToken);
}

/// <summary>The launcher's GitHub releases. The repository is fixed: it is the only source of updates.</summary>
public sealed class GitHubReleaseFeed(HttpClient http) : IReleaseFeed
{
    private const string Repository = "NobodyByName/ARES-Launcher";

    private static readonly Uri s_releases = new($"https://api.github.com/repos/{Repository}/releases?per_page=100");

    public async Task<IReadOnlyList<ReleaseEntry>> ListAsync(CancellationToken cancellationToken)
    {
        using HttpRequestMessage request = new(HttpMethod.Get, s_releases);
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        using HttpResponseMessage response = await http.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
        await using Stream body = await response.Content.ReadAsStreamAsync(cancellationToken);
        using JsonDocument document = await JsonDocument.ParseAsync(body, cancellationToken: cancellationToken);
        return
        [
            .. document.RootElement.EnumerateArray()
                .Where(static r => !r.GetProperty("draft").GetBoolean())
                .Select(static r => new ReleaseEntry(
                    r.GetProperty("tag_name").GetString() ?? "",
                    r.GetProperty("prerelease").GetBoolean(),
                    r.GetProperty("assets").EnumerateArray()
                        .Select(static a => (Name: a.GetProperty("name").GetString() ?? "", Url: a.GetProperty("browser_download_url").GetString() ?? ""))
                        .Where(static a => Uri.TryCreate(a.Url, UriKind.Absolute, out Uri? uri) && uri.Scheme == Uri.UriSchemeHttps)
                        .DistinctBy(static a => a.Name)
                        .ToDictionary(static a => a.Name, static a => a.Url))),
        ];
    }

    public async Task<Stream> OpenAsync(string location, CancellationToken cancellationToken)
    {
        HttpResponseMessage response = await http.GetAsync(location, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        try
        {
            response.EnsureSuccessStatusCode();
            return new ResponseStream(await response.Content.ReadAsStreamAsync(cancellationToken), response);
        }
        catch
        {
            response.Dispose();
            throw;
        }
    }

    /// <summary>The response body; disposing it also disposes the response.</summary>
    private sealed class ResponseStream(Stream inner, HttpResponseMessage response) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            inner.ReadAsync(buffer, cancellationToken);

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
                response.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}

/// <summary>
/// Releases in a local folder, one subfolder per tag holding its assets (a <c>prerelease</c> file marks a pre-release).
/// Used by tests and by <c>ARES_LAUNCHER_UPDATE_FEED</c>.
/// </summary>
public sealed class FolderReleaseFeed(string folder) : IReleaseFeed
{
    public const string EnvironmentVariable = "ARES_LAUNCHER_UPDATE_FEED";

    public Task<IReadOnlyList<ReleaseEntry>> ListAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<ReleaseEntry> releases =
        [
            .. Directory.EnumerateDirectories(folder).Select(static dir => new ReleaseEntry(
                Path.GetFileName(dir),
                File.Exists(Path.Combine(dir, "prerelease")),
                Directory.EnumerateFiles(dir).ToDictionary(static f => Path.GetFileName(f), static f => f))),
        ];
        return Task.FromResult(releases);
    }

    public Task<Stream> OpenAsync(string location, CancellationToken cancellationToken) => Task.FromResult<Stream>(File.OpenRead(location));
}
