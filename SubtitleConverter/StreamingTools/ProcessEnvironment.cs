namespace StreamingTools;

public static class ProcessEnvironment
{
    public static void LoadUserPath()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        string? userPath = Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.User);
        if (string.IsNullOrWhiteSpace(userPath))
        {
            return;
        }

        string? processPath = Environment.GetEnvironmentVariable("PATH");
        Environment.SetEnvironmentVariable("PATH", AppendUserPath(processPath, userPath), EnvironmentVariableTarget.Process);
    }

    internal static string AppendUserPath(string? processPath, string? userPath)
    {
        if (string.IsNullOrWhiteSpace(userPath))
        {
            return processPath ?? "";
        }

        var existingPaths = new HashSet<string>(
            (processPath ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            StringComparer.OrdinalIgnoreCase);
        string[] additionalPaths = Environment.ExpandEnvironmentVariables(userPath)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(existingPaths.Add)
            .ToArray();
        if (additionalPaths.Length == 0)
        {
            return processPath ?? "";
        }

        string suffix = string.Join(Path.PathSeparator, additionalPaths);
        if (string.IsNullOrEmpty(processPath))
        {
            return suffix;
        }

        return processPath.EndsWith(Path.PathSeparator)
            ? processPath + suffix
            : processPath + Path.PathSeparator + suffix;
    }
}
