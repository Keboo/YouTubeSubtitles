using System.Net;
using System.Net.Http.Headers;

namespace StreamingTools.Twitch;

public class Twitch(HttpClient httpClient)
{
    private const string TwitchClientId = "kimne78kx3ncx6brgo4mv6wki5h1ko";

    private HttpClient HttpClient { get; } = httpClient ?? throw new ArgumentNullException(nameof(httpClient));

    public async Task<FileInfo?> DownloadVideoFileAsync(string videoId)
    {
        VideoPlaybackAccessToken videoToken = await GetVideoPlaybackToken(videoId);

        string videoPlaylistUrl = await GetVideoPlaylistUrl(videoId, videoToken);

        DirectoryInfo directory = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "VideoConverter"));
        FileInfo tempFile = new(Path.Combine(directory.FullName, $"{videoId}.mp4"));

        if (tempFile.Exists) return tempFile;

        if (await DownloadVideoFile(videoId, videoPlaylistUrl, tempFile))
        {
            return tempFile;
        }
        tempFile.Delete();
        return null;
    }

    public async Task<bool> DownloadVideoFileAsync(string videoId, FileInfo outputFile)
    {
        VideoPlaybackAccessToken videoToken = await GetVideoPlaybackToken(videoId);

        string videoPlaylistUrl = await GetVideoPlaylistUrl(videoId, videoToken);

        if (!await DownloadVideoFile(videoId, videoPlaylistUrl, outputFile))
        {
            outputFile.MoveTo(Path.ChangeExtension(outputFile.FullName, ".bad.mp4"));
            return false;
        }
        return true;
    }

    private static async Task<bool> DownloadVideoFile(string videoId, string playlistUrl, FileInfo outputFile)
    {
        //Assumes ffmpeg is defined on the path
        var paths = Environment.GetEnvironmentVariable("PATH")?.Split(Path.PathSeparator).ToList();
        var startInfo = new ProcessStartInfo
        {
            FileName = "ffmpeg",
            Arguments = $"-i {playlistUrl} -c copy -loglevel quiet -y \"{outputFile.FullName}\""
        };

        Console.WriteLine($"Running {startInfo.FileName} {startInfo.Arguments}");

        if (Process.Start(startInfo) is { } ffmpegProcess)
        {
            await ffmpegProcess.WaitForExitAsync(CancellationToken.None);
            return true;
        }
        return false;
    }

    private async Task<VideoPlaybackAccessToken> GetVideoPlaybackToken(string videoId)
    {
        using var request = new HttpRequestMessage()
        {
            Content = new StringContent($$$"""
                {"operationName":"PlaybackAccessToken_Template","query":"query PlaybackAccessToken_Template($login: String!, $isLive: Boolean!, $vodID: ID!, $isVod: Boolean!, $playerType: String!) {  streamPlaybackAccessToken(channelName: $login, params: {platform: \"web\", playerBackend: \"mediaplayer\", playerType: $playerType}) @include(if: $isLive) {    value    signature    __typename  }  videoPlaybackAccessToken(id: $vodID, params: {platform: \"web\", playerBackend: \"mediaplayer\", playerType: $playerType}) @include(if: $isVod) {    value    signature    __typename  }}","variables":{"isLive":false,"login":"","isVod":true,"vodID":"{{{videoId}}}","playerType":"embed"}}
                """, Encoding.UTF8, "application/json"),
            Method = HttpMethod.Post,
            RequestUri = new Uri("https://gql.twitch.tv/gql"),
            // HTTP/2 advertises ALPN, avoiding empty responses on fresh Windows TLS connections.
            Version = HttpVersion.Version20,
            VersionPolicy = HttpVersionPolicy.RequestVersionOrLower
        };
        request.Headers.Add("Client-ID", TwitchClientId);
        using HttpResponseMessage response = await HttpClient.SendAsync(request);
        response.EnsureSuccessStatusCode();
        string responseContent = await response.Content.ReadAsStringAsync();
        var token = JsonSerializer.Deserialize<TwichAccessToken>(responseContent)?.Data?.Token;
        if (string.IsNullOrWhiteSpace(token?.Value) || string.IsNullOrWhiteSpace(token.Signature))
        {
            throw new InvalidOperationException($"Twitch did not return a valid playback access token for video {videoId}. The VOD may be unavailable or require authentication.");
        }
        return token;
    }

    private async Task<string> GetVideoPlaylistUrl(string videoId, VideoPlaybackAccessToken accessToken)
    {
        using var request = new HttpRequestMessage()
        {
            Method = HttpMethod.Get,
            RequestUri = new Uri($"https://usher.ttvnw.net/vod/{videoId}.m3u8?allow_source=true&player_backend=mediaplayer&playlist_include_framerate=true&reassignments_supported=true&sig={Uri.EscapeDataString(accessToken.Signature!)}&supported_codecs=avc1&token={Uri.EscapeDataString(accessToken.Value!)}&transcode_mode=cbr_v2&cdm=wv&player_version=1.18.0")
        };
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/x-mpegURL"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.apple.mpegurl"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/plain"));
        request.Headers.Add("Client-ID", TwitchClientId);
        using HttpResponseMessage response = await HttpClient.SendAsync(request);
        response.EnsureSuccessStatusCode();
        var lines = (await response.Content.ReadAsStringAsync()).Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            if (lines[i].Contains("#EXT-X-MEDIA") && i < lines.Length - 2)
            {
                return lines[i + 2];
            }
        }
        return "";
    }
}
