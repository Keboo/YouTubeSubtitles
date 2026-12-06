using System.Net;
using StreamingTools.Twitch;
using TwitchClient = StreamingTools.Twitch.Twitch;

namespace Tests.Twitch;

public class TwitchDownloadTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DownloadVideoFileAsync_UsesHttp2PlaybackRequestAndEscapesPlaylistParameters(bool useTemporaryFile)
    {
        const string videoId = "12345";
        const string token = """{"vod_id":"12345","opaque":"a+b&c=%2F#test"}""";
        const string signature = "test-signature";
        int requestCount = 0;
        using var handler = new StubHttpMessageHandler(async request =>
        {
            requestCount++;
            if (requestCount == 1)
            {
                Assert.Equal(HttpMethod.Post, request.Method);
                Assert.Equal("https://gql.twitch.tv/gql", request.RequestUri!.AbsoluteUri);
                Assert.Equal(HttpVersion.Version20, request.Version);
                Assert.Equal(HttpVersionPolicy.RequestVersionOrLower, request.VersionPolicy);
                Assert.Equal("kimne78kx3ncx6brgo4mv6wki5h1ko", Assert.Single(request.Headers.GetValues("Client-ID")));
                Assert.Equal("application/json", request.Content!.Headers.ContentType!.MediaType);
                Assert.Equal("utf-8", request.Content.Headers.ContentType.CharSet);

                using var payload = JsonDocument.Parse(await request.Content.ReadAsStringAsync());
                Assert.Equal("PlaybackAccessToken_Template", payload.RootElement.GetProperty("operationName").GetString());
                var variables = payload.RootElement.GetProperty("variables");
                Assert.Equal(videoId, variables.GetProperty("vodID").GetString());
                Assert.Equal("embed", variables.GetProperty("playerType").GetString());
                Assert.True(variables.GetProperty("isVod").GetBoolean());
                Assert.False(variables.GetProperty("isLive").GetBoolean());

                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(JsonSerializer.Serialize(new TwichAccessToken(
                        new TwitchAccessTokenData(new VideoPlaybackAccessToken(token, signature)))))
                };
            }

            Assert.Equal(2, requestCount);
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("usher.ttvnw.net", request.RequestUri!.Host);
            string[] parameters = request.RequestUri.Query.TrimStart('?').Split('&');
            Assert.Contains($"token={Uri.EscapeDataString(token)}", parameters);
            Assert.Contains($"sig={signature}", parameters);

            // Stop at the HTTP boundary so the test never starts ffmpeg.
            return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        });
        using var httpClient = new HttpClient(handler);
        var twitch = new TwitchClient(httpClient);

        var exception = await Assert.ThrowsAsync<HttpRequestException>(async () =>
        {
            if (useTemporaryFile)
            {
                await twitch.DownloadVideoFileAsync(videoId);
            }
            else
            {
                await twitch.DownloadVideoFileAsync(videoId, new FileInfo("unused.mp4"));
            }
        });

        Assert.Equal(HttpStatusCode.ServiceUnavailable, exception.StatusCode);
        Assert.Equal(2, requestCount);
    }

    [Theory]
    [InlineData("""{"data":{},"extensions":{"durationMilliseconds":52,"requestID":"test-request"}}""")]
    [InlineData("""{"data":{"videoPlaybackAccessToken":null}}""")]
    [InlineData("""{"data":{"videoPlaybackAccessToken":{"value":"token"}}}""")]
    [InlineData("""{"data":{"videoPlaybackAccessToken":{"signature":"signature"}}}""")]
    [InlineData("""{"data":{"videoPlaybackAccessToken":{"value":" ","signature":"signature"}}}""")]
    [InlineData("""{"data":{"videoPlaybackAccessToken":{"value":"token","signature":""}}}""")]
    public async Task DownloadVideoFileAsync_RejectsMissingOrIncompleteTokens(string responseBody)
    {
        int requestCount = 0;
        using var handler = new StubHttpMessageHandler(_ =>
        {
            requestCount++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(responseBody)
            });
        });
        using var httpClient = new HttpClient(handler);
        var twitch = new TwitchClient(httpClient);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => twitch.DownloadVideoFileAsync("12345", new FileInfo("unused.mp4")));

        Assert.Contains("playback access token for video 12345", exception.Message);
        Assert.Equal(1, requestCount);
    }

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> sendAsync) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => sendAsync(request);
    }
}
