using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace QuotaTray;

public sealed record FetchOutcome(
    List<QuotaGroup> Groups,
    string? AgyError,
    string? ClaudeError,
    bool AgyFetched,
    bool ClaudeFetched);

public sealed class QuotaFetcher
{
    private static readonly Regex SessionLineRegex = new(
        @"^Current session:\s*(\d+)%\s*used(?:\s*·\s*resets\s+(.+))?$",
        RegexOptions.Multiline | RegexOptions.Compiled);

    private static readonly Regex WeeklyLineRegex = new(
        @"^Current week \(all models\):\s*(\d+)%\s*used(?:\s*·\s*resets\s+(.+))?$",
        RegexOptions.Multiline | RegexOptions.Compiled);

    private static readonly Regex TrailingParenRegex = new(
        @"\s*\(.*\)$",
        RegexOptions.Compiled);

    private static readonly CultureInfo EnUsCulture = CultureInfo.GetCultureInfo("en-US");

    private static readonly string[] DateTimeFormatsWithDate =
    [
        "MMM d, h:mmtt",
        "MMM d, htt"
    ];

    private static readonly string[] DateTimeFormatsTimeOnly =
    [
        "h:mmtt",
        "htt"
    ];

    private List<QuotaGroup> _lastAgyGroups;
    private QuotaGroup _lastClaudeGroup;

    public QuotaFetcher(IEnumerable<QuotaGroup> initialGroups)
    {
        var list = initialGroups.ToList();
        _lastAgyGroups = list.Where(g => g.IsAgy).ToList();
        _lastClaudeGroup = list.FirstOrDefault(g => !g.IsAgy)
            ?? new QuotaGroup { Name = "Claude Pro", IsLoading = true, IsAgy = false };
    }

    public async Task<FetchOutcome> FetchAsync(bool fetchAgy, bool fetchClaude, CancellationToken ct)
    {
        Task<(List<QuotaGroup>? Groups, string? Error)>? agyTask = fetchAgy
            ? FetchAgyAsync(ct)
            : null;
        Task<QuotaGroup>? claudeTask = fetchClaude
            ? FetchClaudeAsync(ct)
            : null;

        if (agyTask is not null && claudeTask is not null)
        {
            await Task.WhenAll(agyTask, claudeTask).ConfigureAwait(false);
        }
        else if (agyTask is not null)
        {
            await agyTask.ConfigureAwait(false);
        }
        else if (claudeTask is not null)
        {
            await claudeTask.ConfigureAwait(false);
        }

        string? agyError = null;
        if (agyTask is not null)
        {
            var (agyGroups, rawAgyError) = agyTask.Result;
            if (rawAgyError is null && agyGroups is not null && agyGroups.Count > 0)
            {
                _lastAgyGroups = agyGroups;
            }
            else
            {
                string errMsg = ShortenError(rawAgyError ?? "No data from agy");
                agyError = errMsg;
                _lastAgyGroups = _lastAgyGroups
                    .Select(g => g.CloneWithError(errMsg))
                    .ToList();
            }
        }

        string? claudeError = null;
        if (claudeTask is not null)
        {
            var claudeResult = claudeTask.Result;
            if (claudeResult.Error is null)
            {
                _lastClaudeGroup = claudeResult;
            }
            else
            {
                string errMsg = ShortenError(claudeResult.Error);
                claudeError = errMsg;
                _lastClaudeGroup = _lastClaudeGroup.HasData
                    ? _lastClaudeGroup.CloneWithError(errMsg)
                    : new QuotaGroup
                    {
                        Name = "Claude Pro",
                        Error = errMsg,
                        UpdatedLocal = claudeResult.UpdatedLocal,
                        IsLoading = false,
                        IsAgy = false
                    };
            }
        }

        var combined = new List<QuotaGroup>(_lastAgyGroups.Count + 1);
        combined.AddRange(_lastAgyGroups);
        combined.Add(_lastClaudeGroup);
        return new FetchOutcome(combined, agyError, claudeError, fetchAgy, fetchClaude);
    }

    private static async Task<(List<QuotaGroup>? Groups, string? Error)> FetchAgyAsync(CancellationToken cancellationToken)
    {
        try
        {
            string fallback = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "agy", "bin", "agy.exe");

            string? exePath = ProcessRunner.ResolveExecutable("agy", fallback);
            if (exePath is null)
            {
                return (null, "agy.exe not found");
            }

            var run = await ProcessRunner.RunHiddenAsync(exePath, "usage", null, cancellationToken)
                .ConfigureAwait(false);

            if (!run.Success && string.IsNullOrWhiteSpace(run.StdOut))
            {
                string detail = !string.IsNullOrWhiteSpace(run.StdErr)
                    ? run.StdErr
                    : (run.ErrorMessage ?? $"agy failed (exit {run.ExitCode})");
                return (null, ShortenError(detail));
            }

            var parsed = ParseAgyUsage(run.StdOut, DateTime.Now);
            if (parsed.Count == 0 || !parsed.Any(g => g.HasData))
            {
                string detail = !string.IsNullOrWhiteSpace(run.StdErr)
                    ? run.StdErr
                    : (!string.IsNullOrWhiteSpace(run.StdOut) ? run.StdOut : (run.ErrorMessage ?? "agy returned no data"));
                return (null, ShortenError(detail));
            }

            return (parsed, null);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return (null, ShortenError(ex.Message));
        }
    }

    private static async Task<QuotaGroup> FetchClaudeAsync(CancellationToken cancellationToken)
    {
        try
        {
            string fallback = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".local", "bin", "claude.exe");

            string? exePath = ProcessRunner.ResolveExecutable("claude", fallback);
            if (exePath is null)
            {
                return new QuotaGroup
                {
                    Name = "Claude Pro",
                    Error = "claude.exe not found",
                    UpdatedLocal = DateTime.Now,
                    IsLoading = false,
                    IsAgy = false
                };
            }

            var run = await ProcessRunner.RunHiddenAsync(
                exePath,
                "-p \"/usage\" --output-format json --no-session-persistence",
                Path.GetTempPath(),
                cancellationToken).ConfigureAwait(false);

            if (!run.Success && string.IsNullOrWhiteSpace(run.StdOut))
            {
                string detail = !string.IsNullOrWhiteSpace(run.StdErr)
                    ? run.StdErr
                    : (run.ErrorMessage ?? $"claude failed (exit {run.ExitCode})");
                return new QuotaGroup
                {
                    Name = "Claude Pro",
                    Error = ShortenError(detail),
                    UpdatedLocal = DateTime.Now,
                    IsLoading = false,
                    IsAgy = false
                };
            }

            return ParseClaudeUsage(run.StdOut, run.StdErr, DateTime.Now);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new QuotaGroup
            {
                Name = "Claude Pro",
                Error = ShortenError(ex.Message),
                UpdatedLocal = DateTime.Now,
                IsLoading = false,
                IsAgy = false
            };
        }
    }

    public static List<QuotaGroup> ParseAgyUsage(string output, DateTime? nowLocal = null)
    {
        DateTime updated = nowLocal ?? DateTime.Now;
        var ordered = new List<QuotaGroup>();
        var byName = new Dictionary<string, QuotaGroup>(StringComparer.OrdinalIgnoreCase);

        if (string.IsNullOrEmpty(output))
        {
            return ordered;
        }

        string normalized = output.Replace("\r\n", "\n").Replace("\r", "\n");
        string[] lines = normalized.Split('\n');

        foreach (string rawLine in lines)
        {
            if (string.IsNullOrWhiteSpace(rawLine))
            {
                continue;
            }

            string[] parts = rawLine.Split('\t');
            if (parts.Length != 4)
            {
                continue;
            }

            string rawGroup = parts[0].Trim();
            string label = parts[1].Trim();
            string pctText = parts[2].Trim().TrimEnd('%').Trim();
            string resetText = parts[3].Trim();

            if (string.IsNullOrEmpty(rawGroup))
            {
                continue;
            }

            string displayName = MapAgyDisplayName(rawGroup);
            if (!byName.TryGetValue(displayName, out var group))
            {
                group = new QuotaGroup
                {
                    Name = displayName,
                    UpdatedLocal = updated,
                    IsLoading = false,
                    IsAgy = true
                };
                byName[displayName] = group;
                ordered.Add(group);
            }

            int? remaining = int.TryParse(pctText, NumberStyles.Integer, CultureInfo.InvariantCulture, out int pctVal)
                ? Math.Clamp(pctVal, 0, 100)
                : null;

            DateTime? resetLocal = null;
            string? resetRaw = null;

            if (!string.IsNullOrEmpty(resetText))
            {
                if (DateTimeOffset.TryParse(
                    resetText,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal,
                    out DateTimeOffset dto))
                {
                    if (dto.UtcDateTime.Year >= 2000)
                    {
                        resetLocal = dto.ToLocalTime().DateTime;
                    }
                }
                else
                {
                    resetRaw = resetText;
                }
            }

            var window = new QuotaWindow(remaining, resetLocal, resetRaw);

            if (label.Contains("Five Hour", StringComparison.OrdinalIgnoreCase))
            {
                group.FiveHour = window;
            }
            else if (label.Contains("Weekly", StringComparison.OrdinalIgnoreCase))
            {
                group.Weekly = window;
            }
        }

        return ordered;
    }

    public static QuotaGroup ParseClaudeUsage(string jsonOutput, string? stderr = null, DateTime? nowLocal = null)
    {
        DateTime now = nowLocal ?? DateTime.Now;
        var group = new QuotaGroup
        {
            Name = "Claude Pro",
            UpdatedLocal = now,
            IsLoading = false,
            IsAgy = false
        };

        if (string.IsNullOrWhiteSpace(jsonOutput))
        {
            group.Error = ShortenError(!string.IsNullOrWhiteSpace(stderr) ? stderr : "Claude returned no data");
            return group;
        }

        bool isError = false;
        string? resultText = null;

        try
        {
            using var doc = JsonDocument.Parse(jsonOutput);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                group.Error = ShortenError(!string.IsNullOrWhiteSpace(stderr) ? stderr : jsonOutput);
                return group;
            }

            if (doc.RootElement.TryGetProperty("is_error", out var isErrorProp)
                && (isErrorProp.ValueKind == JsonValueKind.True || isErrorProp.ValueKind == JsonValueKind.False))
            {
                isError = isErrorProp.GetBoolean();
            }

            if (doc.RootElement.TryGetProperty("result", out var resultProp)
                && resultProp.ValueKind == JsonValueKind.String)
            {
                resultText = resultProp.GetString();
            }
        }
        catch (JsonException)
        {
            string fallback = !string.IsNullOrWhiteSpace(stderr) ? stderr : jsonOutput;
            group.Error = ShortenError(fallback);
            return group;
        }

        if (isError)
        {
            string errSource = !string.IsNullOrWhiteSpace(resultText)
                ? resultText
                : (!string.IsNullOrWhiteSpace(stderr) ? stderr : "Claude returned is_error=true");
            group.Error = ShortenError(errSource);
            return group;
        }

        string text = (resultText ?? string.Empty).Replace("\r\n", "\n").Replace("\r", "\n");

        var sessionMatch = SessionLineRegex.Match(text);
        if (sessionMatch.Success && int.TryParse(sessionMatch.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int sessionUsed))
        {
            int remaining = Math.Clamp(100 - sessionUsed, 0, 100);
            string? rawReset = sessionMatch.Groups[2].Success ? sessionMatch.Groups[2].Value.Trim() : null;
            var (resetLocal, resetRaw) = ParseClaudeResetText(rawReset, now);
            group.FiveHour = new QuotaWindow(remaining, resetLocal, resetRaw);
        }

        var weeklyMatch = WeeklyLineRegex.Match(text);
        if (weeklyMatch.Success && int.TryParse(weeklyMatch.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int weeklyUsed))
        {
            int remaining = Math.Clamp(100 - weeklyUsed, 0, 100);
            string? rawReset = weeklyMatch.Groups[2].Success ? weeklyMatch.Groups[2].Value.Trim() : null;
            var (resetLocal, resetRaw) = ParseClaudeResetText(rawReset, now);
            group.Weekly = new QuotaWindow(remaining, resetLocal, resetRaw);
        }

        if (group.FiveHour is null && group.Weekly is null)
        {
            string errSource = !string.IsNullOrWhiteSpace(resultText)
                ? resultText
                : (!string.IsNullOrWhiteSpace(stderr) ? stderr : "No usage information found");
            group.Error = ShortenError(errSource);
        }

        return group;
    }

    private static (DateTime? ResetLocal, string? ResetRaw) ParseClaudeResetText(string? rawReset, DateTime nowLocal)
    {
        if (string.IsNullOrWhiteSpace(rawReset))
        {
            return (null, null);
        }

        string cleaned = TrailingParenRegex.Replace(rawReset, string.Empty).Trim().ToUpperInvariant();

        if (DateTime.TryParseExact(cleaned, DateTimeFormatsWithDate, EnUsCulture, DateTimeStyles.None, out DateTime parsedWithDate))
        {
            int year = nowLocal.Year;
            int day = Math.Min(parsedWithDate.Day, DateTime.DaysInMonth(year, parsedWithDate.Month));
            var candidate = new DateTime(year, parsedWithDate.Month, day, parsedWithDate.Hour, parsedWithDate.Minute, 0, DateTimeKind.Local);
            if (candidate < nowLocal.AddDays(-2))
            {
                int nextYear = year + 1;
                int nextDay = Math.Min(parsedWithDate.Day, DateTime.DaysInMonth(nextYear, parsedWithDate.Month));
                candidate = new DateTime(nextYear, parsedWithDate.Month, nextDay, parsedWithDate.Hour, parsedWithDate.Minute, 0, DateTimeKind.Local);
            }

            return (candidate, null);
        }

        if (DateTime.TryParseExact(cleaned, DateTimeFormatsTimeOnly, EnUsCulture, DateTimeStyles.None, out DateTime parsedTimeOnly))
        {
            var candidate = DateTime.SpecifyKind(nowLocal.Date.Add(parsedTimeOnly.TimeOfDay), DateTimeKind.Local);
            return (candidate, null);
        }

        return (null, rawReset.Trim());
    }

    private static string MapAgyDisplayName(string rawGroup)
    {
        if (rawGroup.Equals("Gemini Models", StringComparison.OrdinalIgnoreCase))
        {
            return "Gemini";
        }

        if (rawGroup.Equals("Claude and GPT models", StringComparison.OrdinalIgnoreCase))
        {
            return "Claude/GPT (agy)";
        }

        return rawGroup;
    }

    private static string ShortenError(string text)
    {
        string singleLine = Regex.Replace(text ?? string.Empty, @"\s+", " ").Trim();
        if (singleLine.Length <= 120)
        {
            return singleLine;
        }

        return singleLine[..120];
    }
}
