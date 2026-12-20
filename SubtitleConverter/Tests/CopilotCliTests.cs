using StreamingTools.Copilot;

namespace Tests;

public class CopilotCliTests
{
    [Fact]
    public async Task TranscriptPrompt_IncludesTheCompleteTranscriptWithoutRequiringExternalFileAccess()
    {
        string transcriptFile = Path.Combine(Path.GetTempPath(), $"copilot-transcript-test-{Guid.NewGuid():N}.md");
        string transcript = "Transcript start\n" + new string('x', 40000) + "\nTranscript end";
        try
        {
            await File.WriteAllTextAsync(transcriptFile, transcript);
            var video = new Google.Apis.YouTube.v3.Data.Video
            {
                Snippet = new Google.Apis.YouTube.v3.Data.VideoSnippet { Title = "Example title" }
            };
            var buildPrompt = typeof(Keboo.Editor.YouTubeCommand).GetMethod(
                "BuildTranscriptDescriptionPrompt",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)
                ?? throw new InvalidOperationException("Transcript prompt builder was not found.");

            string prompt = Assert.IsType<string>(buildPrompt.Invoke(null, [video, transcriptFile]));

            Assert.Contains(transcript, prompt);
            Assert.Contains("Example title", prompt);
            Assert.DoesNotContain(transcriptFile, prompt);
        }
        finally
        {
            File.Delete(transcriptFile);
        }
    }

    [Fact]
    public async Task ExecutePromptAsync_ExtractsAssistantMessageAmidOtherOutput()
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var startInfo = CreateProcessStartInfo("""
            [Console]::Error.Write('diagnostic')
            [Console]::WriteLine('not a JSON event')
            [Console]::WriteLine('[]')
            [Console]::WriteLine('{"type":42}')
            [Console]::WriteLine('{"type":"assistant.message","data":null}')
            @{ type = 'session.start'; data = @{} } | ConvertTo-Json -Compress
            @{ type = 'assistant.message'; data = @{ content = '{"title":"Example"}' } } | ConvertTo-Json -Compress -Depth 5
            @{ type = 'result'; exitCode = 0 } | ConvertTo-Json -Compress
            """);

        CopilotPromptResult result = await CopilotCli.ExecutePromptAsync(startInfo, cancellation.Token);

        Assert.True(result.Success);
        Assert.Equal("diagnostic", result.StandardError);
        Assert.Equal("{\"title\":\"Example\"}", result.MessageContent);
    }

    [Fact]
    public async Task ExecutePromptAsync_PreservesJsonErrorsWrittenOnlyToStdout()
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var startInfo = CreateProcessStartInfo("""
            @{ type = 'session.error'; data = @{ message = 'Model is not available.' } } | ConvertTo-Json -Compress
            exit 1
            """);

        CopilotPromptResult result = await CopilotCli.ExecutePromptAsync(startInfo, cancellation.Token);
        using var diagnostics = new StringWriter();
        result.WriteDiagnostics(diagnostics);

        Assert.False(result.Success);
        Assert.Equal(1, result.ExitCode);
        Assert.Empty(result.StandardError);
        Assert.Contains("Copilot CLI exit code: 1", diagnostics.ToString());
        Assert.Contains("session.error", diagnostics.ToString());
        Assert.Contains("Model is not available.", diagnostics.ToString());
    }

    [Fact]
    public async Task ExecutePromptAsync_CancellationStopsTheChildProcess()
    {
        string processIdFile = Path.Combine(Path.GetTempPath(), $"copilot-test-{Guid.NewGuid():N}.pid");
        using var cancellation = new CancellationTokenSource();
        var startInfo = CreateProcessStartInfo($"""
            [System.IO.File]::WriteAllText('{processIdFile}.tmp', [string]$PID)
            [System.IO.File]::Move('{processIdFile}.tmp', '{processIdFile}')
            Start-Sleep -Seconds 30
            """);
        Task<CopilotPromptResult> execution = CopilotCli.ExecutePromptAsync(startInfo, cancellation.Token);

        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            while (!File.Exists(processIdFile))
            {
                await Task.Delay(20, timeout.Token);
            }
            int processId = int.Parse(await File.ReadAllTextAsync(processIdFile, timeout.Token));

            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => execution);

            Assert.Throws<ArgumentException>(() => Process.GetProcessById(processId));
        }
        finally
        {
            cancellation.Cancel();
            File.Delete(processIdFile);
            File.Delete($"{processIdFile}.tmp");
        }
    }

    [Theory]
    [InlineData("error: unknown option '--model'", "")]
    [InlineData("", "{\"type\":\"session.error\",\"data\":{\"message\":\"Authentication failed.\"}}")]
    [InlineData("A warning", "Invalid generated JSON")]
    [InlineData("", "")]
    public void WriteDiagnostics_ReportsBothStreamsOrExplicitlyReportsNoOutput(string standardError, string standardOutput)
    {
        var result = new CopilotPromptResult(1, standardOutput, standardError, null);
        using var diagnostics = new StringWriter();

        result.WriteDiagnostics(diagnostics);

        string output = diagnostics.ToString();
        Assert.Contains("Copilot CLI exit code: 1", output);
        if (standardError.Length > 0)
        {
            Assert.Contains(standardError, output);
        }
        if (standardOutput.Length > 0)
        {
            Assert.Contains(standardOutput, output);
        }
        if (standardError.Length == 0 && standardOutput.Length == 0)
        {
            Assert.Contains("Copilot CLI produced no output.", output);
        }
    }

    private static ProcessStartInfo CreateProcessStartInfo(string script)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = OperatingSystem.IsWindows() ? "powershell.exe" : "pwsh",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        startInfo.ArgumentList.Add("-NoLogo");
        startInfo.ArgumentList.Add("-NoProfile");
        startInfo.ArgumentList.Add("-NonInteractive");
        startInfo.ArgumentList.Add("-Command");
        startInfo.ArgumentList.Add(script);
        return startInfo;
    }
}
