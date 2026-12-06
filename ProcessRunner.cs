using System.Diagnostics;
using System.Text;

namespace QuotaTray;

public sealed record ProcessRunResult(
    bool Success,
    int ExitCode,
    string StdOut,
    string StdErr,
    string? ErrorMessage);

public static class ProcessRunner
{
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(90);

    public static string? ResolveExecutable(string commandName, string fallbackFullPath)
    {
        string? pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrWhiteSpace(pathEnv))
        {
            string[] dirs = pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
            foreach (string rawDir in dirs)
            {
                string dir = rawDir.Trim().Trim('"');
                if (string.IsNullOrWhiteSpace(dir))
                {
                    continue;
                }

                string? found = TryFindInDirectory(dir, commandName);
                if (found is not null)
                {
                    return found;
                }
            }
        }

        string expandedFallback = Environment.ExpandEnvironmentVariables(fallbackFullPath);
        if (File.Exists(expandedFallback))
        {
            return expandedFallback;
        }

        return null;
    }

    private static string? TryFindInDirectory(string dir, string commandName)
    {
        try
        {
            string[] candidates =
            [
                Path.Combine(dir, commandName + ".exe"),
                Path.Combine(dir, commandName + ".cmd")
            ];

            foreach (string candidate in candidates)
            {
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }
        catch
        {
            // Ignore malformed PATH entries.
        }

        return null;
    }

    public static async Task<ProcessRunResult> RunHiddenAsync(
        string executablePath,
        string arguments,
        string? workingDirectory,
        CancellationToken cancellationToken)
    {
        var psi = new ProcessStartInfo
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        if (!string.IsNullOrWhiteSpace(workingDirectory))
        {
            psi.WorkingDirectory = workingDirectory;
        }

        if (executablePath.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase)
            || executablePath.EndsWith(".bat", StringComparison.OrdinalIgnoreCase))
        {
            psi.FileName = Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe";
            psi.Arguments = $"/d /s /c \"\"{executablePath}\" {arguments}\"";
        }
        else
        {
            psi.FileName = executablePath;
            psi.Arguments = arguments;
        }

        using var process = new Process { StartInfo = psi };
        try
        {
            if (!process.Start())
            {
                return new ProcessRunResult(false, -1, string.Empty, string.Empty, $"Could not start {Path.GetFileName(executablePath)}");
            }
        }
        catch (Exception ex)
        {
            return new ProcessRunResult(false, -1, string.Empty, string.Empty, ex.Message);
        }

        try
        {
            process.StandardInput.Close();
        }
        catch
        {
            // Ignore if process exited before stdin was closed.
        }

        using var timeoutCts = new CancellationTokenSource(DefaultTimeout);
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);

        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = process.StandardError.ReadToEndAsync();

        try
        {
            await process.WaitForExitAsync(linkedCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            TryKillProcessTree(process);

            if (timeoutCts.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                return new ProcessRunResult(
                    false,
                    -1,
                    string.Empty,
                    string.Empty,
                    $"Timed out after {(int)DefaultTimeout.TotalSeconds}s");
            }

            throw;
        }

        string stdout = string.Empty;
        string stderr = string.Empty;
        try
        {
            await Task.WhenAll(stdoutTask, stderrTask).ConfigureAwait(false);
            stdout = stdoutTask.Result;
            stderr = stderrTask.Result;
        }
        catch
        {
            // Ignore stream read errors after exit.
        }

        return new ProcessRunResult(
            process.ExitCode == 0,
            process.ExitCode,
            stdout,
            stderr,
            process.ExitCode == 0 ? null : $"Exit code {process.ExitCode}");
    }

    private static void TryKillProcessTree(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch
        {
            // Ignore kill races if process already exited.
        }
    }
}
