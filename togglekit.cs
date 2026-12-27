using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace AtolyeChat;

/// <summary>
/// Yuvarlak, kayan toplu (pill) anahtar. Açık: vurgu rengi + top sağda,
/// Kapalı: gri + top solda. Açık temada "güneş", koyu temada "ay" simgesi.
/// </summary>
public static class ToggleKit
{
    /// <summary>Güneş/ay renkleri: açık modda sıcak turuncu güneş, koyu modda mavi ay.</summary>
    private static readonly Brush SunBrush = ChatTheme.Make("#FFB300");
    private static readonly Brush MoonBrush = ChatTheme.Make("#5B8DEF");

    public static Border CreateSwitch(bool isOn, Action<bool> onChanged, string onIcon = "🌙", string offIcon = "☀")
    {
        var track = new Border
        {
            Width = 38,
            Height = 20,
            CornerRadius = new CornerRadius(12),
            Background = isOn ? AppTheme.AccentBrush : ChatTheme.BorderStrong,
            Cursor = Cursors.Hand,
            VerticalAlignment = VerticalAlignment.Center
        };

        var thumb = new Border
        {
            Width = 15,
            Height = 15,
            CornerRadius = new CornerRadius(8),
            Background = isOn ? MoonBrush : SunBrush,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(3, 0, 0, 0),
            Child = new TextBlock
            {
                Text = isOn ? onIcon : offIcon,
                FontSize = 9,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = Brushes.White
            }
        };

        track.Child = thumb;

        track.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            AnimateSwitch(track, thumb, !isOn, silent: false);
            isOn = !isOn;
            onChanged(isOn);
        };

        return track;
    }

    /// <summary>Topu animasyonla kaydırır ve rengi günceller.</summary>
    /// <summary>Anahtarın görsel durumunu yeniden çizer (tema değişince).</summary>
    public static void Refresh(Border track)
    {
        if (track.Child is not Border thumb)
            return;

        bool on = track.Tag as string == "on" || Equals(track.Tag, true);
        thumb.Margin = new Thickness(on ? 20 : 3, 0, 0, 0);
        track.Background = on ? AppTheme.AccentBrush : ChatTheme.BorderStrong;
    }

    public static void AnimateSwitch(Border track, Border thumb, bool on, bool silent,
        string onIcon = "🌙", string offIcon = "☀")
    {
        double target = on ? 20 : 3;
        var anim = new ThicknessAnimation(
            new Thickness(target, 0, 0, 0), TimeSpan.FromMilliseconds(250))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        thumb.BeginAnimation(FrameworkElement.MarginProperty, anim);
        track.Background = on ? ChatTheme.ShadeBrush(ChatTheme.BackgroundHex, 0.26) : ChatTheme.Make("#FFE7B3");
        thumb.Background = on ? MoonBrush : SunBrush;

        if (thumb.Child is TextBlock icon)
            icon.Text = on ? onIcon : offIcon;

        if (!silent)
        {
            // küçük bir "pop"
            var pop = new DoubleAnimation(1.0, 1.12, TimeSpan.FromMilliseconds(90))
            {
                AutoReverse = true
            };
            thumb.RenderTransform = new ScaleTransform(1, 1);
            thumb.RenderTransformOrigin = new Point(0.5, 0.5);
            thumb.RenderTransform.BeginAnimation(ScaleTransform.ScaleXProperty, pop);
            thumb.RenderTransform.BeginAnimation(ScaleTransform.ScaleYProperty, pop);
        }
    }

    /// <summary>Pencere başlık çubuğunun sağ üstüne tema anahtarı ekler.</summary>
    public static Border CreateThemeSwitch(bool isDark, Action<bool> onToggled)
    {
        var headerPanel = new Border
        {
            Background = Brushes.Transparent,
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(2, 2, 2, 2),
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "Koyu / açık tema",
            Cursor = Cursors.Hand
        };

        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var label = new TextBlock
        {
            Text = isDark ? "🌙" : "☀",
            FontSize = 13,
            Margin = new Thickness(0, 0, 5, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = ChatTheme.Text
        };

        bool on = !isDark;   // anahtar "açık tema" durumunu gösterir
        var sw = CreateSwitch(on, v => onToggled(!v));
        row.Children.Add(label);
        row.Children.Add(sw);
        headerPanel.Child = row;

        headerPanel.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            on = !on;
            AnimateSwitch(sw, (Border)sw.Child, on, silent: false);
            label.Text = on ? "☀" : "🌙";
            onToggled(!on);
        };

        return headerPanel;
    }
}
