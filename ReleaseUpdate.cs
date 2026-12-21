using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace MeetRecorder;

internal sealed record ReleaseUpdate(Version Version, string ReleaseUrl)
{
    private const string RepositoryUrl = "https://github.com/xinun/simple_recording_tool";
    private const string LatestReleaseApi = "https://api.github.com/repos/xinun/simple_recording_tool/releases/latest";
    private static readonly Version CurrentVersion = typeof(ReleaseUpdate).Assembly.GetName().Version!;
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(8) };

    static ReleaseUpdate()
    {
        Client.DefaultRequestHeaders.UserAgent.ParseAdd($"MeetRecorder/{CurrentVersion.ToString(3)}");
        Client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
    }

    public static async Task<ReleaseUpdate?> CheckAsync(CancellationToken cancellationToken)
    {
        using var response = await Client.GetAsync(LatestReleaseApi, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;

        response.EnsureSuccessStatusCode();
        var release = await response.Content.ReadFromJsonAsync<Release>(cancellationToken).ConfigureAwait(false);
        return GetAvailableUpdate(release, CurrentVersion);
    }

    internal static ReleaseUpdate? GetAvailableUpdate(Release? release, Version currentVersion)
    {
        if (release is not { Draft: false, Prerelease: false, Tag: { } tag, Assets: { } assets })
            return null;

        var tagVersion = tag.StartsWith('v') ? tag[1..] : tag;
        if (!System.Version.TryParse(tagVersion, out var version) || version.Build < 0 ||
            version.Revision >= 0 || version.ToString() != tagVersion || version <= currentVersion)
            return null;

        return assets.Any(asset => asset is { Name: "MeetRecorder.exe", State: "uploaded", Size: > 0 })
            ? new ReleaseUpdate(version, $"{RepositoryUrl}/releases/tag/{tag}")
            : null;
    }

    internal sealed record Release(
        [property: JsonPropertyName("tag_name")] string? Tag,
        bool? Draft,
        bool? Prerelease,
        Asset[]? Assets);

    internal sealed record Asset(string? Name, string? State, long Size);
}
