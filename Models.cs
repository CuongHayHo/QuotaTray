using Microsoft.Win32;

namespace QuotaTray;

public enum QuotaSource
{
    Agy,
    Claude
}

public sealed class SourceHealth
{
    public int ConsecutiveFailures { get; set; }
    public string? LastError { get; set; }
    public DateTime NextAttemptUtc { get; set; }
    public bool Alerted { get; set; }
}

public record QuotaWindow(int? RemainingPercent, DateTime? ResetLocal, string? ResetRaw);

public class QuotaGroup
{
    public string Name { get; set; } = string.Empty;
    public QuotaWindow? FiveHour { get; set; }
    public QuotaWindow? Weekly { get; set; }
    public string? Error { get; set; }
    public DateTime UpdatedLocal { get; set; }
    public bool IsLoading { get; set; }
    public bool IsAgy { get; set; }
    public int FailureStreak { get; set; }
    public DateTime? NextRetryLocal { get; set; }

    public bool HasData => FiveHour is not null || Weekly is not null;
    public bool IsAlert => FailureStreak >= 3;

    public QuotaGroup CloneWithError(string error)
    {
        return new QuotaGroup
        {
            Name = Name,
            FiveHour = FiveHour,
            Weekly = Weekly,
            Error = error,
            UpdatedLocal = UpdatedLocal,
            IsLoading = false,
            IsAgy = IsAgy,
            FailureStreak = FailureStreak,
            NextRetryLocal = NextRetryLocal
        };
    }
}

public enum TaskbarEdge : uint
{
    Left = NativeMethods.ABE_LEFT,
    Top = NativeMethods.ABE_TOP,
    Right = NativeMethods.ABE_RIGHT,
    Bottom = NativeMethods.ABE_BOTTOM
}

public readonly record struct AppTheme(
    bool IsDark,
    Color SurfaceBack,
    Color SurfaceBorder,
    Color CardBack,
    Color TextPrimary,
    Color TextDim,
    Color HoverBack,
    Color ErrorText,
    Color ButtonBack,
    Color ButtonBorder)
{
    public static bool ReadSystemIsDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                writable: false);
            object? val = key?.GetValue("SystemUsesLightTheme");
            if (val is int intVal)
            {
                return intVal == 0;
            }
        }
        catch
        {
            // Default to dark theme on read failure.
        }

        return true;
    }

    public static AppTheme Current()
    {
        bool dark = ReadSystemIsDark();
        return dark
            ? new AppTheme(
                IsDark: true,
                SurfaceBack: Color.FromArgb(0x2B, 0x2B, 0x2B),
                SurfaceBorder: Color.FromArgb(0x45, 0x45, 0x45),
                CardBack: Color.FromArgb(0x33, 0x33, 0x33),
                TextPrimary: Color.FromArgb(0xF3, 0xF3, 0xF3),
                TextDim: Color.FromArgb(0xB8, 0xB8, 0xB8),
                HoverBack: Color.FromArgb(25, 255, 255, 255),
                ErrorText: Color.FromArgb(0xF0, 0x62, 0x67),
                ButtonBack: Color.FromArgb(0x3D, 0x3D, 0x3D),
                ButtonBorder: Color.FromArgb(0x5A, 0x5A, 0x5A))
            : new AppTheme(
                IsDark: false,
                SurfaceBack: Color.FromArgb(0xFF, 0xFF, 0xFF),
                SurfaceBorder: Color.FromArgb(0xD4, 0xD4, 0xD4),
                CardBack: Color.FromArgb(0xF6, 0xF6, 0xF6),
                TextPrimary: Color.FromArgb(0x1A, 0x1A, 0x1A),
                TextDim: Color.FromArgb(0x5A, 0x5A, 0x5A),
                HoverBack: Color.FromArgb(18, 0, 0, 0),
                ErrorText: Color.FromArgb(0xC9, 0x2A, 0x2A),
                ButtonBack: Color.FromArgb(0xEE, 0xEE, 0xEE),
                ButtonBorder: Color.FromArgb(0xC0, 0xC0, 0xC0));
    }
}
