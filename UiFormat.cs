using System.Globalization;

namespace QuotaTray;

/// <summary>English UI text and date/time formatting.</summary>
public static class UiFormat
{
    private static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-US");

    public static string FormatStripLine2(QuotaGroup group)
    {
        if (group.IsLoading)
        {
            return "loading…";
        }

        if (!group.HasData && group.Error is not null)
        {
            return "error";
        }

        string fh = group.FiveHour?.RemainingPercent is int f ? $"{f}%" : "–";
        string wk = group.Weekly?.RemainingPercent is int w ? $"{w}%" : "–";
        return $"5h {fh} · week {wk}";
    }

    public static string FormatVerticalShort(QuotaGroup group)
    {
        if (group.IsLoading)
        {
            return "…";
        }

        if (!group.HasData && group.Error is not null)
        {
            return "error";
        }

        string fh = group.FiveHour?.RemainingPercent is int f ? $"{f}%" : "–";
        string wk = group.Weekly?.RemainingPercent is int w ? $"{w}%" : "–";
        return $"{fh}/{wk}";
    }

    public static string? FormatReset(QuotaWindow? window, bool isAgy, DateTime nowLocal)
    {
        if (window is null)
        {
            return null;
        }

        if (window.ResetLocal is DateTime dt)
        {
            if (dt.Date == nowLocal.Date)
            {
                return $"resets {dt.ToString("HH:mm", En)}";
            }

            // e.g. "resets Sat Dec 12, 16:00"
            return $"resets {dt.ToString("ddd MMM d, HH:mm", En)}";
        }

        if (!string.IsNullOrWhiteSpace(window.ResetRaw))
        {
            return $"resets {window.ResetRaw}";
        }

        if (isAgy)
        {
            return "not used yet";
        }

        return null;
    }

    public static string FormatWindowDetail(QuotaWindow? window, bool isAgy, DateTime nowLocal)
    {
        if (window is null)
        {
            return "–";
        }

        string pctPart = window.RemainingPercent.HasValue
            ? $"{window.RemainingPercent.Value}% left"
            : "– left";

        string? resetPart = FormatReset(window, isAgy, nowLocal);
        return resetPart is not null
            ? $"{pctPart} · {resetPart}"
            : pctPart;
    }

    public static string FormatPopupFooter(DateTime updatedLocal, int refreshMinutes = 5)
    {
        int minutes = Math.Clamp(refreshMinutes, 1, 240);
        string every = minutes == 1 ? "every minute" : $"every {minutes} min";
        if (updatedLocal == default)
        {
            return $"Loading… · refreshes {every}";
        }

        return $"Updated {updatedLocal.ToString("HH:mm:ss", En)} · refreshes {every}";
    }

    public static string FormatMainUpdated(DateTime updatedLocal)
    {
        if (updatedLocal == default)
        {
            return "Updating…";
        }

        return $"Updated at {updatedLocal.ToString("HH:mm:ss", En)}";
    }
}
