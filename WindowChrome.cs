using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace AtolyeChat;

/// <summary>
/// Windows 11'in kendi başlık çubuğu rengini (DWM) ayarlar.
/// Uygulamanın tema rengi değişince tüm pencereler bu renge uyar.
/// </summary>
public static class WindowChrome
{
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE_OLD = 19;
    private const int DWMWA_BORDER_COLOR = 34;
    private const int DWMWA_CAPTION_COLOR = 35;
    private const int DWMWA_TEXT_COLOR = 36;

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref uint value, int size);

    /// <summary>Uygulamanın başlık çubuğu rengi (tema renginden türetilir).</summary>
    public static Color CaptionColor { get; private set; } = Color.FromRgb(0x10, 0x13, 0x1C);

    /// <summary>Başlık yazısı / simge rengi.</summary>
    public static Color CaptionTextColor { get; private set; } = Colors.White;

    /// <summary>Pencere kenarlığı rengi.</summary>
    public static Color BorderColor { get; private set; } = Color.FromRgb(0x2A, 0x33, 0x48);

    /// <summary>Tema vurgu rengini ayarlar; açık pencerelere hemen uygular.</summary>
    public static void SetAccent(Color accent) => ApplyPalette(AppTheme.IsDark, accent);

    /// <summary>Moda göre başlık rengini tüm pencerelerde günceller.</summary>
    public static void ApplyForMode(bool dark) => ApplyPalette(dark, AppTheme.AccentColor);

    private static void ApplyPalette(bool dark, Color accent)
    {
        // Mod ve vurgu rengi aynı paletten hesaplanır; aksan güncellemesi
        // açık modun başlık rengini tekrar koyuya çevirmemelidir.
        var panelColor = ((SolidColorBrush)ChatTheme.PanelBg).Color;
        // Match the room header and sidebar exactly in dark themes.
        CaptionColor = dark ? panelColor : Mix(accent, panelColor, 0.97);
        BorderColor = ((SolidColorBrush)ChatTheme.BorderStrong).Color;
        CaptionTextColor = ((SolidColorBrush)ChatTheme.Text).Color;

        if (Application.Current == null)
            return;

        foreach (Window w in Application.Current.Windows)
            Apply(w);
    }

    /// <summary>Tek bir pencereye (yeni açılan pencereler dahil) başlık rengini uygular.</summary>
    public static void Apply(Window window)
    {
        if (window == null)
            return;

        try
        {
            var helper = new WindowInteropHelper(window);
            IntPtr hwnd = helper.Handle;
            if (hwnd == IntPtr.Zero)
            {
                // Pencere henüz oluşmadıysa SourceInitialized'da tekrar dene.
                window.SourceInitialized -= Window_SourceInitialized;
                window.SourceInitialized += Window_SourceInitialized;
                return;
            }

            ApplyToHandle(hwnd);
        }
        catch
        {
            // DWM yoksa (ör. uzak masaüstü) sessizce geç.
        }
    }

    private static void Window_SourceInitialized(object? sender, EventArgs e)
    {
        if (sender is Window w)
        {
            w.SourceInitialized -= Window_SourceInitialized;
            Apply(w);
        }
    }

    private static void ApplyToHandle(IntPtr hwnd)
    {
        int dark = AppTheme.IsDark ? 1 : 0;
        if (DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int)) != 0)
            DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE_OLD, ref dark, sizeof(int));

        // COLORREF = 0x00BBGGRR
        uint caption = ToColorRef(CaptionColor);
        uint text = ToColorRef(CaptionTextColor);
        uint border = ToColorRef(BorderColor);

        DwmSetWindowAttribute(hwnd, DWMWA_CAPTION_COLOR, ref caption, sizeof(uint));
        DwmSetWindowAttribute(hwnd, DWMWA_TEXT_COLOR, ref text, sizeof(uint));
        DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, ref border, sizeof(uint));
    }

    private static uint ToColorRef(Color c) =>
        (uint)(c.R | (c.G << 8) | (c.B << 16));

    private static Color Mix(Color a, Color b, double amountOfB)
    {
        double t = Math.Clamp(amountOfB, 0, 1);
        return Color.FromRgb(
            (byte)(a.R + (b.R - a.R) * t),
            (byte)(a.G + (b.G - a.G) * t),
            (byte)(a.B + (b.B - a.B) * t));
    }
}
