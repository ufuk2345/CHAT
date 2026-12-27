using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace AtolyeChat;

/// <summary>
/// Uygulamanın vurgu (tema) rengi. Yönetici girişiyle varsayılan kırmızıya döner,
/// sonradan sol üstteki renk düğmesinden değiştirilebilir.
/// </summary>
public static class AppTheme
{
    public const string DefaultAdminAccentHex = "#E53935";   // Kırmızı
    public const string DefaultUserAccentHex = "#8092BF";    // Mavi (Premium primary)

    /// <summary>Renk değişince tetiklenir (başlık çubuğu, düğmeler...).</summary>
    public static event Action<Color>? AccentChanged;

    /// <summary>Koyu/açık tema değişince tetiklenir (pencereler yeniden çizilir).</summary>
    public static event Action? ThemeChanged;

    /// <summary>Koyu tema mı? (varsayılan: koyu)</summary>
    public static bool IsDark => ChatTheme.IsDark;

    /// <summary>Koyu/açık temayı değiştirir.</summary>
    public static void SetDark(bool dark)
    {
        ThemeLibrary.Apply(AppSettings.Current.ThemeId, dark, AppSettings.Current.CustomAccent, AppSettings.Current.CustomBackground);
    }

    public static string AccentHex { get; private set; } = DefaultUserAccentHex;

    public static Color AccentColor =>
        (Color)ColorConverter.ConvertFromString(AccentHex);

    public static SolidColorBrush AccentBrush => ChatTheme.Make(AccentHex);

    public static void SetAccent(string hex, bool notify = true)
    {
        if (string.IsNullOrWhiteSpace(hex))
            return;

        Color color;
        try
        {
            color = (Color)ColorConverter.ConvertFromString(hex);
        }
        catch
        {
            return;
        }

        string normalized = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
        // Direct accent overrides (including the existing admin accent) must
        // update the same palette, not just the button and title-bar colors.
        if (!string.Equals(ChatTheme.AccentHex, normalized, StringComparison.OrdinalIgnoreCase))
        {
            var data = ThemeLibrary.CurrentTheme ?? ThemeLibrary.Themes[0];
            var preset = ThemeLibrary.FindPreset(data.Id) ?? ThemeLibrary.Presets[0];
            string background = !string.IsNullOrWhiteSpace(AppSettings.Current.CustomBackground)
                ? AppSettings.Current.CustomBackground! : (IsDark ? data.ChatBackground : preset.LightBackgroundHex);
            try { ChatTheme.ApplyThemeData(data, normalized, background, IsDark); }
            catch { ChatTheme.ApplyThemeData(data, normalized, IsDark ? data.ChatBackground : preset.LightBackgroundHex, IsDark); }
        }

        AccentHex = normalized;
        WindowChrome.SetAccent(color);

        if (notify)
        {
            AccentChanged?.Invoke(color);
            ThemeChanged?.Invoke();
        }
    }
}

/// <summary>Seçilebilir vurgu renkleri.</summary>
public static class AccentPresets
{
    public sealed record Preset(string Hex, string Label);

    public static readonly Preset[] All =
    {
        new("#E53935", "Kırmızı"),
        new("#FF7043", "Turuncu"),
        new("#FFB300", "Amber"),
        new("#FFD54F", "Altın"),
        new("#CDDC39", "Lime"),
        new("#43A047", "Yeşil"),
        new("#00BFA5", "Zümrüt"),
        new("#26A69A", "Turkuaz"),
        new("#00BCD4", "Camgöbeği"),
        new("#29B6F6", "Açık Mavi"),
        new("#1E88E5", "Mavi"),
        new("#5865F2", "Indigo"),
        new("#5E35B1", "Lacivert"),
        new("#7E57C2", "Mor"),
        new("#AB47BC", "Orkide"),
        new("#EC407A", "Pembe"),
        new("#D81B60", "Fuksya"),
        new("#8D6E63", "Kahve"),
        new("#607D8B", "Slate"),
        new("#78909C", "Gri"),
        new("#546E7A", "Füme"),
        new("#37474F", "Antrasit"),
    };
}

/// <summary>Yönetici şifresi: düz metin değil, PBKDF2-SHA256 özeti olarak saklanır.</summary>
public static class AdminAuth
{
    private const int Iterations = 100_000;
    private static readonly byte[] Salt =
    {
        0x41, 0x74, 0x6F, 0x6C, 0x79, 0x65, 0x43, 0x68,
        0x61, 0x74, 0x2D, 0x43, 0x48, 0x41, 0x54, 0x2D
    };

    public static bool Verify(string? password)
    {
        if (string.IsNullOrEmpty(password)) return false;

        // Özel derleme kaynağı yoksa yönetici erişimi kapalı kalır.
        using var stream = typeof(AdminAuth).Assembly.GetManifestResourceStream("CHAT.AdminVerifier");
        if (stream is null || stream.Length != 32) return false;

        Span<byte> expected = stackalloc byte[32];
        Span<byte> actual = stackalloc byte[32];
        stream.ReadExactly(expected);
        Rfc2898DeriveBytes.Pbkdf2(password.AsSpan(), Salt, actual, Iterations, HashAlgorithmName.SHA256);
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }
}

/// <summary>Koyu temalı, açılır animasyonlu pencere iskeleti.</summary>
public static class DialogKit
{
    public static Window CreateWindow(string title, double width, Window? owner = null)
    {
        var w = new Window
        {
            Title = title,
            Width = width,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = owner == null
                ? WindowStartupLocation.CenterScreen
                : WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.NoResize,
            Background = ChatTheme.WindowBg,
            WindowStyle = WindowStyle.SingleBorderWindow,
            FontFamily = new FontFamily("Segoe UI"),
            Owner = owner,
            ShowInTaskbar = false,
            SnapsToDevicePixels = true,
            UseLayoutRounding = true
        };

        // Tıklama testleri için pencere adı (otomasyon: bot maçı diyalogları)
        w.Tag = title;

        ApplyWindowStyle(w);
        return w;
    }

    public static void ApplyWindowStyle(Window window)
    {
        window.WindowStyle = WindowStyle.SingleBorderWindow;
        window.FontFamily = new FontFamily("Segoe UI");
        if (window.Owner != null)
            window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        window.UseLayoutRounding = true;
        window.SnapsToDevicePixels = true;
        TextOptions.SetTextFormattingMode(window, TextFormattingMode.Display);
        WindowChrome.Apply(window);
    }

    public static Border CreateCard(double padding = 24) => new()
    {
        Background = ChatTheme.PanelBg,
        Padding = new Thickness(padding)
    };

    public static TextBlock Title(string text) => new()
    {
        Text = text,
        Foreground = ChatTheme.Text,
        FontSize = 16,
        FontWeight = FontWeights.Bold,
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 0, 0, 4)
    };

    public static TextBlock Hint(string text) => new()
    {
        Text = text,
        Foreground = ChatTheme.TextMuted,
        FontSize = 12,
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 0, 0, 12)
    };

    public static TextBlock Label(string text) => new()
    {
        Text = text,
        Foreground = ChatTheme.TextMuted,
        FontSize = 11.5,
        FontWeight = FontWeights.SemiBold,
        Margin = new Thickness(0, 8, 0, 5)
    };

    /// <summary>Ortak giriş kutusu stili (her yerde bu kullanılır).</summary>
    public static TextBox Input(string? text = null) => new()
    {
        Style = ControlStyles.TextBoxStyle(),
        FontSize = 13.5,
        Height = 40,
        Text = text ?? ""
    };

    public static PasswordBox PasswordBox() => new()
    {
        Style = ControlStyles.PasswordBoxStyle(),
        FontSize = 13.5,
        Height = 40
    };

    public static Button Primary(string text) => new()
    {
        Content = text,
        Height = 34,
        MinWidth = 100,
        Padding = new Thickness(16, 0, 16, 0),
        Background = AppTheme.AccentBrush,
        Foreground = ChatTheme.AccentForeground,
        BorderThickness = new Thickness(0),
        FontSize = 12.5,
        FontWeight = FontWeights.SemiBold,
        Cursor = Cursors.Hand,
        Style = ControlStyles.RoundedButtonStyle()
    };

    public static Button Ghost(string text) => new()
    {
        Content = text,
        Height = 34,
        MinWidth = 90,
        Padding = new Thickness(14, 0, 14, 0),
        Background = ChatTheme.CardBg,
        Foreground = ChatTheme.Text,
        BorderThickness = new Thickness(0),
        FontSize = 12.5,
        Cursor = Cursors.Hand,
        Style = ControlStyles.RoundedButtonStyle()
    };

    /// <summary>Yeşil toggle switch (CheckBox).</summary>
    public static CheckBox Toggle(bool isChecked) => ToggleSwitch.Create(isChecked);

    public static StackPanel ToggleRow(string title, string subtitle, bool initial, Action<bool> onChanged)
    {
        var row = new Border
        {
            BorderBrush = ChatTheme.Border,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(0, 9, 0, 9)
        };

        var dock = new DockPanel();

        var toggle = ToggleSwitch.Create(initial);
        DockPanel.SetDock(toggle, Dock.Right);
        toggle.VerticalAlignment = VerticalAlignment.Center;
        toggle.Margin = new Thickness(12, 0, 0, 0);
        toggle.Checked += (_, _) => onChanged(true);
        toggle.Unchecked += (_, _) => onChanged(false);

        var texts = new StackPanel();
        texts.Children.Add(new TextBlock
        {
            Text = title,
            Foreground = ChatTheme.Text,
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap
        });
        if (!string.IsNullOrEmpty(subtitle))
        {
            texts.Children.Add(new TextBlock
            {
                Text = subtitle,
                Foreground = ChatTheme.TextDim,
                FontSize = 10.5,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 2, 0, 0)
            });
        }

        dock.Children.Add(toggle);
        dock.Children.Add(texts);
        row.Child = dock;

        var host = new StackPanel();
        host.Children.Add(row);
        host.Tag = toggle;
        return host;
    }

    /// <summary>Bir satırın içindeki toggle'ı bulur.</summary>
    public static CheckBox? ToggleOf(StackPanel row) => row.Tag as CheckBox;
}

/// <summary>Yuvarlak topuzlu, animasyonlu toggle switch.</summary>
public static class ToggleSwitch
{
    public static CheckBox Create(bool isChecked)
    {
        var cb = new CheckBox
        {
            IsChecked = isChecked,
            Cursor = Cursors.Hand,
            Width = 46,
            Height = 24,
            VerticalAlignment = VerticalAlignment.Center
        };

        var template = new ControlTemplate(typeof(CheckBox));

        var track = new FrameworkElementFactory(typeof(Border), "Track");
        track.SetValue(Border.WidthProperty, 46.0);
        track.SetValue(Border.HeightProperty, 24.0);
        track.SetValue(Border.CornerRadiusProperty, new CornerRadius(12));
        track.SetResourceReference(Border.BackgroundProperty, "PreferencesSwitchOff");

        var thumb = new FrameworkElementFactory(typeof(Border), "Thumb");
        thumb.SetValue(Border.WidthProperty, 18.0);
        thumb.SetValue(Border.HeightProperty, 18.0);
        thumb.SetValue(Border.CornerRadiusProperty, new CornerRadius(9));
        thumb.SetResourceReference(Border.BackgroundProperty, "PreferencesThumb");
        thumb.SetValue(Border.HorizontalAlignmentProperty, HorizontalAlignment.Left);
        thumb.SetValue(FrameworkElement.MarginProperty, new Thickness(3, 0, 0, 0));

        track.AppendChild(thumb);
        template.VisualTree = track;

        var on = new Trigger { Property = ToggleButton.IsCheckedProperty, Value = true };
        on.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("AccentBrushRes"), "Track"));
        on.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("PreferencesCheckedThumb"), "Thumb"));
        on.Setters.Add(new Setter(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Right, "Thumb"));
        on.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(0, 0, 3, 0), "Thumb"));
        template.Triggers.Add(on);

        cb.Template = template;
        return cb;
    }
}
