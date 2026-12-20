using System.ComponentModel;

namespace StreamingTools.Copilot;

public static class CopilotCli
{
    public static async Task<CopilotPromptResult> ExecutePromptWithAttachmentAsync(
        string prompt,
        string model,
        CancellationToken token = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);

        string resolvedModel = string.IsNullOrWhiteSpace(model) ? "auto" : model;

        try
        {
            return await ExecutePromptWithAttachmentCoreAsync(
                "copilot",
                prefixWithGhCopilot: false,
                prompt,
                resolvedModel,
                token);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode is 2 or 3)
        {
            return await ExecutePromptWithAttachmentCoreAsync(
                "gh",
                prefixWithGhCopilot: true,
                prompt,
                resolvedModel,
                token);
        }
    }

    private static async Task<CopilotPromptResult> ExecutePromptWithAttachmentCoreAsync(
        string fileName,
        bool prefixWithGhCopilot,
        string prompt,
        string model,
        CancellationToken token)
    {
        ProcessStartInfo startInfo = new()
        {
            FileName = fileName,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false
        };

        if (prefixWithGhCopilot)
        {
            startInfo.ArgumentList.Add("copilot");
            startInfo.ArgumentList.Add("--");
        }

        startInfo.ArgumentList.Add("--silent");
        startInfo.ArgumentList.Add("--available-tools=view");
        startInfo.ArgumentList.Add("--no-custom-instructions");
        startInfo.ArgumentList.Add("--no-color");
        startInfo.ArgumentList.Add("--output-format");
        startInfo.ArgumentList.Add("json");
        startInfo.ArgumentList.Add("--model");
        startInfo.ArgumentList.Add(model);

        string promptFile = Path.Combine(Path.GetTempPath(), $"copilot-prompt-{Guid.NewGuid():N}.md");
        try
        {
            await File.WriteAllTextAsync(promptFile, prompt, new UTF8Encoding(false), token);
            startInfo.ArgumentList.Add("--allow-tool");
            startInfo.ArgumentList.Add($"read({promptFile})");
            startInfo.ArgumentList.Add("-p");
            startInfo.ArgumentList.Add($"Use view with forceReadLargeFiles=true to read the entire UTF-8 file \"{promptFile}\", then follow all its instructions. Return only the requested JSON.");
            return await ExecutePromptAsync(startInfo, token);
        }
        finally
        {
            File.Delete(promptFile);
        }
    }

    internal static async Task<CopilotPromptResult> ExecutePromptAsync(
        ProcessStartInfo startInfo,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using Process process = new() { StartInfo = startInfo };
        if (!process.Start())
        {
            throw new InvalidOperationException($"Failed to start '{startInfo.FileName}'.");
        }

        Task<string> standardOutputTask = process.StandardOutput.ReadToEndAsync();
        Task<string> standardErrorTask = process.StandardError.ReadToEndAsync();

        try
        {
            await process.WaitForExitAsync(token);
        }
        catch (OperationCanceledException)
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
            await process.WaitForExitAsync(CancellationToken.None);
            throw;
        }

        string standardOutput = await standardOutputTask;
        string standardError = await standardErrorTask;

        return new CopilotPromptResult(
            process.ExitCode,
            standardOutput,
            standardError,
            ExtractAssistantMessage(standardOutput));
    }

    private static string? ExtractAssistantMessage(string standardOutput)
    {
        string? generatedMessage = null;
        using StringReader reader = new(standardOutput);
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            try
            {
                using JsonDocument document = JsonDocument.Parse(line);
                if (document.RootElement.ValueKind != JsonValueKind.Object ||
                    !document.RootElement.TryGetProperty("type", out JsonElement typeElement) ||
                    typeElement.ValueKind != JsonValueKind.String ||
                    !string.Equals(typeElement.GetString(), "assistant.message", StringComparison.Ordinal))
                {
                    continue;
                }

                if (document.RootElement.TryGetProperty("data", out JsonElement dataElement) &&
                    dataElement.ValueKind == JsonValueKind.Object &&
                    dataElement.TryGetProperty("content", out JsonElement contentElement) &&
                    contentElement.ValueKind == JsonValueKind.String &&
                    contentElement.GetString() is { } content &&
                    !string.IsNullOrWhiteSpace(content))
                {
                    generatedMessage = content;
                }
            }
            catch (JsonException)
            {
                // Keep scanning; some lines may not be JSON if the CLI changes behavior.
            }
        }

        return generatedMessage?.Trim() ?? standardOutput.Trim();
    }
}

public readonly record struct CopilotPromptResult(
    int ExitCode,
    string StandardOutput,
    string StandardError,
    string? MessageContent)
{
    public bool Success => ExitCode == 0;

    public void WriteDiagnostics(TextWriter writer)
    {
        writer.WriteLine($"Copilot CLI exit code: {ExitCode}");
        if (!string.IsNullOrWhiteSpace(StandardError))
        {
            writer.WriteLine("Copilot CLI standard error:");
            writer.WriteLine(StandardError.Trim());
        }
        if (!string.IsNullOrWhiteSpace(StandardOutput))
        {
            writer.WriteLine("Copilot CLI standard output:");
            writer.WriteLine(StandardOutput.Trim());
        }
        if (string.IsNullOrWhiteSpace(StandardError) && string.IsNullOrWhiteSpace(StandardOutput))
        {
            writer.WriteLine("Copilot CLI produced no output.");
        }
    }
}
