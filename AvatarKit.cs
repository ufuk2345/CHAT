using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace AtolyeChat;

/// <summary>
/// Discord tarzı avatar rozetleri: ismin baş harfi + ada göre tutarlı,
/// dondurulmuş (Freeze) renk. Aynı isim her zaman aynı rengi alır.
/// </summary>
public static class AvatarKit
{
    private static readonly string[] Palette =
    {
        "#5865F2", "#3BA55D", "#FAA61A", "#EB459E", "#9B59B6",
        "#1ABC9C", "#E67E22", "#3498DB", "#E74C3C", "#7289DA"
    };

    private static readonly Color[] Colors = BuildColors();
    private static readonly SolidColorBrush[] BrushesCache = BuildBrushes();

    private static Color[] BuildColors()
    {
        var list = new Color[Palette.Length];
        for (int i = 0; i < Palette.Length; i++)
            list[i] = (Color)ColorConverter.ConvertFromString(Palette[i]);
        return list;
    }

    private static SolidColorBrush[] BuildBrushes()
    {
        var list = new SolidColorBrush[Colors.Length];
        for (int i = 0; i < Colors.Length; i++)
        {
            var b = new SolidColorBrush(Colors[i]);
            b.Freeze();
            list[i] = b;
        }
        return list;
    }

    /// <summary>İsmin baş harfi (boşsa '?').</summary>
    public static string Initial(string? name)
    {
        string n = (name ?? "").Trim();
        if (n.Length == 0)
            return "?";

        // Emoji/simge ile başlayan adlarda ilk harfi bul
        foreach (char c in n)
        {
            if (char.IsLetter(c))
                return char.ToUpperInvariant(c).ToString();
        }
        return char.ToUpperInvariant(n[0]).ToString();
    }

    /// <summary>Ada göre tutarlı, dondurulmuş renk.</summary>
    public static SolidColorBrush ColorFor(string? name)
    {
        string n = name ?? "";
        int hash = 17;
        foreach (char c in n)
            hash = unchecked(hash * 31 + c);

        int idx = Math.Abs(hash) % BrushesCache.Length;
        return BrushesCache[idx];
    }

    /// <summary>Küçük yuvarlak avatar rozeti.</summary>
    public static Border Create(string? name, double size = 26, Brush? ring = null)
    {
        var badge = new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(size / 2),
            Background = ColorFor(name),
            VerticalAlignment = VerticalAlignment.Center,
            BorderThickness = ring != null ? new Thickness(2) : new Thickness(0),
            BorderBrush = ring ?? Brushes.Transparent,
            Child = new TextBlock
            {
                Text = Initial(name),
                Foreground = Brushes.White,
                FontSize = size * 0.45,
                FontWeight = FontWeights.Bold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        return badge;
    }
}
