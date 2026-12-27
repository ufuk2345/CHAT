using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace AtolyeChat;

public partial class MainWindow
{
    private static bool VerifyAdminSecret(string? candidateSecret) =>
        AdminAuth.Verify(candidateSecret);

    // =====================================================================
    //  YÖNETİCİ GİRİŞİ VE ŞİFRE DOĞRULAMA
    // =====================================================================

    private bool PromptAdminPassword(string reasonText)
    {
        if (isAdminAuthenticated)
            return true;

        bool ok = false;

        var dialog = new Window
        {
            Title = "Yönetici Şifresi",
            Width = 380,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            ResizeMode = ResizeMode.NoResize,
            Background = ChatTheme.WindowBg,
            WindowStyle = WindowStyle.ToolWindow,
            Owner = this
        };

        var root = new Border { Background = ChatTheme.PanelBg, Padding = new Thickness(20) };
        var stack = new StackPanel();

        stack.Children.Add(new TextBlock
        {
            Text = reasonText,
            Foreground = ChatTheme.Text,
            FontSize = 13,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 12)
        });

        var passBox = DialogKit.PasswordBox();
        stack.Children.Add(MakePasswordBox(passBox, 40, 13.5));

        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 16, 0, 0)
        };

        var cancelBtn = new Button
        {
            Content = "Vazgeç",
            Width = 92,
            Height = 32,
            Margin = new Thickness(0, 0, 8, 0),
            Background = ChatTheme.CardBg,
            Foreground = ChatTheme.Text,
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand,
            Style = ControlStyles.RoundedButtonStyle()
        };
        cancelBtn.Click += (_, _) => dialog.DialogResult = false;

        var confirmBtn = new Button
        {
            Content = "Onayla",
            Width = 96,
            Height = 32,
            Background = ChatTheme.Accent,
            Foreground = ChatTheme.AccentForeground,
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand,
            Style = ControlStyles.RoundedButtonStyle()
        };

        confirmBtn.Click += (_, _) =>
        {
            if (VerifyAdminSecret(passBox.Password))
            {
                ok = true;
                dialog.DialogResult = true;
            }
            else
            {
                MessageBox.Show("Hatalı yönetici şifresi.", "CHAT");
                passBox.Clear();
                passBox.Focus();
            }
        };

        passBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                confirmBtn.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            }
        };

        row.Children.Add(cancelBtn);
        row.Children.Add(confirmBtn);
        stack.Children.Add(row);
        root.Child = stack;
        dialog.Content = root;
        dialog.Loaded += (_, _) => passBox.Focus();
        DialogKit.ApplyWindowStyle(dialog);
        dialog.ShowDialog();

        return ok;
    }

    private void OpenAdminLoginDialog(Window? owner)
    {
        if (isAdminAuthenticated)
        {
            var res = MessageBox.Show(
                "Yönetici oturumunu kapatmak istiyor musun?",
                "Yönetici Oturumu",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (res == MessageBoxResult.Yes)
            {
                isAdminAuthenticated = false;
                RefreshProfileCard();
                ApplyAvatarToAllMyMessages();
                RefreshRoomsList();
                RefreshUsers();
                RefreshAllRoomMemberLists();
                _ = AnnouncePresenceAsync();
            }
            return;
        }

        var dialog = new Window
        {
            Title = "CHAT - Yönetici Girişi",
            Width = 420,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            ResizeMode = ResizeMode.NoResize,
            Background = ChatTheme.WindowBg,
            WindowStyle = WindowStyle.ToolWindow,
            Owner = owner ?? this
        };

        var root = new Border { Background = ChatTheme.PanelBg, Padding = new Thickness(22) };
        var stack = new StackPanel();

        var titleStack = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
        titleStack.Children.Add(new TextBlock
        {
            Text = "🛡️",
            FontSize = 18,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0)
        });
        titleStack.Children.Add(new TextBlock
        {
            Text = "Yönetici Girişi",
            Foreground = ChatTheme.Text,
            FontSize = 17,
            FontWeight = FontWeights.Bold,
            VerticalAlignment = VerticalAlignment.Center
        });
        stack.Children.Add(titleStack);

        stack.Children.Add(new TextBlock
        {
            Text = "Giriş yaptıktan sonra tema rengi kırmızıya döner ve istediğin kişiye yetki verebilirsin.",
            Foreground = ChatTheme.TextMuted,
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 14)
        });

        stack.Children.Add(new TextBlock
        {
            Text = "Yönetici Adı",
            Foreground = ChatTheme.Text,
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 6)
        });

        var userBox = DialogKit.Input();
        userBox.Text = username;
        stack.Children.Add(MakeInputBox(userBox, 40, 13.5));

        stack.Children.Add(new TextBlock
        {
            Text = "Yönetici Şifresi",
            Foreground = ChatTheme.Text,
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 12, 0, 6)
        });

        var passBox = DialogKit.PasswordBox();
        stack.Children.Add(MakePasswordBox(passBox, 40, 13.5));

        var buttonRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 18, 0, 0)
        };

        var cancelBtn = new Button
        {
            Content = "Vazgeç",
            Width = 96,
            Height = 34,
            Margin = new Thickness(0, 0, 8, 0),
            Background = ChatTheme.CardBg,
            Foreground = ChatTheme.Text,
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand,
            Style = ControlStyles.RoundedButtonStyle()
        };
        cancelBtn.Click += (_, _) => dialog.DialogResult = false;

        var loginBtn = new Button
        {
            Content = "Giriş Yap",
            Width = 104,
            Height = 34,
            Background = ChatTheme.Accent,
            Foreground = ChatTheme.AccentForeground,
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand,
            Style = ControlStyles.RoundedButtonStyle()
        };

        void SubmitLogin()
        {
            string enteredName = userBox.Text.Trim();
            string enteredPass = passBox.Password;

            if (string.IsNullOrWhiteSpace(enteredName))
            {
                MessageBox.Show("Yönetici adını boş bırakma.", "CHAT");
                return;
            }

            if (!VerifyAdminSecret(enteredPass))
            {
                MessageBox.Show("Hatalı yönetici şifresi.", "CHAT");
                passBox.Clear();
                passBox.Focus();
                return;
            }

            if (!string.Equals(enteredName, username, StringComparison.OrdinalIgnoreCase) &&
                SelectProfile(enteredName, false) is { } error)
            {
                passBox.Clear();
                MessageBox.Show(error, "CHAT");
                return;
            }
            isAdminAuthenticated = true;

            RefreshProfileCard();
            ApplyAvatarToAllMyMessages();
            RefreshRoomsList();
            RefreshUsers();
            RefreshAllRoomMemberLists();
            _ = AnnouncePresenceAsync();
            dialog.DialogResult = true;
        }

        loginBtn.Click += (_, _) => SubmitLogin();
        passBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                SubmitLogin();
            }
        };

        buttonRow.Children.Add(cancelBtn);
        buttonRow.Children.Add(loginBtn);
        stack.Children.Add(buttonRow);
        root.Child = stack;
        dialog.Content = root;
        dialog.Loaded += (_, _) => passBox.Focus();
        DialogKit.ApplyWindowStyle(dialog);
        dialog.ShowDialog();
    }

    // =====================================================================
    //  YETKİ VERME VE GERİ ALMA
    // =====================================================================

    private bool ConfirmGrant(Window owner, string recipient, AdminPerms permissions, string duration)
    {
        if (!isAdminAuthenticated) return false;
        var dialog = new Window
        {
            Owner = owner, Title = "CHAT · Yönetici doğrulaması", Width = 420,
            ResizeMode = ResizeMode.NoResize, SizeToContent = SizeToContent.Height,
            MaxHeight = SystemParameters.WorkArea.Height - 24, Background = ChatTheme.PanelBg
        };
        DialogKit.ApplyWindowStyle(dialog);
        var body = new StackPanel { Margin = new Thickness(24,22,24,24) };
        TextBlock Label(string text, double size, bool strong = false) => new()
        {
            Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap,
            Foreground = strong ? ChatTheme.Text : ChatTheme.TextMuted,
            FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal
        };
        var header = new DockPanel();
        header.Children.Add(new Border
        {
            Width = 40, Height = 40, CornerRadius = new CornerRadius(12),
            Margin = new Thickness(0,0,12,0),
            Background = ChatTheme.MixBrush(ChatTheme.PanelBg,ChatTheme.Accent,.14),
            Child = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M12,2 L21,6 V11 Q21,18 12,23 Q3,18 3,11 V6 Z M8,12 L11,15 L16,9"),
                Width = 19, Height = 22, Stretch = Stretch.Fill, StrokeThickness = 1.8,
                StrokeLineJoin = PenLineJoin.Round, Stroke = ChatTheme.ReadableText(ChatTheme.Accent,ChatTheme.PanelBg)
            }
        });
        var title = new StackPanel();
        title.Children.Add(Label("Yetkileri onayla",18,true));
        title.Children.Add(Label("Devam etmek için yönetici şifreni gir.",12));
        header.Children.Add(title);
        body.Children.Add(header);
        var summary = new StackPanel();
        var name = Label(recipient,14,true);
        name.TextWrapping = TextWrapping.NoWrap;
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        name.ToolTip = recipient;
        summary.Children.Add(name);
        var detail = Label(PermLabels.Describe(permissions) + "  ·  " + duration,13);
        detail.Margin = new Thickness(0,4,0,0);
        summary.Children.Add(detail);
        body.Children.Add(new Border { Background = ChatTheme.CardBg, CornerRadius = new CornerRadius(10),
            Padding = new Thickness(14,11,14,11), Margin = new Thickness(0,18,0,16), Child = summary });
        body.Children.Add(Label("Yönetici şifresi",13,true));
        var password = DialogKit.PasswordBox();
        System.Windows.Automation.AutomationProperties.SetName(password,"Yönetici şifresi");
        var field = MakePasswordBox(password,36,14);
        field.Margin = new Thickness(0,7,0,0);
        body.Children.Add(field);
        var error = Label("Şifre yanlış. Tekrar dene.",12);
        error.Foreground = ChatTheme.ReadableText(ChatTheme.Danger,ChatTheme.PanelBg);
        error.Margin = new Thickness(0,4,0,0);
        error.Visibility = Visibility.Hidden;
        body.Children.Add(error);
        void Outline() => field.BorderBrush = error.IsVisible ? error.Foreground :
            password.IsKeyboardFocusWithin ? ChatTheme.Accent : ChatTheme.InputBorder;
        password.IsKeyboardFocusWithinChanged += (_,_) => Outline();
        var actions = new UniformGrid { Rows = 1, Columns = 2, Margin = new Thickness(0,6,0,0) };
        var cancel = new Button { Content = "Vazgeç", IsCancel = true, Height = 36,
            Background = ChatTheme.CardBg, Foreground = ChatTheme.Text, Margin = new Thickness(0,0,5,0),
            Style = ControlStyles.RoundedButtonStyle(9), Cursor = Cursors.Hand };
        var confirm = new Button { Content = "Onayla", IsDefault = true, Height = 36,
            Background = ChatTheme.Accent, Foreground = ChatTheme.AccentForeground, Margin = new Thickness(5,0,0,0),
            Style = ControlStyles.RoundedButtonStyle(9), Cursor = Cursors.Hand };
        actions.Children.Add(cancel);
        actions.Children.Add(confirm);
        body.Children.Add(actions);
        bool verified = false;
        void Update()
        {
            using var value = password.SecurePassword;
            confirm.IsEnabled = value.Length > 0;
            confirm.Opacity = confirm.IsEnabled ? 1 : .55;
            error.Visibility = Visibility.Hidden;
            Outline();
        }
        password.PasswordChanged += (_,_) => Update();
        Update();
        confirm.Click += (_,_) =>
        {
            verified = VerifyAdminSecret(password.Password);
            password.Clear();
            if (verified) dialog.DialogResult = true;
            else
            {
                error.Visibility = Visibility.Visible;
                password.Focus();
                Outline();
            }
        };
        dialog.Content = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        dialog.Loaded += (_,_) => password.Focus();
        try { return dialog.ShowDialog() == true && verified; }
        finally { password.Clear(); }
    }

    private void OpenGrantDialog(string targetUserId)
    {
        if (!peers.TryGetValue(targetUserId, out var peer))
            return;

        if (!isAdminAuthenticated || peer.IsAdmin || peer.Id == myId)
            return;

        grants.TryGetValue(peer.Id, out var old);
        if (old?.ExpiresUtc <= DateTime.UtcNow) old = null;
        var existing = old?.Perms ?? AdminPerms.None;
        var dialog = new Window
        {
            Title = "CHAT · Yetkiler",
            MaxHeight = SystemParameters.WorkArea.Height - 24,
            Width = 456,
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            Background = ChatTheme.PanelBg,
            Owner = this
        };
        foreach (var key in new[] { "PreferencesSwitchOff", "PreferencesThumb", "PreferencesCheckedThumb", "AccentBrushRes" })
            if (TryFindResource(key) is Brush brush) dialog.Resources[key] = brush;
        var root = new Border { Background = ChatTheme.PanelBg, Padding = new Thickness(24,18,24,20) };
        var stack = new StackPanel();
        TextBlock Line(string text, double size = 13, bool bold = false) => new()
        {
            Text = text, FontSize = size, Foreground = bold ? ChatTheme.Text : ChatTheme.TextMuted,
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
            TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center
        };
        var heading = Line(peer.Name,20,true);
        heading.ToolTip = peer.Name;
        stack.Children.Add(heading);
        var note = Line("Kişiye özel izinler   ·   Yalnızca seçtiklerin geçerli olur.",12);
        note.Margin = new Thickness(0,3,0,14);
        stack.Children.Add(note);
        CheckBox Permission(AdminPerms perm, string title, string detail)
        {
            var toggle = ToggleSwitch.Create(existing.HasFlag(perm));
            System.Windows.Automation.AutomationProperties.SetName(toggle,title);
            var line = new DockPanel();
            DockPanel.SetDock(toggle,Dock.Right);
            line.Children.Add(toggle);
            var labels = new StackPanel();
            labels.Children.Add(Line(title,14,true));
            if (detail.Length > 0) labels.Children.Add(Line(detail,12));
            line.Children.Add(labels);
            stack.Children.Add(new Border { Child=line, BorderThickness=new Thickness(0,0,0,1),
                BorderBrush=ChatTheme.InputBorder, Padding=new Thickness(0,9,0,9) });
            return toggle;
        }
        var profile = Permission(AdminPerms.Profile,"Özel profil","Tüm bannerlar, görsel yükleme ve özel çerçeveler");
        var chkKick = Permission(AdminPerms.Kick,"Kullanıcıyı çıkar","");
        var chkMute = Permission(AdminPerms.Mute,"Kullanıcıyı sustur","");
        var chkRoom = Permission(AdminPerms.Room,"Oda kapat","");
        var duration = new DockPanel { Margin=new Thickness(0,16,0,14) };
        var minsBox = DialogKit.Input();
        string initial = old == null ? "60" : old.ExpiresUtc > DateTime.UtcNow.AddYears(9) ? "0" :
            Math.Ceiling((old.ExpiresUtc-DateTime.UtcNow).TotalMinutes).ToString();
        minsBox.Text = initial;
        var field = MakeInputBox(minsBox,32,14);
        field.Width = 96;
        DockPanel.SetDock(field,Dock.Right);
        duration.Children.Add(field);
        var timing = new StackPanel();
        timing.Children.Add(Line("Süre (dakika)",13,true));
        timing.Children.Add(Line("0 yazarsan oturum boyunca geçerli olur.",12));
        duration.Children.Add(timing);
        stack.Children.Add(duration);
        var colorTitle = Line("Yetkili isim rengi",13,true);
        colorTitle.Margin = new Thickness(0,0,0,7);
        stack.Children.Add(colorTitle);
        string selectedColor = old?.ColorHex ?? AdminColorPresets[0].Hex;
        var colorRow = new WrapPanel();
        foreach (var preset in AdminColorPresets)
        {
            var btn = new Button
            {
                ToolTip = preset.Label, Width = 30, Height = 30,
                Margin = new Thickness(0,0,10,0), Padding = new Thickness(0),
                Background = BrushFromHex(preset.Hex), Cursor = Cursors.Hand,
                BorderThickness = new Thickness(2), Style = ControlStyles.RoundedButtonStyle(15)
            };
            System.Windows.Automation.AutomationProperties.SetName(btn,preset.Label);
            string hex = preset.Hex;
            btn.BorderThickness = new Thickness(2);
            btn.BorderBrush = hex == selectedColor ? ChatTheme.Text : Brushes.Transparent;
            btn.Click += (_, _) =>
            {
                selectedColor = hex;
                foreach (Button item in colorRow.Children)
                    item.BorderBrush = item == btn ? ChatTheme.Text : Brushes.Transparent;
            };
            colorRow.Children.Add(btn);
        }
        stack.Children.Add(colorRow);
        void Colors()
        {
            colorRow.IsEnabled = chkKick.IsChecked == true || chkMute.IsChecked == true || chkRoom.IsChecked == true;
            colorTitle.Opacity = colorRow.Opacity = colorRow.IsEnabled ? 1 : .42;
        }
        foreach (var cb in new[] {chkKick,chkMute,chkRoom}) cb.Click += (_,_) => Colors();
        Colors();
        var error = Line("",12);
        error.Foreground = ChatTheme.Danger;
        error.Visibility = Visibility.Collapsed;
        stack.Children.Add(error);
        void Fail(string text) { error.Text = text; error.Visibility = Visibility.Visible; }

        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 16, 0, 0)
        };

        var cancelBtn = new Button
        {
            Content = "Vazgeç",
            Width = 92,
            Height = 32,
            Margin = new Thickness(0, 0, 8, 0),
            Background = ChatTheme.CardBg,
            Foreground = ChatTheme.Text,
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand,
            Style = ControlStyles.RoundedButtonStyle()
        };
        cancelBtn.Click += (_, _) => dialog.DialogResult = false;

        var saveBtn = new Button
        {
            Content = old == null ? "Yetki ver" : "Güncelle",
            Width = 100,
            Height = 32,
            Background = ChatTheme.Accent,
            Foreground = ChatTheme.AccentForeground,
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand,
            Style = ControlStyles.RoundedButtonStyle()
        };

        saveBtn.Click += async (_, _) =>
        {
            AdminPerms perms = AdminPerms.None;
            if (profile.IsChecked == true) perms |= AdminPerms.Profile;
            if (chkKick.IsChecked == true) perms |= AdminPerms.Kick;
            if (chkMute.IsChecked == true) perms |= AdminPerms.Mute;
            if (chkRoom.IsChecked == true) perms |= AdminPerms.Room;

            if (perms == AdminPerms.None)
            {
                Fail("En az bir izin seç veya menüden yetkiyi kaldır.");
                return;
            }

            if (!int.TryParse(minsBox.Text.Trim(), out int mins) || mins < 0 || mins > 525600)
            {
                Fail("0 ile 525600 arasında bir dakika değeri gir.");
                return;
            }
            if (!isAdminAuthenticated || !peers.TryGetValue(peer.Id,out var recipient) || recipient.IsAdmin)
            {
                Fail("Kullanıcıya şu anda yetki verilemiyor.");
                return;
            }
            bool keepExpiry = old != null && mins > 0 && minsBox.Text.Trim() == initial;
            string duration = mins == 0 ? "Oturum boyunca" : keepExpiry
                ? $"Bitiş {old!.ExpiresUtc.ToLocalTime():dd.MM.yyyy HH:mm}" : $"{mins} dakika";
            error.Visibility = Visibility.Collapsed;
            if (!ConfirmGrant(dialog, recipient.Name, perms, duration)) return;
            if (!isAdminAuthenticated || !peers.TryGetValue(peer.Id, out var current) || current.IsAdmin ||
                current.Name != recipient.Name || current.ListenPort != recipient.ListenPort || !current.Address.Equals(recipient.Address))
            {
                Fail("Kullanıcı bilgileri değişti. İşlemi yeniden başlat.");
                return;
            }
            int sec = mins * 60;
            if (keepExpiry && old != null)
            {
                sec = (int)Math.Ceiling((old.ExpiresUtc-DateTime.UtcNow).TotalSeconds);
                if (sec <= 0) { Fail("Süre doldu. Yeni bir süre seç."); return; }
            }
            stack.IsEnabled = false;
            var grant = new AdminGrant
            {
                UserId = peer.Id,
                Name = peer.Name,
                Perms = perms,
                ColorHex = selectedColor,
                ExpiresUtc = sec == 0 ? DateTime.UtcNow.AddYears(10) : DateTime.UtcNow.AddSeconds(sec)
            };

            bool sent = await SendTcpPacketAsync(recipient, new NetworkPacket
            {
                Type = "grant_perms",
                Id = myId,
                Name = username,
                TargetId = peer.Id,
                Text = peer.Name,
                PermsValue = (int)perms,
                AdminColorHex2 = selectedColor,
                ExpiresInSec = sec
            });

            stack.IsEnabled = true;
            if (!sent) { Fail("İzinler gönderilemedi. Bağlantıyı kontrol et."); return; }
            grants[peer.Id] = grant;
            RefreshUsers();
            RefreshAllRoomMemberLists();
            if (dialog.IsVisible) dialog.DialogResult = true;
        };

        row.Children.Add(cancelBtn);
        row.Children.Add(saveBtn);
        stack.Children.Add(row);
        cancelBtn.IsCancel = true;
        root.Child = stack;
        dialog.Content = new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        DialogKit.ApplyWindowStyle(dialog);
        dialog.ShowDialog();
    }

    private async Task RevokeGrantAsync(string targetUserId)
    {
        if (!isAdminAuthenticated) return;
        if (!peers.TryGetValue(targetUserId, out var peer) || !await SendTcpPacketAsync(peer, new NetworkPacket
        {
            Type = "revoke_perms", Id = myId, Name = username, TargetId = targetUserId
        }))
        {
            MessageBox.Show(this, "Yetki kaldırma isteği gönderilemedi.", "CHAT");
            return;
        }
        grants.Remove(targetUserId);

        RefreshUsers();
        RefreshAllRoomMemberLists();
    }

    // =====================================================================
    //  TEMA SEÇİCİ VE YARDIMCI KONTROLLER
    // =====================================================================

    private static Border MakeInputBox(TextBox box, double height, double fontSize)
    {
        box.Height = height;
        box.FontSize = fontSize;
        box.Style = ControlStyles.TextBoxStyle();
        box.Background = ChatTheme.InputBg;
        box.Foreground = ChatTheme.Text;
        box.CaretBrush = ChatTheme.Text;
        box.BorderThickness = new Thickness(0);
        box.Padding = new Thickness(10, 0, 10, 0);
        box.VerticalContentAlignment = VerticalAlignment.Center;

        return new Border
        {
            Background = ChatTheme.InputBg,
            BorderBrush = ChatTheme.InputBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(2),
            Child = box
        };
    }

    private static Border MakePasswordBox(PasswordBox box, double height, double fontSize)
    {
        box.Height = height;
        box.FontSize = fontSize;
        box.Background = ChatTheme.InputBg;
        box.Foreground = ChatTheme.Text;
        box.CaretBrush = ChatTheme.Text;
        box.BorderThickness = new Thickness(0);
        box.Padding = new Thickness(10, 0, 10, 0);
        box.VerticalContentAlignment = VerticalAlignment.Center;

        return new Border
        {
            Background = ChatTheme.InputBg,
            BorderBrush = ChatTheme.InputBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(2),
            Child = box
        };
    }

    private void OpenThemePickerDialog()
    {
        var dialog = new Window
        {
            Title = "Tema Seçimi",
            Width = 540,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            ResizeMode = ResizeMode.NoResize,
            Background = ChatTheme.WindowBg,
            WindowStyle = WindowStyle.ToolWindow,
            Owner = this
        };

        var root = new Border { Background = ChatTheme.PanelBg, Padding = new Thickness(22) };
        var stack = new StackPanel();

        var headerGrid = new Grid { Margin = new Thickness(0, 0, 0, 14) };
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var titleText = new TextBlock
        {
            Text = "🎨 Hazır Temalar",
            Foreground = ChatTheme.Text,
            FontSize = 17,
            FontWeight = FontWeights.Bold,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(titleText, 0);

        var modeToggleBtn = new Button
        {
            Content = ChatTheme.SoftLight ? "🌙 Yumuşak Koyu" : "☀️ Koyu",
            Padding = new Thickness(12, 6, 12, 6),
            Background = ChatTheme.CardBg,
            Foreground = ChatTheme.Text,
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand,
            Style = ControlStyles.RoundedButtonStyle(8),
            ToolTip = ChatTheme.SoftLight
                ? "Koyu estetiği içinde yumuşak varyasyonu kapat"
                : "Koyu estetiği içinde yumuşak ton varyasyonu aç"
        };
        Grid.SetColumn(modeToggleBtn, 1);

        var wrap = new WrapPanel();

        void RebuildCards()
        {
            modeToggleBtn.Content = ChatTheme.SoftLight ? "🌙 Yumuşak Koyu" : "☀️ Koyu";
            modeToggleBtn.ToolTip = ChatTheme.SoftLight
                ? "Koyu estetiği içinde yumuşak varyasyonu kapat"
                : "Koyu estetiği içinde yumuşak ton varyasyonu aç";
            wrap.Children.Clear();

            foreach (var preset in ThemeLibrary.Presets)
            {
                string accentHex = string.IsNullOrWhiteSpace(preset.AccentHex)
                    ? AppTheme.DefaultUserAccentHex
                    : preset.AccentHex;
                Brush accentBrush = BrushFromHex(accentHex);
                bool isCurrent = string.Equals(AppSettings.Current.ThemeId, preset.Id, StringComparison.OrdinalIgnoreCase);

                var card = new Border
                {
                    Width = 232,
                    Margin = new Thickness(0, 0, 12, 12),
                    Padding = new Thickness(12),
                    CornerRadius = new CornerRadius(12),
                    Background = ChatTheme.CardBg,
                    BorderBrush = isCurrent ? accentBrush : ChatTheme.Border,
                    BorderThickness = new Thickness(isCurrent ? 2 : 1),
                    Cursor = Cursors.Hand
                };

                var cardStack = new StackPanel();

                var topRow = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 0, 0, 6) };
                var swatch = new Border
                {
                    Width = 18,
                    Height = 18,
                    CornerRadius = new CornerRadius(9),
                    Background = accentBrush,
                    Margin = new Thickness(0, 0, 8, 0)
                };
                DockPanel.SetDock(swatch, Dock.Left);

                var nameText = new TextBlock
                {
                    Text = preset.Name,
                    Foreground = ChatTheme.Text,
                    FontSize = 13.5,
                    FontWeight = FontWeights.Bold,
                    VerticalAlignment = VerticalAlignment.Center
                };
                DockPanel.SetDock(nameText, Dock.Left);

                topRow.Children.Add(swatch);
                topRow.Children.Add(nameText);
                cardStack.Children.Add(topRow);

                cardStack.Children.Add(new TextBlock
                {
                    Text = isCurrent ? "Aktif tema • Tıklayarak tekrar uygula" : "Tıklayarak bu temayı uygula",
                    Foreground = ChatTheme.TextMuted,
                    FontSize = 11,
                    TextWrapping = TextWrapping.Wrap
                });

                card.Child = cardStack;
                var selectedPreset = preset;
                card.MouseLeftButtonUp += (_, _) =>
                {
                    AppSettings.Current.ThemeId = selectedPreset.Id;
                    AppSettings.Current.CustomAccent = "";
                    AppSettings.Current.CustomBackground = "";
                    ThemeLibrary.Apply(selectedPreset.Id, ChatTheme.IsDark);
                    AppSettings.Save();
                    dialog.DialogResult = true;
                };

                wrap.Children.Add(card);
            }
        }

        modeToggleBtn.Click += (_, _) =>
        {
            // Koyu estetiği bozma: yumuşak ton/parlaklık varyasyonu içinde kal.
            bool nextSoftLight = !ChatTheme.SoftLight;
            ChatTheme.SoftLight = nextSoftLight;
            AppSettings.Current.Dark = true;
            AppTheme.SetDark(true);
            AppSettings.Save();
            RebuildCards();
        };

        headerGrid.Children.Add(titleText);
        headerGrid.Children.Add(modeToggleBtn);
        stack.Children.Add(headerGrid);

        RebuildCards();
        stack.Children.Add(wrap);

        root.Child = stack;
        dialog.Content = root;
        DialogKit.ApplyWindowStyle(dialog);
        dialog.ShowDialog();
    }
}