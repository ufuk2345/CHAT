using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace AtolyeChat;

public static class ChatTheme
{
    public static Brush WindowBg { get; private set; } = Make("#0D111A");
    public static Brush PanelBg { get; private set; } = Make("#151A24");
    public static Brush PanelBg2 { get; private set; } = Make("#10151F");
    public static Brush CardBg { get; private set; } = Make("#1C2534");
    public static Brush InputBg { get; private set; } = Make("#253147");
    public static Brush InputBorder { get; private set; } = Make("#3A455C");
    public static Brush Border { get; private set; } = Make("#262E42");
    public static Brush BorderStrong { get; private set; } = Make("#34405A");
    public static Brush MenuBg { get; private set; } = Make("#151A24");

    public static Brush MenuBgLive => MenuBg;
    public static Brush MenuBgHover { get; private set; } = Make("#253147");
    public static Brush MenuBgPressed { get; private set; } = Make("#34405A");
    public static Brush Text { get; private set; } = Make("#F1F4FA");
    public static Brush TextMuted { get; private set; } = Make("#929DB0");
    public static Brush TextDim { get; private set; } = Make("#7B89A8");
    public static Brush AccentBrush { get; set; } = Make("#6478F5");
    public static Brush Accent => AccentBrush;
    public static Brush BgActiveRoomBrush { get; private set; } = Make("#404249");

    public static string AccentHex { get; set; } = "#6478F5";
    public static double AccentOpacity { get; set; } = 1.0;
    public static double GlowIntensity { get; set; } = 0.42;
    public static double SurfaceOpacity { get; set; } = 0.92;
    public static bool SoftLight { get; set; } = false;

    // SoftX gölge değerleri (tema bazlı yeniden yapılandırılır).
    public static Color CardShadowColor { get; set; } = Colors.Black;
    public static double CardShadowOpacity { get; set; } = 0.55;
    public static double CardShadowBlur { get; set; } = 18;
    public static double CardShadowDepth { get; set; } = 4;

    public static bool IsDark { get; private set; } = true;
    public static string BackgroundHex { get; private set; } = "#0D111A";

    public static Brush GlowBrush { get; private set; } = FrozenBrush("#00000000");
    public static Brush SoftTopGlowBrush { get; private set; } = FrozenBrush("#00000000");

    public static Brush AccentForeground => ContrastForeground(AccentBrush);
    public static Brush PositiveBrush => IsDark ? Green : Make("#167A57");
    public static Brush GoldTextBrush => IsDark ? Gold : Make("#795E16");

    public static Brush ReadableText(Brush preferred, Brush surface)
    {
        if (preferred is not SolidColorBrush p || surface is not SolidColorBrush s)
            return Text;
        static double L(Color value)
        {
            static double Channel(byte b)
            {
                double v = b / 255.0;
                return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
            }
            return 0.2126 * Channel(value.R) + 0.7152 * Channel(value.G) + 0.0722 * Channel(value.B);
        }
        double bg = L(s.Color);
        for (int i = 0; i <= 10; i++)
        {
            var candidate = i == 0 ? p : MixBrush(p, Text, i / 10.0);
            double fg = L(candidate.Color);
            if ((Math.Max(bg, fg) + 0.05) / (Math.Min(bg, fg) + 0.05) >= 4.5)
                return candidate;
        }
        return ContrastForeground(surface);
    }

    public static Brush AccentTextBrush => IsDark
        ? MixBrush(Text, AccentBrush, 0.58)
        : MixBrush(AccentBrush, Text, 0.25);

    public static Brush ContrastForeground(Brush background)
    {
        if (background is not SolidColorBrush solid)
            return White;

        var c = solid.Color;
        return Make(ThemeLibrary.ContrastText($"#{c.R:X2}{c.G:X2}{c.B:X2}"));
    }

    /// <summary>Blend opaque theme surfaces without stacking transparency over an unknown background.</summary>
    public static SolidColorBrush MixBrush(Brush background, Brush tint, double amount)
    {
        var a = ((SolidColorBrush)background).Color;
        var b = ((SolidColorBrush)tint).Color;
        double t = Math.Clamp(amount, 0, 1);
        byte Blend(byte x, byte y) => (byte)Math.Round(x + (y - x) * t);
        var color = Color.FromRgb(Blend(a.R, b.R), Blend(a.G, b.G), Blend(a.B, b.B));
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    public static void SetDark(bool dark)
    {
        if (IsDark != dark)
            ThemeLibrary.Apply(AppSettings.Current.ThemeId, dark, AppSettings.Current.CustomAccent, AppSettings.Current.CustomBackground);
    }

    public static void ApplyBackground(string backgroundHex, bool dark)
    {
        var data = ThemeLibrary.CurrentTheme ?? ThemeLibrary.Themes[0];
        ApplyThemeData(data, dark ? data.Accent : data.SecondaryAccent, backgroundHex, dark);
    }

    public static void RebuildPalette()
    {
        ThemeLibrary.Apply(AppSettings.Current.ThemeId, IsDark, AppSettings.Current.CustomAccent, AppSettings.Current.CustomBackground);
    }

    /// <summary>Construct all brushes for the selected color family and mode together.</summary>
    public static void ApplyThemeData(ThemeData? data, string accentHex, string backgroundHex, bool dark)
    {
        data ??= ThemeLibrary.Themes[0];
        var preset = ThemeLibrary.FindPreset(data.Id) ?? ThemeLibrary.Presets[0];
        IsDark = dark;
        AccentHex = accentHex;
        AccentBrush = Make(accentHex);
        AccentOpacity = data.SurfaceOpacity;
        SurfaceOpacity = data.SurfaceOpacity;
        GlowIntensity = data.GlowIntensity;
        var accent = AccentBrush;
        var requestedBase = Make(backgroundHex);

        if (dark)
        {
            // The named dark palette supplies separate slate surfaces, not an
            // accent-colored wash. A custom background only gently tints them.
            var baseBrush = Make(data.ChatBackground);
            bool custom = !string.Equals(backgroundHex, data.ChatBackground, StringComparison.OrdinalIgnoreCase);
            WindowBg = custom ? MixBrush(baseBrush, requestedBase, 0.15) : baseBrush;
            Brush Surface(string hex) => custom ? MixBrush(Make(hex), requestedBase, 0.10) : Make(hex);
            PanelBg = Surface(data.Sidebar);
            PanelBg2 = MixBrush(PanelBg, Surface(data.Cards), 0.45);
            CardBg = Surface(data.Cards);
            InputBg = Surface(data.InputBg);
            InputBorder = Surface(data.InputBorder);
            Border = Surface(data.Border);
            BorderStrong = Surface(data.BorderStrong);
            MenuBg = Surface(data.MenuBg);
            MenuBgHover = Surface(data.MenuBgHover);
            MenuBgPressed = Surface(data.MenuBgPressed);
            Text = Make(data.Text);
            TextMuted = Make(data.SecondaryText);
            TextDim = MixBrush(Make(data.DimText), Text, 0.18);
            if (SoftLight)
            {
                PanelBg = MixBrush(PanelBg, White, 0.035);
                PanelBg2 = MixBrush(PanelBg2, White, 0.035);
                CardBg = MixBrush(CardBg, White, 0.035);
                InputBg = MixBrush(InputBg, White, 0.025);
            }

            CardShadowColor = Colors.Black;
            CardShadowOpacity = 0.24;
            CardShadowBlur = 15;
            CardShadowDepth = 3;
        }
        else
        {
            // Each theme has a near-white base. The color family is reserved for
            // shallow tint differences between sidebar, cards, input and selection.
            var neutral = Make(preset.LightBackgroundHex);
            bool custom = !string.Equals(backgroundHex, preset.LightBackgroundHex, StringComparison.OrdinalIgnoreCase);
            WindowBg = custom ? MixBrush(neutral, requestedBase, 0.065) : neutral;
            PanelBg = MixBrush(WindowBg, accent, 0.035);
            PanelBg2 = MixBrush(WindowBg, accent, 0.055);
            CardBg = MixBrush(WindowBg, accent, 0.105);
            InputBg = MixBrush(WindowBg, accent, 0.065);
            InputBorder = MixBrush(WindowBg, accent, 0.22);
            Border = MixBrush(WindowBg, accent, 0.15);
            BorderStrong = MixBrush(WindowBg, accent, 0.25);
            MenuBg = MixBrush(WindowBg, White, 0.60);
            MenuBgHover = MixBrush(WindowBg, accent, 0.09);
            MenuBgPressed = MixBrush(WindowBg, accent, 0.16);
            bool mono = data.Id == "monokrom";
            Text = Make(mono ? "#202020" : "#202733");
            TextMuted = Make(mono ? "#555555" : "#4F5A69");
            TextDim = Make(mono ? "#616161" : "#535D6D");

            CardShadowColor = Colors.Black;
            CardShadowOpacity = 0.09;
            CardShadowBlur = 12;
            CardShadowDepth = 2;
        }

        var actualBase = ((SolidColorBrush)WindowBg).Color;
        BackgroundHex = $"#{actualBase.R:X2}{actualBase.G:X2}{actualBase.B:X2}";

        // Selected channel/member backgrounds follow the chosen accent, but
        // remain quiet enough for normal theme text and icons.
        BgActiveRoomBrush = MixBrush(PanelBg, accent, dark ? 0.22 : 0.16);

        // Decorative light is intentionally restrained in both modes. No
        // minimum 30% alpha: it used to overwhelm most of the entire chat.
        var accentColor = ((SolidColorBrush)accent).Color;
        double glowAlpha = dark ? Math.Min(GlowIntensity * 1.15, 0.15) : Math.Min(GlowIntensity * 0.20, 0.03);
        GlowBrush = SmoothLight(accentColor, glowAlpha, .5, 0, 1, .85);
        double topAlpha = dark ? Math.Min(GlowIntensity * .75, .09) : Math.Min(GlowIntensity * .20, .025);
        SoftTopGlowBrush = SmoothLight(accentColor, topAlpha, .5, 0, 0, .70);
        UpdateModernScrollThumbBrushes();
    }
    /// <summary>
    /// Koyu/açık tema geçişinde modern kaydırma çubuğu topu fırçalarının
    /// renklerini temaya uygun olarak günceller. XAML'de dondurulmuş (frozen)
    /// fırçanın Color özelliği değiştirilemediği için yeni SolidColorBrush
    /// örnekleri oluşturulup kaynak anahtarlarına doğrudan atanır.
    /// </summary>
    private static void UpdateModernScrollThumbBrushes()
    {
        var app = Application.Current;
        if (app is null || app.Resources is null)
            return;

        // The scroll thumb must contrast with the chat, including near-white
        // light palettes. Derive its color from the same text/surface palette.
        var color = MixBrush(WindowBg, TextMuted, IsDark ? 0.36 : 0.43).Color;
        var hoverColor = MixBrush(WindowBg, TextMuted, IsDark ? 0.58 : 0.65).Color;
        var thumb = new SolidColorBrush(color);
        var hover = new SolidColorBrush(hoverColor);

        thumb.Freeze();
        hover.Freeze();

        app.Resources["ModernScrollThumbBrush"] = thumb;
        app.Resources["ModernScrollThumbHoverBrush"] = hover;
    }

    public static Brush ShadeBrush(string hex, double amount)
    {
        var b = Make(Shade(hex, amount));
        b.Freeze();
        return b;
    }

    /// <summary>SolidColorBrush'ten Color alıp shade edip yeni Brush döner.</summary>
    public static Brush ShadeBrush(Color color, double amount)
    {
        var hex = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
        var b = Make(Shade(hex, amount));
        b.Freeze();
        return b;
    }

    public static string Shade(string hex, double amount)
    {
        Color c;
        try
        {
            c = (Color)ColorConverter.ConvertFromString(hex);
        }
        catch
        {
            return hex;
        }

        byte Mix(byte v) => amount >= 0
            ? (byte)Math.Min(255, v + (255 - v) * amount)
            : (byte)Math.Max(0, v * (1 + amount));

        return $"#{Mix(c.R):X2}{Mix(c.G):X2}{Mix(c.B):X2}";
    }

    public static readonly Brush Green = Make("#42D6A4");
    public static readonly Brush Gold = Make("#FFD54F");
    public static readonly Brush Danger = Make("#E45B69");
    public static readonly Brush DangerBg = Make("#6B2732");

    public static SolidColorBrush Make(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }

    /// <summary>Rengin alfa kanalını ayarlar (Discord Gece ışığı gibi düşük opaklık efektler için).</summary>
    // Quantize after applying opacity. Stable, shared thresholds keep neighbouring
    // RGB channels neutral and avoid flicker in low-contrast, 8-bit gradients.
    internal static ImageBrush SmoothLight(Color tint, double opacity, double cx, double cy, double rx, double ry)
    {
        const int width = 960;
        int height = cy > 0 ? 336 : 640;
        int stride = width * 4;
        var pixels = new byte[stride * height];
        uint state = 0xBA53A19Du;
        double red = tint.R / 255d, green = tint.G / 255d, blue = tint.B / 255d;
        for (int y = 0; y < height; y++)
        {
            double dy = ((y+.5)/height - cy)/ry;
            for (int x = 0; x < width; x++)
            {
                double dx = rx == 0 ? 0 : ((x+.5)/width - cx)/rx;
                double r2 = dx*dx + dy*dy;
                if (r2 >= 1) continue;
                double r = Math.Sqrt(r2);
                double fade = (1-r)*(1-r)*(1+2*r);
                if (cy == 0 && rx > 0) fade *= fade;
                double alpha = 255 * opacity * fade;
                state ^= state << 13;
                state ^= state >> 17;
                state ^= state << 5;
                double noise = (state >> 8) / 16777216d;
                int i = y*stride + x*4;
                pixels[i] = (byte)(blue*alpha + noise);
                pixels[i+1] = (byte)(green*alpha + noise);
                pixels[i+2] = (byte)(red*alpha + noise);
                pixels[i+3] = (byte)(alpha + noise);
            }
        }
        var image = System.Windows.Media.Imaging.BitmapSource.Create(width,height,96,96,
            PixelFormats.Pbgra32,null,pixels,stride);
        image.Freeze();
        var result = new ImageBrush(image) { Stretch = Stretch.Fill };
        result.Freeze();
        return result;
    }

    public static Color WithAlpha(Color color, double alpha)
    {
        color.A = (byte)Math.Clamp((int)(alpha * 255.0), 0, 255);
        return color;
    }

    public static readonly Brush Transparent = FrozenBrush("#00000000");
    public static readonly Brush White = FrozenBrush("#FFFFFF");

    /// <summary>Tema bazlı dinamik kart gölgesi; her erişimde güncel tema değerleriyle yeni bir örnek döner.</summary>
    public static DropShadowEffect CardShadow => MakeShadow(CardShadowColor, CardShadowOpacity, CardShadowBlur, CardShadowDepth);

    // Local halos use the current theme accent, never the entire message list.
    // Light mode retains the previous neutral card shadow and send-button effect.
    public static DropShadowEffect AccentCardGlow => IsDark
        ? MakeShadow(((SolidColorBrush)AccentBrush).Color, ThemeLibrary.CurrentTheme?.Id == "monokrom" ? .16 : .28, 18, 0)
        : CardShadow;

    public static Brush AccentCardBorder => IsDark
        ? MixBrush(BorderStrong, AccentBrush, 0.14)
        : BorderStrong;

    public static DropShadowEffect SendButtonGlow =>
        MakeShadow(((SolidColorBrush)AccentBrush).Color, IsDark ? (ThemeLibrary.CurrentTheme?.Id == "monokrom" ? .19 : .29) : .15, IsDark ? 12 : 10, 0);

    private static SolidColorBrush FrozenBrush(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }

    private static DropShadowEffect FrozenShadow(double opacity, double blur, double depth)
    {
        var e = new DropShadowEffect
        {
            Color = Colors.Black,
            Opacity = opacity,
            BlurRadius = blur,
            RenderingBias = RenderingBias.Quality,
            ShadowDepth = depth
        };
        e.Freeze();
        return e;
    }

    private static DropShadowEffect MakeShadow(Color color, double opacity, double blur, double depth)
    {
        return new DropShadowEffect
        {
            Color = color,
            Opacity = opacity,
            BlurRadius = blur,
            RenderingBias = RenderingBias.Quality,
            ShadowDepth = depth
        };
    }

    private static ContextMenuStyleBundle? cachedMenuStyle;

    public static ContextMenuStyleBundle CreateMenuStyle() => cachedMenuStyle ??= new ContextMenuStyleBundle();

    public sealed class ContextMenuStyleBundle
    {
        public Style ContextMenu { get; }
        public Style MenuItem { get; }
        public Style Separator { get; }

        public ContextMenuStyleBundle()
        {
            ContextMenu = BuildContextMenuStyle();
            MenuItem = BuildMenuItemStyle();
            Separator = BuildSeparatorStyle();
        }

        private static Style BuildContextMenuStyle()
        {
            var style = new Style(typeof(System.Windows.Controls.ContextMenu));
            style.Setters.Add(new Setter(Control.SnapsToDevicePixelsProperty, true));
            style.Setters.Add(new Setter(Control.BackgroundProperty, MenuBg));
            style.Setters.Add(new Setter(Control.ForegroundProperty, Text));
            style.Setters.Add(new Setter(Control.BorderBrushProperty, BorderStrong));
            style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(1)));
            style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(0, 5, 0, 5)));
            style.Setters.Add(new Setter(Control.TemplateProperty, BuildContextMenuTemplate()));

            var itemStyle = new Style(typeof(System.Windows.Controls.MenuItem));
            style.Setters.Add(new Setter(ItemsControl.ItemContainerStyleProperty, itemStyle));
            style.Setters.Add(new Setter(ItemsControl.ItemContainerStyleSelectorProperty, null));
            return style;
        }

        private static ControlTemplate BuildContextMenuTemplate()
        {
            var template = new ControlTemplate(typeof(System.Windows.Controls.ContextMenu));

            var borderFactory = new FrameworkElementFactory(typeof(System.Windows.Controls.Border));
            borderFactory.Name = "RootBorder";
            borderFactory.SetValue(System.Windows.Controls.Border.BackgroundProperty, MenuBgLive);
            borderFactory.SetValue(System.Windows.Controls.Border.BorderBrushProperty, BorderStrong);
            borderFactory.SetValue(System.Windows.Controls.Border.BorderThicknessProperty, new Thickness(1));
            borderFactory.SetValue(System.Windows.Controls.Border.CornerRadiusProperty, new CornerRadius(10));
            borderFactory.SetValue(System.Windows.Controls.Border.PaddingProperty, new Thickness(0, 5, 0, 5));
            borderFactory.SetValue(UIElement.EffectProperty, new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 18,
                ShadowDepth = 4,
                Opacity = 0.55
            });

            borderFactory.SetValue(FrameworkElement.DataContextProperty, null);
            borderFactory.SetBinding(System.Windows.Controls.Border.BackgroundProperty,
                new System.Windows.Data.Binding(nameof(MenuBg))
                {
                    Source = typeof(ChatTheme),
                    Mode = System.Windows.Data.BindingMode.OneWay
                });

            var itemsFactory = new FrameworkElementFactory(typeof(StackPanel));
            itemsFactory.SetValue(StackPanel.IsItemsHostProperty, true);
            itemsFactory.SetValue(KeyboardNavigation.DirectionalNavigationProperty, KeyboardNavigationMode.Cycle);

            borderFactory.AppendChild(itemsFactory);
            template.VisualTree = borderFactory;
            return template;
        }

        private static Style BuildMenuItemStyle()
        {
            var style = new Style(typeof(System.Windows.Controls.MenuItem));
            style.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
            style.Setters.Add(new Setter(Control.ForegroundProperty, Text));
            style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(12, 7, 14, 7)));
            style.Setters.Add(new Setter(Control.MarginProperty, new Thickness(5, 1, 5, 1)));
            style.Setters.Add(new Setter(Control.FontSizeProperty, 13.0));
            style.Setters.Add(new Setter(Control.CursorProperty, Cursors.Hand));
            style.Setters.Add(new Setter(Control.TemplateProperty, BuildMenuItemTemplate()));

            var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            disabled.Setters.Add(new Setter(UIElement.OpacityProperty, 0.42));
            style.Triggers.Add(disabled);
            return style;
        }

        private static ControlTemplate BuildMenuItemTemplate()
        {
            var template = new ControlTemplate(typeof(System.Windows.Controls.MenuItem));

            var borderFactory = new FrameworkElementFactory(typeof(System.Windows.Controls.Border));
            borderFactory.Name = "ItemBorder";
            borderFactory.SetValue(System.Windows.Controls.Border.BackgroundProperty, Brushes.Transparent);
            borderFactory.SetValue(System.Windows.Controls.Border.CornerRadiusProperty, new CornerRadius(7));
            borderFactory.SetValue(System.Windows.Controls.Border.PaddingProperty, new Thickness(12, 7, 14, 7));

            var contentFactory = new FrameworkElementFactory(typeof(ContentPresenter));
            contentFactory.SetValue(ContentPresenter.ContentSourceProperty, "Header");
            contentFactory.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            contentFactory.SetValue(ContentPresenter.RecognizesAccessKeyProperty, false);

            borderFactory.AppendChild(contentFactory);
            template.VisualTree = borderFactory;

            var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(System.Windows.Controls.Border.BackgroundProperty, MenuBgHover, "ItemBorder"));
            template.Triggers.Add(hover);

            var highlighted = new Trigger { Property = System.Windows.Controls.MenuItem.IsHighlightedProperty, Value = true };
            highlighted.Setters.Add(new Setter(System.Windows.Controls.Border.BackgroundProperty, MenuBgHover, "ItemBorder"));
            template.Triggers.Add(highlighted);

            return template;
        }

        private static Style BuildSeparatorStyle()
        {
            var style = new Style(typeof(Separator));
            style.Setters.Add(new Setter(Control.MarginProperty, new Thickness(10, 4, 10, 4)));
            style.Setters.Add(new Setter(Control.BackgroundProperty, BorderStrong));
            style.Setters.Add(new Setter(FrameworkElement.HeightProperty, 1.0));

            var template = new ControlTemplate(typeof(Separator));
            var rect = new FrameworkElementFactory(typeof(Rectangle));
            rect.SetValue(Shape.FillProperty, BorderStrong);
            rect.SetValue(FrameworkElement.HeightProperty, 1.0);
            template.VisualTree = rect;
            style.Setters.Add(new Setter(Control.TemplateProperty, template));
            return style;
        }
    }
}
