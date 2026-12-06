namespace QuotaTray;

public sealed record Palette(
    bool IsDark,
    Color WindowBack,
    Color CardBack,
    Color CardBackHover,
    Color CardBorderTop,
    Color CardBorderBottom,
    Color TextPrimary,
    Color TextDim,
    Color TextFaint,
    Color Accent,
    Color ButtonBack,
    Color ButtonBackHover,
    Color ButtonBackPressed,
    Color ButtonBorderTop,
    Color ButtonBorderBottom,
    Color PrimaryButtonBack,
    Color PrimaryButtonHover,
    Color PrimaryButtonPressed,
    Color PrimaryButtonText,
    Color Divider,
    Color ErrorText,
    Color RingTrack)
{
    public static readonly Palette Dark = new(
        IsDark: true,
        WindowBack: Color.FromArgb(0x17, 0x1B, 0x26),
        CardBack: Color.FromArgb(0x22, 0x28, 0x38),
        CardBackHover: Color.FromArgb(0x28, 0x30, 0x44),
        CardBorderTop: Color.FromArgb(0x34, 0x3C, 0x52),
        CardBorderBottom: Color.FromArgb(0x10, 0x13, 0x1B),
        TextPrimary: Color.FromArgb(0xEE, 0xF1, 0xF8),
        TextDim: Color.FromArgb(0x97, 0xA1, 0xB8),
        TextFaint: Color.FromArgb(0x6B, 0x75, 0x90),
        Accent: Color.FromArgb(0x7A, 0xA2, 0xF7),
        ButtonBack: Color.FromArgb(0x2B, 0x32, 0x47),
        ButtonBackHover: Color.FromArgb(0x34, 0x3C, 0x55),
        ButtonBackPressed: Color.FromArgb(0x1E, 0x24, 0x33),
        ButtonBorderTop: Color.FromArgb(0x43, 0x4C, 0x66),
        ButtonBorderBottom: Color.FromArgb(0x12, 0x15, 0x1E),
        PrimaryButtonBack: Color.FromArgb(0x4C, 0x6E, 0xF5),
        PrimaryButtonHover: Color.FromArgb(0x5B, 0x7B, 0xFF),
        PrimaryButtonPressed: Color.FromArgb(0x3F, 0x5B, 0xD8),
        PrimaryButtonText: Color.FromArgb(0xFF, 0xFF, 0xFF),
        Divider: Color.FromArgb(0x2A, 0x31, 0x45),
        ErrorText: Color.FromArgb(0xFF, 0x7A, 0x85),
        RingTrack: Color.FromArgb(40, 255, 255, 255));

    public static readonly Palette Light = new(
        IsDark: false,
        WindowBack: Color.FromArgb(0xEE, 0xF1, 0xF7),
        CardBack: Color.FromArgb(0xFF, 0xFF, 0xFF),
        CardBackHover: Color.FromArgb(0xF6, 0xF8, 0xFC),
        CardBorderTop: Color.FromArgb(0xFF, 0xFF, 0xFF),
        CardBorderBottom: Color.FromArgb(0xCD, 0xD3, 0xE1),
        TextPrimary: Color.FromArgb(0x1C, 0x22, 0x33),
        TextDim: Color.FromArgb(0x5B, 0x64, 0x78),
        TextFaint: Color.FromArgb(0x8A, 0x93, 0xA8),
        Accent: Color.FromArgb(0x4C, 0x6E, 0xF5),
        ButtonBack: Color.FromArgb(0xF4, 0xF6, 0xFB),
        ButtonBackHover: Color.FromArgb(0xE9, 0xED, 0xF6),
        ButtonBackPressed: Color.FromArgb(0xDD, 0xE3, 0xEF),
        ButtonBorderTop: Color.FromArgb(0xFF, 0xFF, 0xFF),
        ButtonBorderBottom: Color.FromArgb(0xC3, 0xCA, 0xD9),
        PrimaryButtonBack: Color.FromArgb(0x4C, 0x6E, 0xF5),
        PrimaryButtonHover: Color.FromArgb(0x5B, 0x7B, 0xFF),
        PrimaryButtonPressed: Color.FromArgb(0x3F, 0x5B, 0xD8),
        PrimaryButtonText: Color.FromArgb(0xFF, 0xFF, 0xFF),
        Divider: Color.FromArgb(0xDC, 0xE1, 0xEC),
        ErrorText: Color.FromArgb(0xD6, 0x33, 0x6C),
        RingTrack: Color.FromArgb(30, 0, 0, 0));

    public static Palette ForMode(bool isDark) => isDark ? Dark : Light;

    public static Palette Current() => ForMode(AppTheme.ReadSystemIsDark());
}
