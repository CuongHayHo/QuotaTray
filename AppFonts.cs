using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace QuotaTray;

/// <summary>
/// Loads the embedded Nunito Black font (SIL OFL, see Fonts/OFL.txt) for the whole app, without
/// installing it in Windows. It is registered twice: with GDI+ (PrivateFontCollection) for custom
/// painting, and with GDI (AddFontMemResourceEx, private to this process) so standard WinForms
/// controls, which draw text through GDI, can resolve the same family by name.
/// </summary>
internal static class AppFonts
{
    private const string ResourceName = "QuotaTray.Fonts.Nunito-Black.ttf";
    private static readonly Lazy<FontFamily?> Rounded = new(LoadRounded);
    private static readonly Lazy<Font> SharedUi = new(() => CreateUi(9f));

    // GDI+ and GDI read font data lazily, so the collection and its memory live for the whole process.
    private static PrivateFontCollection? _collection;
    private static IntPtr _fontMemory;

    [DllImport("gdi32.dll")]
    private static extern IntPtr AddFontMemResourceEx(IntPtr pbFont, uint cbFont, IntPtr pdv, ref uint pcFonts);

    /// <summary>Rounded font at the given pixel size (for custom painting), or Segoe UI Bold as a fallback.</summary>
    public static Font CreateRoundedBold(float pixelSize) => Create(pixelSize, GraphicsUnit.Pixel);

    /// <summary>Rounded font in points for WinForms controls (scaled by the form's DPI handling).</summary>
    public static Font CreateUi(float points) => Create(points, GraphicsUnit.Point);

    /// <summary>Shared 9 pt UI font for menus; never dispose it.</summary>
    public static Font MenuFont => SharedUi.Value;

    private static Font Create(float size, GraphicsUnit unit)
    {
        FontFamily? family = Rounded.Value;
        if (family is not null)
        {
            FontStyle style = family.IsStyleAvailable(FontStyle.Regular) ? FontStyle.Regular : FontStyle.Bold;
            return new Font(family, size, style, unit);
        }

        return new Font("Segoe UI", size, FontStyle.Bold, unit);
    }

    private static FontFamily? LoadRounded()
    {
        try
        {
            using Stream? stream = typeof(AppFonts).Assembly.GetManifestResourceStream(ResourceName);
            if (stream is null)
            {
                return null;
            }

            byte[] data = new byte[stream.Length];
            stream.ReadExactly(data);

            _fontMemory = Marshal.AllocCoTaskMem(data.Length);
            Marshal.Copy(data, 0, _fontMemory, data.Length);

            uint installed = 0;
            AddFontMemResourceEx(_fontMemory, (uint)data.Length, IntPtr.Zero, ref installed);

            _collection = new PrivateFontCollection();
            _collection.AddMemoryFont(_fontMemory, data.Length);
            return _collection.Families.Length > 0 ? _collection.Families[0] : null;
        }
        catch (Exception ex)
        {
            Program.LogError("AppFonts.LoadRounded", ex);
            return null;
        }
    }
}
