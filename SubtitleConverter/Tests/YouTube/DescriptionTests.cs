using Xunit;
using StreamingTools.Data;
using StreamingTools.YouTube;

namespace Tests.YouTube;

public class DescriptionTests
{
    [Theory]
    [InlineData("42", "\"A description\"", "title")]
    [InlineData("[]", "\"A description\"", "title")]
    [InlineData("\"A title\"", "{}", "description")]
    [InlineData("\"A title\"", "true", "description")]
    public void GeneratedMetadata_WithNonStringFields_ReturnsErrorInsteadOfThrowing(
        string title, string description, string invalidField)
    {
        string json = $$"""
            {"title":{{title}},"description":{{description}},"tags":["C#"],"coverTitle":"Cover","coverProject":"Project","coverTech":"C#"}
            """;

        var (success, error) = ParseGeneratedMetadata(json);

        Assert.False(success);
        Assert.Contains(invalidField, error);
        Assert.Contains("not a string", error);
    }

    [Fact]
    public void GeneratedMetadata_WithOnlyReplacementMarker_RejectsEmptyDescription()
    {
        var (success, error) = ParseGeneratedMetadata("""
            {"title":"A title","description":"  ###TODO_DESCRIPTION###  ","tags":["C#"],"coverTitle":"Cover","coverProject":"Project","coverTech":"C#"}
            """);

        Assert.False(success);
        Assert.Contains("empty after removing the replacement marker", error);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GeneratedMetadata_WithValidJson_AcceptsPlainOrFencedOutput(bool fenced)
    {
        string json = """
            {"title":"A title","description":"A description","tags":["C#"],"coverTitle":"Cover","coverProject":"Project","coverTech":"C#"}
            """;
        if (fenced)
        {
            json = $"```json\n{json}\n```";
        }

        var (success, error) = ParseGeneratedMetadata(json);

        Assert.True(success, error);
        Assert.Empty(error);
    }

    private static (bool Success, string Error) ParseGeneratedMetadata(string json)
    {
        var parse = typeof(Keboo.Editor.YouTubeCommand).GetMethod(
            "TryParseGeneratedVideoUpdate",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)
            ?? throw new InvalidOperationException("Generated metadata parser was not found.");
        object?[] arguments = [json, null, null];
        bool success = Assert.IsType<bool>(parse.Invoke(null, arguments));
        return (success, Assert.IsType<string>(arguments[2]));
    }

    [Fact]
    public void Build_WithSharedLinks_IncludesLinksInDescription()
    {
        // Arrange
        var video = new Video
        {
            Id = 1,
            TwitchId = "12345",
            TwitchTitle = "Test Stream",
            TwitchDescription = "A test stream",
            TwitchStartTime = DateTimeOffset.UtcNow,
            SharedLinks = "https://github.com/Keboo/YouTubeSubtitles\nhttps://example.com"
        };

        // Act
        string description = Description.Build(video);

        // Assert
        Assert.Contains("Links shared during stream:", description);
        Assert.Contains("https://github.com/Keboo/YouTubeSubtitles", description);
        Assert.Contains("https://example.com", description);
    }

    [Fact]
    public void Build_WithoutSharedLinks_DoesNotIncludeLinksSection()
    {
        // Arrange
        var video = new Video
        {
            Id = 1,
            TwitchId = "12345",
            TwitchTitle = "Test Stream",
            TwitchDescription = "A test stream",
            TwitchStartTime = DateTimeOffset.UtcNow,
            SharedLinks = null
        };

        // Act
        string description = Description.Build(video);

        // Assert
        Assert.DoesNotContain("Links shared during stream:", description);
    }

    [Fact]
    public void Build_WithEmptySharedLinks_DoesNotIncludeLinksSection()
    {
        // Arrange
        var video = new Video
        {
            Id = 1,
            TwitchId = "12345",
            TwitchTitle = "Test Stream",
            TwitchDescription = "A test stream",
            TwitchStartTime = DateTimeOffset.UtcNow,
            SharedLinks = ""
        };

        // Act
        string description = Description.Build(video);

        // Assert
        Assert.DoesNotContain("Links shared during stream:", description);
    }

    [Fact]
    public void Build_WithWhitespaceSharedLinks_DoesNotIncludeLinksSection()
    {
        // Arrange
        var video = new Video
        {
            Id = 1,
            TwitchId = "12345",
            TwitchTitle = "Test Stream",
            TwitchDescription = "A test stream",
            TwitchStartTime = DateTimeOffset.UtcNow,
            SharedLinks = "   "
        };

        // Act
        string description = Description.Build(video);

        // Assert
        Assert.DoesNotContain("Links shared during stream:", description);
    }

    [Fact]
    public void GetDetails_ReturnsCorrectStructure()
    {
        // Arrange
        var video = new Video
        {
            Id = 1,
            TwitchId = "12345",
            TwitchTitle = "C# Programming Stream",
            TwitchDescription = "Testing C# features",
            TwitchStartTime = DateTimeOffset.Parse("2024-01-15"),
            SharedLinks = "https://docs.microsoft.com/dotnet"
        };

        // Act
        var details = Description.GetDetails(video);

        // Assert
        Assert.Equal("C# Programming Stream", details.Title);
        Assert.Contains("https://docs.microsoft.com/dotnet", details.Description);
        Assert.Contains("Links shared during stream:", details.Description);
        Assert.Contains("C#", details.Tags);
        Assert.Contains("programming", details.Tags);
    }
}
