using StreamingTools;

namespace Tests;

public class ProcessEnvironmentTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AppendUserPath_PreservesPrecedenceAndAddsOnlyMissingEntries(bool hasTrailingSeparator)
    {
        string processPath = string.Join(Path.PathSeparator, "tools", "custom");
        if (hasTrailingSeparator)
        {
            processPath += Path.PathSeparator;
        }
        string userPath = string.Join(Path.PathSeparator, "CUSTOM", "ffmpeg", "FFMPEG", "copilot");

        string merged = ProcessEnvironment.AppendUserPath(processPath, userPath);

        Assert.Equal(string.Join(Path.PathSeparator, "tools", "custom", "ffmpeg", "copilot"), merged);
        Assert.Equal(merged, ProcessEnvironment.AppendUserPath(merged, userPath));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void AppendUserPath_WithoutUserPath_PreservesInheritedPath(string? userPath)
    {
        string processPath = string.Join(Path.PathSeparator, "tools", "", "tools", "");

        string merged = ProcessEnvironment.AppendUserPath(processPath, userPath);

        Assert.Equal(processPath, merged);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void AppendUserPath_WithoutInheritedPath_UsesUserPathWithoutLeadingEmptyEntry(string? processPath)
    {
        string userPath = string.Join(Path.PathSeparator, "", "ffmpeg", "copilot", "");

        string merged = ProcessEnvironment.AppendUserPath(processPath, userPath);

        Assert.Equal(string.Join(Path.PathSeparator, "ffmpeg", "copilot"), merged);
    }
}
