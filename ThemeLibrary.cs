using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Media;

namespace AtolyeChat;


public sealed record ThemePreset(

    string Id,

    string Name,

    string AccentHex,

    string DarkBackgroundHex,

    string LightBackgroundHex);


public sealed record ThemeData(

    string Id,

    string Name,

    string Accent,

    string SecondaryAccent,

    double GlowIntensity,

    double SurfaceOpacity,

    string Background,

    string Sidebar,

    string ChatBackground,

    string Cards,

    string Hover,

    string Text,

    string SecondaryText,

    string DimText,

    string Border,

    string BorderStrong,

    string InputBg,

    string InputBorder,

    string MenuBg,

    string MenuBgHover,

    string MenuBgPressed,

    double AvatarCornerRadius,

    string SpecialEffect);


public static class ThemeLibrary
{

    public static readonly IReadOnlyList<ThemePreset> Presets =
    [
        new("discord-gece", "Mavi Gece", "#8092BF", "#121620", "#F5F6FB"),
        new("kirmizi-klasik", "Kırmızı Klasik", "#C76361", "#180F12", "#FAF7F7"),
        new("zumrut-orman", "Zümrüt Orman", "#74AD94", "#101917", "#F5F9F6"),
        new("mor-nebula", "Mor Nebula", "#BA90B9", "#19141E", "#F8F6FB"),
        new("kehribar-gunes", "Kehribar Güneş", "#C49A69", "#1C1512", "#FCF9F5"),
        new("buz-mavisi", "Buz Mavisi", "#76ABC1", "#111923", "#F4F9FB"),
        new("monokrom", "Siyah Beyaz", "#C8C9CF", "#121214", "#F8F8F8")
    ];

    // Dark and light mode keep the same theme identity. Accent denotes the
    // dark-mode primary; SecondaryAccent is the deeper, light-mode primary.
    // The light base is supplied by ThemePreset.LightBackgroundHex.
    public static readonly IReadOnlyList<ThemeData> Themes =
    [
        new("discord-gece", "Mavi Gece",
            "#8092BF", "#465D90", 0.095, 1.0,
            "#121620", "#1B2130", "#121620",
            "#293245", "#333E52",
            "#F2F5FA", "#B1BED0", "#96A5BC",
            "#2D394E", "#43516B",
            "#26354B", "#435572",
            "#1C2738", "#2B394F", "#354661",
            16, "discord-glow"),

        new("kirmizi-klasik", "Kırmızı Klasik",
            "#C76361", "#963D40", 0.09, 1.0,
            "#180F12", "#231719", "#180F12",
            "#302123", "#3B282B",
            "#F5F0F2", "#C6B6BD", "#AA959E",
            "#402B2D", "#583B3E",
            "#322327", "#59383B",
            "#281B1F", "#37272B", "#492E33",
            16, "soft-glow"),

        new("zumrut-orman", "Zümrüt Orman",
            "#74AD94", "#346C59", 0.09, 1.0,
            "#101917", "#192522", "#101917",
            "#253632", "#30403C",
            "#F0F6F2", "#B1C8BB", "#94AD9E",
            "#304239", "#465B4F",
            "#25382E", "#466052",
            "#1D2A23", "#2B3C32", "#354B3D",
            16, "soft-glow"),

        new("mor-nebula", "Mor Nebula",
            "#BA90B9", "#81537C", 0.09, 1.0,
            "#19141E", "#251D2B", "#19141E",
            "#32273A", "#403145",
            "#F5F1FA", "#C1B7D4", "#A89ABF",
            "#3A324B", "#51465F",
            "#302940", "#554969",
            "#241F33", "#342D45", "#413650",
            16, "soft-glow"),

        new("kehribar-gunes", "Kehribar Güneş",
            "#C49A69", "#895A2B", 0.085, 1.0,
            "#1C1512", "#271E19", "#1C1512",
            "#352A22", "#42342A",
            "#F7F2EA", "#CDBFA9", "#AF9D84",
            "#42382B", "#5B4B38",
            "#372D22", "#5C4A36",
            "#282117", "#3B3024", "#493B2B",
            16, "soft-glow"),

        new("buz-mavisi", "Buz Mavisi",
            "#76ABC1", "#356A83", 0.09, 1.0,
            "#111923", "#1B2733", "#111923",
            "#263644", "#30404E",
            "#F0F5F8", "#B3C6D3", "#96ADB9",
            "#304653", "#465D6B",
            "#253A48", "#456171",
            "#1D2C37", "#2C3F4D", "#36515F",
            16, "soft-glow"),

        new("monokrom", "Siyah Beyaz",
            "#C8C9CF", "#37383C", 0.065, 1.0,
            "#121214", "#1C1C1F", "#121214",
            "#27282B", "#333437",
            "#F6F6F6", "#C0C0C0", "#A4A4A4",
            "#323232", "#505050",
            "#37383C", "#474747",
            "#202020", "#303030", "#414141",
            16, "silver-glow")
    ];
    /// <summary>Şu anda etkin tema değişkenleri (dosya yok/bozuksa güvenli varsayılan).</summary>
    public static ThemeData? CurrentTheme { get; private set; }


    public static void Apply(

        string? themeId,

        bool dark,

        string? customAccent = null,

        string? customBackground = null)

    {

        var preset = FindPreset(themeId) ?? Presets[0];
        var data = GetThemeData(preset.Id) ?? BuildFromPreset(preset);
        CurrentTheme = data;

        string accent = ValidColor(customAccent, dark ? data.Accent : data.SecondaryAccent);
        string background = ValidColor(customBackground, dark ? data.ChatBackground : preset.LightBackgroundHex);

        // Publish only the final palette once: the native window chrome and
        // all dynamic resources are synchronized with this mode and primary.
        ChatTheme.ApplyThemeData(data, accent, background, dark);
        AppTheme.SetAccent(accent, notify: true);
    }

    private static string ValidColor(string? value, string fallback)
    {
        if (string.IsNullOrWhiteSpace(value))
            return fallback;
        try
        {
            var color = (Color)ColorConverter.ConvertFromString(value);
            return $"#{color.R:X2}{color.G:X2}{color.B:X2}";
        }
        catch { return fallback; }
    }
    public static ThemeData? GetThemeData(string? themeId)

    {

        if (string.IsNullOrWhiteSpace(themeId))

            return null;


        foreach (var t in Themes)

        {

            if (t.Id.Equals(themeId, StringComparison.OrdinalIgnoreCase))

                return t;

        }

        return null;

    }


    private static ThemeData BuildFromPreset(ThemePreset p)

    {

        return new ThemeData(

            p.Id,

            p.Name,

            p.AccentHex,

            Shade(p.AccentHex, -0.12),

            0.12,

            1.0,

            p.DarkBackgroundHex,

            p.DarkBackgroundHex,

            p.DarkBackgroundHex,

            Shade(p.DarkBackgroundHex, 0.10),

            Shade(p.DarkBackgroundHex, 0.22),

            "#F1F4FA",

            "#929DB0",

            "#7B89A8",

            "#262E42",

            "#34405A",

            "#253147",

            "#3A455C",

            p.DarkBackgroundHex,

            Shade(p.DarkBackgroundHex, 0.12),

            Shade(p.DarkBackgroundHex, 0.25),

            16,

            "soft-glow");

    }


    public static ThemePreset? FindPreset(string? id)

    {

        if (string.IsNullOrWhiteSpace(id))

            return null;


        foreach (var p in Presets)

        {

            if (p.Id.Equals(id, StringComparison.OrdinalIgnoreCase))

                return p;

        }

        return null;

    }


    public static string ContrastText(string backgroundHex)

    {

        double lum = RelativeLuminance(backgroundHex);

        return lum < 0.179 ? "#FFFFFF" : "#000000";

    }


    public static string ContrastMuted(string backgroundHex)

    {

        double lum = RelativeLuminance(backgroundHex);

        return lum < 0.35 ? "#9AA8C2" : "#5A677C";

    }


    private static double RelativeLuminance(string hex)

    {

        try

        {

            Color c = (Color)ColorConverter.ConvertFromString(hex);


            double Channel(byte b)

            {

                double v = b / 255.0;

                return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);


            }


            return 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B);


        }

        catch

        {

            return 0.1;

        }

    }


    private static string Shade(string hex, double amount)

    {

        try

        {

            var c = (Color)ColorConverter.ConvertFromString(hex);

            byte Mix(byte v) => amount >= 0

                ? (byte)Math.Min(255, v + (255 - v) * amount)

                : (byte)Math.Max(0, v * (1 + amount));

            return $"#{Mix(c.R):X2}{Mix(c.G):X2}{Mix(c.B):X2}";

        }

        catch

        {

            return hex;

        }

    }

}
