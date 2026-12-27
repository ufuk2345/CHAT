using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Buffers.Binary;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;

namespace AtolyeChat;

public enum ScreenShareQuality
{
    Dusuk,
    Orta,
    Kaliteli
}

public partial class MainWindow
{
    // =====================================================================
    //  SEKME OLUŞTURMA
    // =====================================================================

    private void SyncSessionAvatars(ChatSession session, IEnumerable<ChatMessage>? added = null)
    {
        if (session?.Messages == null)
            return;

        int ownFrame = CurrentAvatarFrame();
        Dictionary<int, Brush>? rings = null;
        foreach (var m in added ?? session.Messages)
        {
            if (m.IsSystem)
            {
                m.BubbleBrush = ChatTheme.CardBg;
                m.BorderBrush = ChatTheme.Border;
                m.NameBrush = ChatTheme.TextMuted;
                continue;
            }

            var av = ResolveAvatarVisual(
                displayName: string.IsNullOrWhiteSpace(m.Name) ? username : m.Name,
                isMine: m.IsMine,
                specialColorHex: m.IsMine ? MySpecialColorHex : null, peerId: m.SenderId);

            int frame = m.IsMine ? ownFrame : peers.TryGetValue(m.SenderId, out var peer) ? peer.AvatarFrame : 0;
            if (frame == 0) m.AvatarRing = null;
            else
            {
                rings ??= new();
                if (!rings.TryGetValue(frame, out var ring))
                {
                    ring = ProfileRing(frame);
                    if (ring is LinearGradientBrush && ring.CanFreeze) ring.Freeze();
                    rings[frame] = ring;
                }
                m.AvatarRing = ring;
            }
            m.AvatarBrush = av.Fill;
            m.AvatarTextBrush = av.LabelBrush;
            m.Initial = av.Label;
            m.BubbleAlignment = m.IsMine ? HorizontalAlignment.Right : HorizontalAlignment.Left;

            if (m.IsMine)
            {
                // The card surface is visibly separated from the chat in every palette.
                m.BubbleBrush = ChatTheme.CardBg;
                m.BorderBrush = ChatTheme.Border;
                m.BorderThickness = new Thickness(ChatTheme.IsDark ? 0 : 1);
                m.NameBrush = GetUserDisplayBrush(m.SenderId, isMine: true, isSystem: false);
            }
            else
            {
                m.BubbleBrush = ChatTheme.CardBg;
                m.BorderBrush = ChatTheme.Border;
                if (!m.IsFileCard && (m.BadgeVisibility != Visibility.Visible || m.BadgeText == "YÖNETİCİ"))
                    m.BorderThickness = new Thickness(ChatTheme.IsDark ? 0 : 1);
                m.NameBrush = GetUserDisplayBrush(m.SenderId, isMine: false, isSystem: false);
            }

            if (m.BadgeVisibility == Visibility.Visible)
            {
                var badge = GetBadge(m.SenderId, m.BadgeText == "YÖNETİCİ", null);
                if (badge is { } role)
                {
                    m.BadgeBackground = role.Back;
                    m.BadgeForeground = role.Fore;
                }
                else
                {
                    m.BadgeBackground = ChatTheme.CardBg;
                    m.BadgeForeground = ChatTheme.ReadableText(m.BadgeForeground, ChatTheme.CardBg);
                }
            }

            // Ardışık birden fazla mesaj tek kullanıcıya aitteyse balonu sıkı ve
            // sade tut: tekrarlanan başlık/boşluk azalır, köşe yuvarlaması iyileştirilir.
            // The message template applies compact padding to visible continuations.
            m.BubbleCornerRadius = new CornerRadius(13);
            m.BubblePadding = new Thickness(12, 8, 12, 8);
        }
    }

    private void RefreshSessionsTheme()
    {
        foreach (var session in sessions.Values)
        {
            // Other message colors and avatars are refreshed once by SyncSessionAvatars below.
            foreach (var m in session.Messages)
                m.TextBrush = ChatTheme.Text;


            // Mesaj listesinin ve öğe kapsayıcısının arkaplanı sohbet paneliyle uyumlu (şeffaf) kalsın;
            // tema geçişinde beyaz/siyah dikdörtgen zemin oluşmasın, sadece mesaj balonunun kendi rengi görünsün.
            if (session.MessagesList != null)
                session.MessagesList.Background = Brushes.Transparent;

            if (session.ScreenSharePanel != null)
            {
                session.ScreenSharePanel.Background = ChatTheme.PanelBg2;
                session.ScreenSharePanel.BorderBrush = ChatTheme.BorderStrong;
                if (fullScreenViews.TryGetValue(session, out var detached)) ApplyThemeResources(detached.Resources);
            }


            if (session.SendButton != null)
            {
                // Gönder butonu sabit mavi kalmasın: seçili temanın aksan rengini
                // her tema/aksan değişikliğinde dinamik olarak alıp sönük olmayan,
                // net bir kontrastla ayırt edilebilir tut.
                session.SendButton.Effect = null;
            }

            if (session.TransferPanel != null)
            {
                session.TransferPanel.Background = ChatTheme.CardBg;
                session.TransferPanel.BorderBrush = ChatTheme.BorderStrong;
                if (session.TransferLabel != null)
                    session.TransferLabel.Foreground = ChatTheme.Text;
                if (session.TransferBar != null)
                    session.TransferBar.Background = ChatTheme.InputBg;
            }

            // Oda paneli kendi dinamik tema kaynaklarını kullanır; gizliyken de güncellenir.

            if (session.TransferPanel != null)
            {
                session.TransferPanel.BorderBrush = ChatTheme.BorderStrong;
                session.TransferPanel.Effect = ChatTheme.CardShadow;
            }

            SyncSessionAvatars(session);
        }
    }

    private DataTemplate BuildMessageTemplate(Brush clockBrush, RoutedEventHandler onFileDownload, ChatSession session)
    {
        var dt = new DataTemplate(typeof(ChatMessage));
        var bubbleFactory = new FrameworkElementFactory(typeof(Border));
        bubbleFactory.SetValue(FrameworkElement.SnapsToDevicePixelsProperty, true);
        bubbleFactory.SetValue(FrameworkElement.TagProperty, "chat-bubble");

        bubbleFactory.SetValue(Border.MaxWidthProperty, 620.0);
        bubbleFactory.SetBinding(FrameworkElement.HorizontalAlignmentProperty,
            new Binding(nameof(ChatMessage.BubbleAlignment)));
        var bubbleStyle = new Style(typeof(Border));
        bubbleStyle.Setters.Add(new Setter(Border.CornerRadiusProperty, new Binding(nameof(ChatMessage.BubbleCornerRadius))));
        bubbleStyle.Setters.Add(new Setter(Border.BackgroundProperty, new Binding(nameof(ChatMessage.BubbleBrush))));
        bubbleStyle.Setters.Add(new Setter(Border.BorderBrushProperty, new Binding(nameof(ChatMessage.BorderBrush))));
        bubbleStyle.Setters.Add(new Setter(Border.BorderThicknessProperty, new Binding(nameof(ChatMessage.BorderThickness))));
        bubbleStyle.Setters.Add(new Setter(Border.PaddingProperty, new Binding(nameof(ChatMessage.BubblePadding))));
        var continuationBubble = new DataTrigger { Binding = new Binding(nameof(ChatMessage.IsVisualContinuation)), Value = true };
        continuationBubble.Setters.Add(new Setter(Border.CornerRadiusProperty, new CornerRadius(10)));
        continuationBubble.Setters.Add(new Setter(Border.PaddingProperty, new Thickness(12, 6, 12, 6)));
        bubbleStyle.Triggers.Add(continuationBubble);
        var fileBubbleTrigger = new DataTrigger { Binding = new Binding(nameof(ChatMessage.IsFileCard)), Value = true };
        fileBubbleTrigger.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("FileCardBackgroundBrush")));
        fileBubbleTrigger.Setters.Add(new Setter(Border.BorderBrushProperty, new DynamicResourceExtension("FileCardBorderBrush")));
        fileBubbleTrigger.Setters.Add(new Setter(Border.BorderThicknessProperty, new Thickness(1)));
        bubbleStyle.Triggers.Add(fileBubbleTrigger);
        var batchBubbleTrigger = new DataTrigger { Binding = new Binding(nameof(ChatMessage.HasGroupedParts)), Value = true };
        batchBubbleTrigger.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("FileCardBackgroundBrush")));
        batchBubbleTrigger.Setters.Add(new Setter(Border.BorderBrushProperty, new DynamicResourceExtension("FileCardBorderBrush")));
        batchBubbleTrigger.Setters.Add(new Setter(Border.BorderThicknessProperty, new Thickness(1)));
        batchBubbleTrigger.Setters.Add(new Setter(Border.PaddingProperty, new Thickness(12, 9, 12, 9)));
        batchBubbleTrigger.Setters.Add(new Setter(Border.CornerRadiusProperty, new CornerRadius(14)));
        batchBubbleTrigger.Setters.Add(new Setter(FrameworkElement.MinWidthProperty, 260.0));
        bubbleStyle.Triggers.Add(batchBubbleTrigger);
        var imageBubble = new MultiDataTrigger();
        imageBubble.Conditions.Add(new Condition(new Binding(nameof(ChatMessage.HasImagePreview)), true));
        imageBubble.Conditions.Add(new Condition(new Binding(nameof(ChatMessage.HasGroupedParts)), false));
        imageBubble.Setters.Add(new Setter(Border.PaddingProperty, new Thickness(6)));
        imageBubble.Setters.Add(new Setter(Border.CornerRadiusProperty, new CornerRadius(13)));
        bubbleStyle.Triggers.Add(imageBubble);
        // Sistem bildirimleri normal mesaj balonu yerine sade, ortalanmış bir satırdır.
        var systemBubbleTrigger = new DataTrigger { Binding = new Binding(nameof(ChatMessage.IsSystem)), Value = true };
        systemBubbleTrigger.Setters.Add(new Setter(Border.BackgroundProperty, Brushes.Transparent));
        systemBubbleTrigger.Setters.Add(new Setter(Border.BorderBrushProperty, Brushes.Transparent));
        systemBubbleTrigger.Setters.Add(new Setter(Border.BorderThicknessProperty, new Thickness(0)));
        systemBubbleTrigger.Setters.Add(new Setter(Border.PaddingProperty, new Thickness(10, 4, 10, 4)));
        systemBubbleTrigger.Setters.Add(new Setter(FrameworkElement.ToolTipProperty,
            new Binding(nameof(ChatMessage.Time)) { StringFormat = "Sistem • {0}" }));
        bubbleStyle.Triggers.Add(systemBubbleTrigger);
        bubbleFactory.SetValue(FrameworkElement.StyleProperty, bubbleStyle);

        // İçerik kapsayıcısı: normal mesaj ve dosya kartı görünümünü IsFileCard'a göre göster/gizle.
        var contentGridFactory = new FrameworkElementFactory(typeof(Grid));
        contentGridFactory.SetValue(FrameworkElement.SnapsToDevicePixelsProperty, true);

        // ---- Normal mesaj içeriği (IsFileCard = false) ----
        var normalStackFactory = new FrameworkElementFactory(typeof(StackPanel));
        normalStackFactory.SetValue(FrameworkElement.SnapsToDevicePixelsProperty, true);

        var normalStackStyle = new Style(typeof(StackPanel));
        normalStackStyle.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Visible));
        var hideNormalTrigger = new DataTrigger
        {
            Binding = new Binding(nameof(ChatMessage.IsFileCard)),
            Value = true
        };
        hideNormalTrigger.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Collapsed));
        normalStackStyle.Triggers.Add(hideNormalTrigger);
        var hideNormalBatchTrigger = new DataTrigger { Binding = new Binding(nameof(ChatMessage.HasGroupedParts)), Value = true };
        hideNormalBatchTrigger.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Collapsed));
        normalStackStyle.Triggers.Add(hideNormalBatchTrigger);
        normalStackFactory.SetValue(FrameworkElement.StyleProperty, normalStackStyle);


        // Mesaj metni için read-only TextBox: TextBlock gibi görünür ama metin seçimi ve kopyalama (Ctrl+C, sağ tık) destekler.
        var textFactory = new FrameworkElementFactory(typeof(TextBox));
        textFactory.SetBinding(TextBox.TextProperty, new Binding(nameof(ChatMessage.Text)));
        var messageTextStyle = new Style(typeof(TextBox));
        messageTextStyle.Setters.Add(new Setter(TextBox.ForegroundProperty, new Binding(nameof(ChatMessage.TextBrush))));
        messageTextStyle.Setters.Add(new Setter(TextBox.FontSizeProperty, new DynamicResourceExtension("ChatBodySize")));
        messageTextStyle.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(0, 4, 0, 0)));
        var systemTextTrigger = new DataTrigger { Binding = new Binding(nameof(ChatMessage.IsSystem)), Value = true };
        systemTextTrigger.Setters.Add(new Setter(TextBox.ForegroundProperty, new DynamicResourceExtension("LeftTextBrush")));
        systemTextTrigger.Setters.Add(new Setter(TextBox.FontSizeProperty, 12.0));
        systemTextTrigger.Setters.Add(new Setter(UIElement.OpacityProperty, 0.78));
        systemTextTrigger.Setters.Add(new Setter(TextBox.TextAlignmentProperty, TextAlignment.Center));
        systemTextTrigger.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(0)));
        messageTextStyle.Triggers.Add(systemTextTrigger);
        var hideCodeText = new DataTrigger { Binding = new Binding(nameof(ChatMessage.IsCode)), Value = true };
        hideCodeText.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Collapsed));
        messageTextStyle.Triggers.Add(hideCodeText);
        textFactory.SetValue(FrameworkElement.StyleProperty, messageTextStyle);
        textFactory.SetValue(TextBox.FontFamilyProperty, new FontFamily("Segoe UI Emoji, Segoe UI"));
        textFactory.SetValue(TextBox.TextWrappingProperty, TextWrapping.Wrap);
        textFactory.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        textFactory.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Stretch);
        textFactory.SetValue(TextBox.IsReadOnlyProperty, true);
        textFactory.SetValue(TextBox.BorderThicknessProperty, new Thickness(0));
        textFactory.SetValue(TextBox.BackgroundProperty, Brushes.Transparent);
        textFactory.SetValue(Control.PaddingProperty, new Thickness(0));
        textFactory.SetValue(UIElement.FocusableProperty, true);
        textFactory.SetValue(TextBox.CaretBrushProperty, ChatTheme.Text);
        textFactory.SetValue(TextBox.TagProperty, "message");

        var textGridFactory = new FrameworkElementFactory(typeof(Grid));
        textFactory.AddHandler(FrameworkElement.LoadedEvent, new RoutedEventHandler(AttachColorEmojiOverlay));
        textGridFactory.AppendChild(textFactory);
        normalStackFactory.AppendChild(textGridFactory);
        normalStackFactory.AppendChild(BuildMessageAccessory(session, "code", true));

        var fileCardDockFactory = BuildFileCardRow(onFileDownload, hideWhenGrouped: true);

        contentGridFactory.AppendChild(normalStackFactory);
        contentGridFactory.AppendChild(fileCardDockFactory);
        contentGridFactory.AppendChild(BuildGroupedFileContent(onFileDownload, session));
        var messageStack = new FrameworkElementFactory(typeof(StackPanel));
        messageStack.AppendChild(BuildChatSenderHeader());
        messageStack.AppendChild(BuildMessageAccessory(session, "reply", true));
        messageStack.AppendChild(contentGridFactory);
        var delivery = new FrameworkElementFactory(typeof(Button));
        delivery.SetBinding(ContentControl.ContentProperty, new Binding(nameof(ChatMessage.Delivery)));
        delivery.SetBinding(FrameworkElement.ToolTipProperty, new Binding(nameof(ChatMessage.DeliveryHint)));
        delivery.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Right);
        delivery.SetValue(Control.FontSizeProperty, 11.0);
        delivery.SetValue(Control.PaddingProperty, new Thickness(3, 0, 3, 0));
        delivery.SetValue(Control.BorderThicknessProperty, new Thickness(0));
        delivery.SetResourceReference(Control.ForegroundProperty, "LeftMutedBrush");
        var deliveryStyle = new Style(typeof(Button), ControlStyles.RoundedButtonStyle(5));
        deliveryStyle.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
        deliveryStyle.Setters.Add(new Setter(UIElement.FocusableProperty, false));
        deliveryStyle.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Collapsed));
        var retry = new DataTrigger { Binding = new Binding(nameof(ChatMessage.CanRetryDelivery)), Value = true };
        retry.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Visible));
        retry.Setters.Add(new Setter(FrameworkElement.CursorProperty, Cursors.Hand));
        retry.Setters.Add(new Setter(UIElement.FocusableProperty, true));
        retry.Setters.Add(new Setter(Control.BackgroundProperty, new DynamicResourceExtension("RoomDangerBackgroundBrush")));
        deliveryStyle.Triggers.Add(retry);
        delivery.SetValue(FrameworkElement.StyleProperty, deliveryStyle);
        delivery.AddHandler(Button.ClickEvent, new RoutedEventHandler(async (sender, args) =>
        {
            args.Handled = true;
            if (sender is Button { DataContext: ChatMessage { RetryDelivery: { } send } }) await send();
        }));
        messageStack.AppendChild(delivery);
        bubbleFactory.AppendChild(messageStack);

        var avatarFactory = new FrameworkElementFactory(typeof(Border));
        avatarFactory.SetBinding(UIElement.VisibilityProperty,
            new Binding(nameof(ChatMessage.AvatarVisibility)));
        avatarFactory.SetBinding(Border.BorderBrushProperty, new Binding(nameof(ChatMessage.AvatarRing)));
        var portrait = new FrameworkElementFactory(typeof(Border));
        portrait.SetValue(Border.CornerRadiusProperty, new CornerRadius(17));
        portrait.SetBinding(Border.BackgroundProperty, new Binding(nameof(ChatMessage.AvatarBrush)));
        avatarFactory.SetValue(FrameworkElement.TagProperty, "chat-avatar");
        avatarFactory.SetBinding(FrameworkElement.ToolTipProperty, new Binding(nameof(ChatMessage.Name)));
        avatarFactory.SetValue(Border.WidthProperty, 34.0);
        avatarFactory.SetValue(Border.HeightProperty, 34.0);
        avatarFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(17));
        avatarFactory.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Top);

        var avatarStyle = new Style(typeof(Border));
        avatarStyle.Setters.Add(new Setter(Border.BorderThicknessProperty, new Thickness(2)));
        avatarStyle.Setters.Add(new Setter(Border.PaddingProperty, new Thickness(1)));
        var unframed = new DataTrigger { Binding = new Binding(nameof(ChatMessage.AvatarRing)), Value = null };
        unframed.Setters.Add(new Setter(Border.BorderThicknessProperty, new Thickness(0)));
        unframed.Setters.Add(new Setter(Border.PaddingProperty, new Thickness(0)));
        avatarStyle.Triggers.Add(unframed);
        avatarStyle.Setters.Add(new Setter(DockPanel.DockProperty, Dock.Left));
        avatarStyle.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(0, 1, 9, 0)));

        var mineAvatarTrigger = new DataTrigger
        {
            Binding = new Binding(nameof(ChatMessage.IsMine)),
            Value = true
        };
        mineAvatarTrigger.Setters.Add(new Setter(DockPanel.DockProperty, Dock.Right));
        mineAvatarTrigger.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(9, 1, 0, 0)));
        avatarStyle.Triggers.Add(mineAvatarTrigger);
        avatarFactory.SetValue(FrameworkElement.StyleProperty, avatarStyle);

        var avatarInitial = new FrameworkElementFactory(typeof(TextBlock));
        avatarInitial.SetBinding(TextBlock.TextProperty, new Binding(nameof(ChatMessage.Initial)));
        avatarInitial.SetValue(TextBlock.FontFamilyProperty, new FontFamily("Segoe UI Emoji, Segoe UI"));
        avatarInitial.SetBinding(TextBlock.ForegroundProperty, new Binding(nameof(ChatMessage.AvatarTextBrush)));
        avatarInitial.SetValue(TextBlock.FontSizeProperty, 13.0);
        avatarInitial.SetValue(TextBlock.FontWeightProperty, FontWeights.Bold);
        avatarInitial.SetValue(TextBlock.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        avatarInitial.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center);
        portrait.AppendChild(avatarInitial);
        avatarFactory.AppendChild(portrait);

        var rowFactory = new FrameworkElementFactory(typeof(DockPanel));
        rowFactory.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 1, 0, 1));
        rowFactory.SetValue(DockPanel.LastChildFillProperty, true);
        rowFactory.SetValue(FrameworkElement.SnapsToDevicePixelsProperty, true);
        bubbleFactory.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Top);

        // Keep reactions physically outside the colored message background.
        // A wider chip strip must not stretch the bubble itself.
        var messageColumn = new FrameworkElementFactory(typeof(StackPanel));
        messageColumn.SetValue(FrameworkElement.MaxWidthProperty, 620.0);
        messageColumn.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Top);
        messageColumn.SetBinding(FrameworkElement.HorizontalAlignmentProperty,
            new Binding(nameof(ChatMessage.BubbleAlignment)));
        messageColumn.AppendChild(bubbleFactory);
        messageColumn.AppendChild(BuildMessageAccessory(session, "reaction", true));

        // Each grouped file/text part retains its own reactions, shown underneath
        // the shared bubble with a compact identifier rather than mixing counts.
        var groupedReactions = new FrameworkElementFactory(typeof(ItemsControl));
        groupedReactions.SetBinding(ItemsControl.ItemsSourceProperty, new Binding(nameof(ChatMessage.BatchParts)));
        groupedReactions.SetValue(ItemsControl.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch);
        var reactionPartTemplate = new DataTemplate(typeof(ChatMessage))
        {
            VisualTree = BuildMessageAccessory(session, "groupReaction", false)
        };
        groupedReactions.SetValue(ItemsControl.ItemTemplateProperty, reactionPartTemplate);
        messageColumn.AppendChild(groupedReactions);

        rowFactory.AppendChild(avatarFactory);
        rowFactory.AppendChild(messageColumn);

        var container = new FrameworkElementFactory(typeof(StackPanel));
        var date = new FrameworkElementFactory(typeof(TextBlock));
        date.SetBinding(TextBlock.TextProperty, new Binding(nameof(ChatMessage.DayCaption)));
        date.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        date.SetValue(TextBlock.FontSizeProperty, 12.0);
        date.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 5, 0, 12));
        date.SetResourceReference(TextBlock.ForegroundProperty, "LeftMutedBrush");
        var dayStyle = new Style(typeof(TextBlock));
        var emptyDay = new DataTrigger { Binding = new Binding(nameof(ChatMessage.DayCaption)), Value = "" };
        emptyDay.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Collapsed));
        dayStyle.Triggers.Add(emptyDay);
        date.SetValue(FrameworkElement.StyleProperty, dayStyle);
        container.AppendChild(date);
        var divider = new FrameworkElementFactory(typeof(Grid));
        divider.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 4, 0, 12));
        var dividerStyle = new Style(typeof(Grid));
        dividerStyle.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Collapsed));
        var unread = new DataTrigger { Binding = new Binding(nameof(ChatMessage.StartsUnread)), Value = true };
        unread.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Visible));
        dividerStyle.Triggers.Add(unread);
        divider.SetValue(FrameworkElement.StyleProperty, dividerStyle);
        var rule = new FrameworkElementFactory(typeof(Border));
        rule.SetValue(FrameworkElement.HeightProperty, 1.0);
        rule.SetValue(UIElement.OpacityProperty, 0.6);
        rule.SetResourceReference(Border.BackgroundProperty, "AccentBrushRes");
        divider.AppendChild(rule);
        var marker = new FrameworkElementFactory(typeof(TextBlock));
        marker.SetValue(TextBlock.TextProperty, "Yeni mesajlar");
        marker.SetValue(TextBlock.FontSizeProperty, 12.0);
        marker.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
        marker.SetValue(TextBlock.PaddingProperty, new Thickness(12, 2, 12, 2));
        marker.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        marker.SetResourceReference(TextBlock.ForegroundProperty, "AccentTextBrush");
        marker.SetResourceReference(TextBlock.BackgroundProperty, "FileDownloadOverlayBrush");
        divider.AppendChild(marker);
        container.AppendChild(divider);
        container.AppendChild(rowFactory);
        dt.VisualTree = container;
        return dt;
    }

    private static FrameworkElementFactory BuildChatSenderHeader()
    {
        var header = new FrameworkElementFactory(typeof(Border));
        header.SetValue(FrameworkElement.TagProperty, "chat-sender-header");
        header.SetBinding(UIElement.VisibilityProperty, new Binding(nameof(ChatMessage.HeaderVisibility)));
        header.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Stretch);
        header.SetValue(FrameworkElement.SnapsToDevicePixelsProperty, true);
        header.SetValue(TextOptions.TextFormattingModeProperty, TextFormattingMode.Display);
        header.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 0, 4));
        header.SetValue(Border.BackgroundProperty, Brushes.Transparent);

        var line = new FrameworkElementFactory(typeof(DockPanel));
        line.SetValue(DockPanel.LastChildFillProperty, false);

        var name = new FrameworkElementFactory(typeof(TextBlock));
        name.SetBinding(TextBlock.TextProperty, new Binding(nameof(ChatMessage.Name)));
        name.SetBinding(TextBlock.ForegroundProperty, new Binding(nameof(ChatMessage.NameBrush)));
        name.SetBinding(FrameworkElement.ToolTipProperty, new Binding(nameof(ChatMessage.Name)));
        name.SetValue(TextBlock.FontSizeProperty, 12.5);
        name.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
        name.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        name.SetValue(FrameworkElement.MaxWidthProperty, 180.0);
        name.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        name.SetValue(DockPanel.DockProperty, Dock.Left);
        name.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 7, 0));

        var badge = new FrameworkElementFactory(typeof(Border));
        var badgeStyle = new Style(typeof(Border));
        badgeStyle.Setters.Add(new Setter(UIElement.VisibilityProperty, new Binding(nameof(ChatMessage.BadgeVisibility))));
        var admin = new DataTrigger { Binding = new Binding(nameof(ChatMessage.BadgeText)), Value = "YÖNETİCİ" };
        admin.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Collapsed));
        badgeStyle.Triggers.Add(admin);
        badge.SetValue(FrameworkElement.StyleProperty, badgeStyle);

        var shield = new FrameworkElementFactory(typeof(System.Windows.Shapes.Path));
        var shieldStyle = new Style(typeof(System.Windows.Shapes.Path));
        shieldStyle.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Collapsed));
        var showShield = new DataTrigger { Binding = new Binding(nameof(ChatMessage.BadgeText)), Value = "YÖNETİCİ" };
        showShield.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Visible));
        shieldStyle.Triggers.Add(showShield);
        shield.SetValue(FrameworkElement.StyleProperty, shieldStyle);
        shield.SetValue(System.Windows.Shapes.Path.DataProperty, Geometry.Parse(
            "F0 M10,0 L19,3 V9 Q19,16 10,21 Q1,16 1,9 V3 Z M4,10 L6,8 9,11 14,5.8 16,7.8 9,15 Z"));
        shield.SetValue(System.Windows.Shapes.Shape.StretchProperty, Stretch.Uniform);
        shield.SetBinding(System.Windows.Shapes.Shape.FillProperty, new Binding(nameof(ChatMessage.NameBrush)));
        shield.SetValue(FrameworkElement.WidthProperty, 12.0);
        shield.SetValue(FrameworkElement.HeightProperty, 14.0);
        shield.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        shield.SetValue(FrameworkElement.MarginProperty, new Thickness(-3,0,5,0));
        shield.SetValue(FrameworkElement.ToolTipProperty, "Yönetici");
        shield.SetValue(System.Windows.Automation.AutomationProperties.NameProperty, "Yönetici");
        badge.SetBinding(Border.BackgroundProperty, new Binding(nameof(ChatMessage.BadgeBackground)));
        badge.SetValue(Border.CornerRadiusProperty, new CornerRadius(4));
        badge.SetValue(Border.PaddingProperty, new Thickness(5, 1, 5, 1));
        badge.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        badge.SetValue(DockPanel.DockProperty, Dock.Left);
        badge.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 7, 0));
        var badgeText = new FrameworkElementFactory(typeof(TextBlock));
        badgeText.SetBinding(TextBlock.TextProperty, new Binding(nameof(ChatMessage.BadgeText)));
        badgeText.SetBinding(TextBlock.ForegroundProperty, new Binding(nameof(ChatMessage.BadgeForeground)));
        badgeText.SetValue(TextBlock.FontSizeProperty, 9.5);
        badgeText.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
        badge.AppendChild(badgeText);
        var time = new FrameworkElementFactory(typeof(TextBlock));
        time.SetBinding(TextBlock.TextProperty, new Binding(nameof(ChatMessage.TimeCaption)));
        time.SetResourceReference(TextBlock.ForegroundProperty, "MessageClockBrush");
        time.SetValue(TextBlock.FontSizeProperty, 10.5);
        time.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        time.SetValue(DockPanel.DockProperty, Dock.Right);
        time.SetValue(FrameworkElement.MarginProperty, new Thickness(4, 0, 0, 0));
        var receipt = new FrameworkElementFactory(typeof(TextBlock));
        receipt.SetBinding(TextBlock.TextProperty, new Binding(nameof(ChatMessage.Delivery)));
        receipt.SetBinding(FrameworkElement.ToolTipProperty, new Binding(nameof(ChatMessage.DeliveryHint)));
        receipt.SetResourceReference(TextBlock.ForegroundProperty, "MessageClockBrush");
        receipt.SetValue(TextBlock.FontSizeProperty, 10.5);
        receipt.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        receipt.SetValue(FrameworkElement.MarginProperty, new Thickness(4, 0, 0, 0));
        receipt.SetValue(DockPanel.DockProperty, Dock.Right);
        var receiptStyle = new Style(typeof(TextBlock));
        receiptStyle.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Collapsed));
        foreach (var mark in new[] { "…", "✓", "✓✓" })
        {
            var visible = new DataTrigger { Binding = new Binding(nameof(ChatMessage.Delivery)), Value = mark };
            visible.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Visible));
            receiptStyle.Triggers.Add(visible);
        }
        receipt.SetValue(FrameworkElement.StyleProperty, receiptStyle);
        line.AppendChild(receipt);
        line.AppendChild(time);
        line.AppendChild(name);
        line.AppendChild(badge);
        line.AppendChild(shield);

        header.AppendChild(line);
        return header;
    }



    private static Binding GalleryBinding() => new("DataContext.HasImageGallery")
    {
        RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(ItemsControl), 1)
    };

    private static FrameworkElementFactory BuildChatImageTile(RoutedEventHandler onFileDownload)
    {
        var tile = new FrameworkElementFactory(typeof(Grid));
        tile.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
        tile.SetValue(FrameworkElement.MinWidthProperty, 42.0);
        tile.SetValue(FrameworkElement.MinHeightProperty, 42.0);
        tile.AddHandler(FrameworkElement.SizeChangedEvent, new SizeChangedEventHandler((sender, _) =>
        {
            if (sender is Grid grid)
                grid.Clip = new RectangleGeometry(new Rect(0, 0, grid.ActualWidth, grid.ActualHeight), 10, 10);
        }));
        var tileStyle = new Style(typeof(Grid));
        var noImage = new DataTrigger { Binding = new Binding(nameof(ChatMessage.ImagePreview)), Value = null };
        noImage.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Collapsed));
        tileStyle.Triggers.Add(noImage);
        var galleryTile = new DataTrigger { Binding = GalleryBinding(), Value = true };
        galleryTile.Setters.Add(new Setter(FrameworkElement.WidthProperty, 172.0));
        galleryTile.Setters.Add(new Setter(FrameworkElement.HeightProperty, 128.0));
        galleryTile.Setters.Add(new Setter(Panel.BackgroundProperty, new DynamicResourceExtension("FileCardIconBackgroundBrush")));
        tileStyle.Triggers.Add(galleryTile);
        tile.SetValue(FrameworkElement.StyleProperty, tileStyle);
        tile.AddHandler(UIElement.MouseLeftButtonUpEvent, new MouseButtonEventHandler((sender, e) =>
        {
            if (sender is Grid grid && ReferenceEquals(e.OriginalSource, grid) && grid.Children.OfType<Image>().FirstOrDefault() is Image image)
                OpenChatImagePreview(image, e);
        }));

        var preview = new FrameworkElementFactory(typeof(Image));
        preview.SetBinding(Image.SourceProperty, new Binding(nameof(ChatMessage.ImagePreview)));

        preview.SetValue(FrameworkElement.CursorProperty, Cursors.Hand);
        preview.SetValue(FrameworkElement.ToolTipProperty, "Görseli büyüt");
        preview.AddHandler(UIElement.MouseLeftButtonUpEvent, new MouseButtonEventHandler(OpenChatImagePreview));
        preview.AddHandler(FrameworkElement.SizeChangedEvent, new SizeChangedEventHandler((sender, _) =>
        {
            if (sender is Image image)
                image.Clip = new RectangleGeometry(new Rect(0, 0, image.ActualWidth, image.ActualHeight), 10, 10);
        }));
        preview.SetValue(UIElement.SnapsToDevicePixelsProperty, true);
        preview.SetValue(RenderOptions.BitmapScalingModeProperty, BitmapScalingMode.HighQuality);
        var imageStyle = new Style(typeof(Image));
        imageStyle.Setters.Add(new Setter(Image.StretchProperty, Stretch.Uniform));
        imageStyle.Setters.Add(new Setter(FrameworkElement.MaxWidthProperty, 380.0));
        imageStyle.Setters.Add(new Setter(FrameworkElement.MaxHeightProperty, 270.0));
        imageStyle.Setters.Add(new Setter(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center));
        imageStyle.Setters.Add(new Setter(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center));
        var fitTile = new DataTrigger { Binding = GalleryBinding(), Value = true };
        fitTile.Setters.Add(new Setter(FrameworkElement.MaxWidthProperty, 172.0));
        fitTile.Setters.Add(new Setter(FrameworkElement.MaxHeightProperty, 128.0));
        imageStyle.Triggers.Add(fitTile);
        preview.SetValue(FrameworkElement.StyleProperty, imageStyle);
        tile.AppendChild(preview);

        var download = new FrameworkElementFactory(typeof(Button));
        download.SetValue(FrameworkElement.TagProperty, "image-download");
        download.SetValue(FrameworkElement.WidthProperty, 32.0);
        download.SetValue(FrameworkElement.HeightProperty, 32.0);
        download.SetValue(FrameworkElement.MarginProperty, new Thickness(5));
        download.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Right);
        download.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Top);
        download.SetValue(Control.PaddingProperty, new Thickness(0));
        download.SetValue(Control.BorderThicknessProperty, new Thickness(1));
        download.SetResourceReference(Control.BorderBrushProperty, "FileCardBorderBrush");
        download.SetResourceReference(Control.BackgroundProperty, "ImageActionBackgroundBrush");
        download.SetValue(FrameworkElement.CursorProperty, Cursors.Hand);
        download.SetValue(FrameworkElement.ToolTipProperty, "Orijinal görseli indir");
        download.SetValue(System.Windows.Automation.AutomationProperties.NameProperty, "Orijinal görseli indir");
        var downloadStyle = new Style(typeof(Button), ControlStyles.RoundedButtonStyle(8));
        downloadStyle.Setters.Add(new Setter(UIElement.OpacityProperty, 0.0));
        downloadStyle.Setters.Add(new Setter(UIElement.IsHitTestVisibleProperty, false));
        var hover = new DataTrigger
        {
            Binding = new Binding("IsMouseOver") { RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(Grid), 1) },
            Value = true
        };
        hover.Setters.Add(new Setter(UIElement.OpacityProperty, 1.0));
        hover.Setters.Add(new Setter(UIElement.IsHitTestVisibleProperty, true));
        downloadStyle.Triggers.Add(hover);
        var focus = new Trigger { Property = UIElement.IsKeyboardFocusWithinProperty, Value = true };
        focus.Setters.Add(new Setter(UIElement.OpacityProperty, 1.0));
        focus.Setters.Add(new Setter(UIElement.IsHitTestVisibleProperty, true));
        downloadStyle.Triggers.Add(focus);
        download.SetValue(FrameworkElement.StyleProperty, downloadStyle);
        var icon = new FrameworkElementFactory(typeof(System.Windows.Shapes.Path));
        icon.SetValue(System.Windows.Shapes.Path.DataProperty, Geometry.Parse("M10,2 L10,13 M5,8 L10,13 L15,8 M2,14 L2,18 L18,18 L18,14"));
        icon.SetValue(FrameworkElement.WidthProperty, 16.0);
        icon.SetValue(FrameworkElement.HeightProperty, 16.0);
        icon.SetValue(System.Windows.Shapes.Path.StretchProperty, Stretch.Uniform);
        icon.SetResourceReference(System.Windows.Shapes.Path.StrokeProperty, "LeftTextBrush");
        icon.SetValue(System.Windows.Shapes.Path.StrokeThicknessProperty, 1.7);
        icon.SetValue(System.Windows.Shapes.Path.StrokeLineJoinProperty, PenLineJoin.Round);
        icon.SetValue(System.Windows.Shapes.Path.StrokeStartLineCapProperty, PenLineCap.Round);
        icon.SetValue(System.Windows.Shapes.Path.StrokeEndLineCapProperty, PenLineCap.Round);
        download.AppendChild(icon);
        download.AddHandler(Button.ClickEvent, onFileDownload);
        tile.AppendChild(download);
        return tile;
    }


    private static FrameworkElementFactory BuildFileCardRow(RoutedEventHandler onFileDownload, bool hideWhenGrouped)
    {
        var fileCardRoot = new FrameworkElementFactory(typeof(StackPanel));
        var fileCardDockFactory = new FrameworkElementFactory(typeof(DockPanel));
        fileCardDockFactory.SetValue(FrameworkElement.SnapsToDevicePixelsProperty, true);

        var fileCardStyle = new Style(typeof(StackPanel));
        fileCardStyle.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Collapsed));
        var showFileCardTrigger = new DataTrigger
        {
            Binding = new Binding(nameof(ChatMessage.IsFileCard)),
            Value = true
        };
        showFileCardTrigger.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Visible));
        fileCardStyle.Triggers.Add(showFileCardTrigger);
        if (hideWhenGrouped)
        {
            var hideGroup = new DataTrigger { Binding = new Binding(nameof(ChatMessage.HasGroupedParts)), Value = true };
            hideGroup.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Collapsed));
            fileCardStyle.Triggers.Add(hideGroup);
        }
        fileCardRoot.SetValue(FrameworkElement.StyleProperty, fileCardStyle);

        fileCardRoot.AppendChild(BuildChatImageTile(onFileDownload));

        // Keep the document row as a fallback when an image cannot be decoded.
        var documentStyle = new Style(typeof(DockPanel));
        documentStyle.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Collapsed));
        var noPreview = new DataTrigger { Binding = new Binding(nameof(ChatMessage.ImagePreview)), Value = null };
        noPreview.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Visible));
        documentStyle.Triggers.Add(noPreview);
        fileCardDockFactory.SetValue(FrameworkElement.StyleProperty, documentStyle);

        // The same image presentation is used for individual and batched files.

        // Tek renkli, katlanmış köşeli belge: harici görsel veya emoji fontu gerekmez.
        var fileIconBackground = new FrameworkElementFactory(typeof(Border));
        fileIconBackground.SetValue(FrameworkElement.WidthProperty, 38.0);
        fileIconBackground.SetValue(FrameworkElement.HeightProperty, 38.0);
        fileIconBackground.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
        fileIconBackground.SetResourceReference(Border.BackgroundProperty, "FileCardIconBackgroundBrush");
        fileIconBackground.SetValue(DockPanel.DockProperty, Dock.Left);
        fileIconBackground.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        fileIconBackground.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 10, 0));
        var fileIconFactory = new FrameworkElementFactory(typeof(System.Windows.Shapes.Path));
        var fileIconStyle = new Style(typeof(System.Windows.Shapes.Path));
        fileIconStyle.Setters.Add(new Setter(Shape.StrokeProperty, new DynamicResourceExtension("LeftTextBrush")));
        fileIconStyle.Setters.Add(new Setter(System.Windows.Shapes.Path.DataProperty,
            Geometry.Parse("M5,2 L14,2 L19,7 L19,22 L5,22 Z M14,2 L14,7 L19,7 M8,12 L16,12 M8,16 L16,16")));
        foreach (var (category, data) in new[]
        {
            ("archive", "M3,6 H21 V21 H3 Z M2,2 H22 V6 H2 Z M10,10 H14"),
            ("image", "M3,3 H21 V21 H3 Z M3,17 L9,11 L13,15 L16,12 L21,17 M15,7 A2,2 0 1 0 19,7 A2,2 0 1 0 15,7"),
            ("code", "M8,5 L2,12 L8,19 M16,5 L22,12 L16,19 M14,3 L10,21"),
            ("audio", "M9,18 V5 L20,2 V15 M9,18 A3,3 0 1 0 3,18 A3,3 0 1 0 9,18 M20,15 A3,3 0 1 0 14,15 A3,3 0 1 0 20,15"),
            ("video", "M3,4 H21 V20 H3 Z M10,8 L16,12 L10,16 Z")
        })
        {
            var kind = new DataTrigger { Binding = new Binding(nameof(ChatMessage.FileCategory)), Value = category };
            kind.Setters.Add(new Setter(System.Windows.Shapes.Path.DataProperty, Geometry.Parse(data)));
            fileIconStyle.Triggers.Add(kind);
        }
        fileIconFactory.SetValue(FrameworkElement.StyleProperty, fileIconStyle);
        fileIconFactory.SetValue(FrameworkElement.WidthProperty, 22.0);
        fileIconFactory.SetValue(FrameworkElement.HeightProperty, 24.0);
        fileIconFactory.SetValue(System.Windows.Shapes.Path.StretchProperty, Stretch.Uniform);
        fileIconFactory.SetResourceReference(System.Windows.Shapes.Path.StrokeProperty, "LeftTextBrush");
        fileIconFactory.SetValue(System.Windows.Shapes.Path.StrokeThicknessProperty, 1.7);
        fileIconFactory.SetValue(System.Windows.Shapes.Path.StrokeLineJoinProperty, PenLineJoin.Round);
        fileIconFactory.SetValue(System.Windows.Shapes.Path.StrokeStartLineCapProperty, PenLineCap.Round);
        fileIconFactory.SetValue(System.Windows.Shapes.Path.StrokeEndLineCapProperty, PenLineCap.Round);
        fileIconFactory.SetValue(System.Windows.Shapes.Path.SnapsToDevicePixelsProperty, true);
        fileIconFactory.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        fileIconFactory.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        fileIconBackground.AppendChild(fileIconFactory);

        var downloadBtnFactory = new FrameworkElementFactory(typeof(Button));
        downloadBtnFactory.SetBinding(Button.ContentProperty, new Binding(nameof(ChatMessage.DownloadButtonText)));
        downloadBtnFactory.SetValue(Button.FontSizeProperty, 12.0);
        downloadBtnFactory.SetValue(Button.FontWeightProperty, FontWeights.SemiBold);
        downloadBtnFactory.SetResourceReference(Button.ForegroundProperty, "LeftTextBrush");
        downloadBtnFactory.SetResourceReference(Button.BackgroundProperty, "ChatToolsSurface");
        downloadBtnFactory.SetResourceReference(Button.BorderBrushProperty, "FileCardBorderBrush");
        downloadBtnFactory.SetValue(Button.BorderThicknessProperty, new Thickness(1));

        var actionTemplate = new DataTemplate();
        var actionRow = new FrameworkElementFactory(typeof(StackPanel));
        actionRow.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
        var actionIcon = new FrameworkElementFactory(typeof(System.Windows.Shapes.Path));
        actionIcon.SetValue(FrameworkElement.WidthProperty, 13.0);
        actionIcon.SetValue(FrameworkElement.HeightProperty, 13.0);
        actionIcon.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 6, 0));
        actionIcon.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        actionIcon.SetValue(Shape.StretchProperty, Stretch.Uniform);
        actionIcon.SetResourceReference(Shape.StrokeProperty, "LeftTextBrush");
        actionIcon.SetValue(Shape.StrokeThicknessProperty, 1.7);
        actionIcon.SetValue(Shape.StrokeLineJoinProperty, PenLineJoin.Round);
        actionIcon.SetValue(Shape.StrokeStartLineCapProperty, PenLineCap.Round);
        actionIcon.SetValue(Shape.StrokeEndLineCapProperty, PenLineCap.Round);
        var actionIconStyle = new Style(typeof(System.Windows.Shapes.Path));
        actionIconStyle.Setters.Add(new Setter(System.Windows.Shapes.Path.DataProperty, Geometry.Parse("M10,2 V13 M5,8 L10,13 L15,8 M3,15 V18 H17 V15")));
        foreach (string label in new[] { "Dosyayı Aç", "İndirildi" })
        {
            var open = new DataTrigger { Binding = new Binding(), Value = label };
            open.Setters.Add(new Setter(System.Windows.Shapes.Path.DataProperty, Geometry.Parse("M2,5 H8 L11,8 H20 V19 H2 Z M5,15 L9,11 H22 L18,19")));
            actionIconStyle.Triggers.Add(open);
        }
        actionIcon.SetValue(FrameworkElement.StyleProperty, actionIconStyle);
        var actionLabel = new FrameworkElementFactory(typeof(TextBlock));
        actionLabel.SetBinding(TextBlock.TextProperty, new Binding());
        actionLabel.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        actionRow.AppendChild(actionIcon);
        actionRow.AppendChild(actionLabel);
        actionTemplate.VisualTree = actionRow;
        downloadBtnFactory.SetValue(ContentControl.ContentTemplateProperty, actionTemplate);
        var downloadStyle = new Style(typeof(Button), ControlStyles.RoundedButtonStyle(8));

        downloadBtnFactory.SetValue(FrameworkElement.StyleProperty, downloadStyle);
        downloadBtnFactory.SetValue(Button.PaddingProperty, new Thickness(8, 5, 8, 5));
        downloadBtnFactory.SetValue(Button.CursorProperty, Cursors.Hand);
        downloadBtnFactory.SetValue(DockPanel.DockProperty, Dock.Right);
        downloadBtnFactory.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        downloadBtnFactory.SetValue(FrameworkElement.MarginProperty, new Thickness(8, 0, 0, 0));
        downloadBtnFactory.AddHandler(Button.ClickEvent, onFileDownload);

        var fileInfoStackFactory = new FrameworkElementFactory(typeof(StackPanel));
        fileInfoStackFactory.SetValue(FrameworkElement.SnapsToDevicePixelsProperty, true);
        fileInfoStackFactory.SetValue(StackPanel.OrientationProperty, Orientation.Vertical);
        fileInfoStackFactory.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        fileInfoStackFactory.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 0, 0));

        var fileNameFactory = new FrameworkElementFactory(typeof(TextBlock));
        fileNameFactory.SetBinding(TextBlock.TextProperty, new Binding(nameof(ChatMessage.FileName)));
        fileNameFactory.SetValue(TextBlock.FontSizeProperty, 13.0);
        fileNameFactory.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
        fileNameFactory.SetResourceReference(TextBlock.ForegroundProperty, "LeftTextBrush");
        fileNameFactory.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        fileNameFactory.SetBinding(FrameworkElement.ToolTipProperty, new Binding(nameof(ChatMessage.FileName)));
        fileNameFactory.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        fileNameFactory.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 0, 2));

        var fileSizeFactory = new FrameworkElementFactory(typeof(TextBlock));
        fileSizeFactory.SetBinding(TextBlock.TextProperty, new Binding(nameof(ChatMessage.FileSizeText)));
        fileSizeFactory.SetValue(TextBlock.FontSizeProperty, 11.0);
        fileSizeFactory.SetResourceReference(TextBlock.ForegroundProperty, "LeftMutedBrush");
        fileSizeFactory.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        fileSizeFactory.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 0, 0));

        fileInfoStackFactory.AppendChild(fileNameFactory);
        fileInfoStackFactory.AppendChild(fileSizeFactory);

        fileCardDockFactory.AppendChild(fileIconBackground);
        fileCardDockFactory.AppendChild(downloadBtnFactory);
        fileCardDockFactory.AppendChild(fileInfoStackFactory);

        fileCardRoot.AppendChild(fileCardDockFactory);
        return fileCardRoot;
    }

    private FrameworkElementFactory BuildGroupedFileContent(RoutedEventHandler onFileDownload, ChatSession session)
    {
        var stack = new FrameworkElementFactory(typeof(StackPanel));
        var stackStyle = new Style(typeof(StackPanel));
        stackStyle.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Collapsed));
        var show = new DataTrigger { Binding = new Binding(nameof(ChatMessage.HasGroupedParts)), Value = true };
        show.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Visible));
        stackStyle.Triggers.Add(show);
        stack.SetValue(FrameworkElement.StyleProperty, stackStyle);


        // One real, shared outer bubble; every inner row keeps its own
        // ChatMessage DataContext for download, copy and delete actions.
        var parts = new FrameworkElementFactory(typeof(ItemsControl));
        parts.SetBinding(ItemsControl.ItemsSourceProperty, new Binding(nameof(ChatMessage.BatchParts)));
        var partsStyle = new Style(typeof(ItemsControl));
        var gallery = new DataTrigger { Binding = new Binding(nameof(ChatMessage.HasImageGallery)), Value = true };
        gallery.Setters.Add(new Setter(FrameworkElement.WidthProperty, 360.0));
        gallery.Setters.Add(new Setter(ItemsControl.ItemsPanelProperty,
            new ItemsPanelTemplate(new FrameworkElementFactory(typeof(WrapPanel)))));
        partsStyle.Triggers.Add(gallery);
        parts.SetValue(FrameworkElement.StyleProperty, partsStyle);
        parts.SetValue(ItemsControl.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch);
        var partTemplate = new DataTemplate(typeof(ChatMessage));
        var partBorder = new FrameworkElementFactory(typeof(Border));
        partBorder.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        partBorder.SetValue(FrameworkElement.TagProperty, "chat-action-target");
        var partStyle = new Style(typeof(Border));
        partStyle.Setters.Add(new Setter(Border.PaddingProperty, new Thickness(1, 3, 1, 3)));
        var galleryItem = new DataTrigger { Binding = GalleryBinding(), Value = true };
        galleryItem.Setters.Add(new Setter(FrameworkElement.WidthProperty, 180.0));
        galleryItem.Setters.Add(new Setter(Border.PaddingProperty, new Thickness(4)));
        partStyle.Triggers.Add(galleryItem);
        var fullRow = new MultiDataTrigger();
        fullRow.Conditions.Add(new Condition(GalleryBinding(), true));
        fullRow.Conditions.Add(new Condition(new Binding(nameof(ChatMessage.ImagePreview)), null));
        fullRow.Setters.Add(new Setter(FrameworkElement.WidthProperty, 360.0));
        partStyle.Triggers.Add(fullRow);
        partBorder.SetValue(FrameworkElement.StyleProperty, partStyle);
        var grid = new FrameworkElementFactory(typeof(Grid));
        var text = new FrameworkElementFactory(typeof(TextBox));
        text.SetBinding(TextBox.TextProperty, new Binding(nameof(ChatMessage.Text)));
        text.SetResourceReference(TextBox.ForegroundProperty, "LeftTextBrush");
        text.SetResourceReference(TextBox.FontSizeProperty, "ChatBodySize");
        text.SetValue(TextBox.FontFamilyProperty, new FontFamily("Segoe UI Emoji, Segoe UI"));
        text.SetValue(TextBox.TextWrappingProperty, TextWrapping.Wrap);
        text.SetValue(TextBox.IsReadOnlyProperty, true);
        text.SetValue(TextBox.BackgroundProperty, Brushes.Transparent);
        text.SetValue(TextBox.BorderThicknessProperty, new Thickness(0));
        text.SetValue(Control.PaddingProperty, new Thickness(0, 0, 0, 3));
        text.SetValue(TextBox.TagProperty, "message");
        var textStyle = new Style(typeof(TextBox));
        textStyle.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Visible));
        var hideText = new DataTrigger { Binding = new Binding(nameof(ChatMessage.IsFileCard)), Value = true };
        hideText.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Collapsed));
        textStyle.Triggers.Add(hideText);
        var hideCode = new DataTrigger { Binding = new Binding(nameof(ChatMessage.IsCode)), Value = true };
        hideCode.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Collapsed));
        textStyle.Triggers.Add(hideCode);
        text.SetValue(FrameworkElement.StyleProperty, textStyle);
        text.AddHandler(FrameworkElement.LoadedEvent, new RoutedEventHandler(AttachColorEmojiOverlay));
        grid.AppendChild(text);
        grid.AppendChild(BuildFileCardRow(onFileDownload, hideWhenGrouped: false));
        var partStack = new FrameworkElementFactory(typeof(StackPanel));
        partStack.AppendChild(BuildMessageAccessory(session, "reply", false));
        partStack.AppendChild(grid);
        partStack.AppendChild(BuildMessageAccessory(session, "code", false));
        partBorder.AppendChild(partStack);
        partTemplate.VisualTree = partBorder;
        parts.SetValue(ItemsControl.ItemTemplateProperty, partTemplate);
        stack.AppendChild(parts);
        return stack;
    }
    private static void RecomputeMessageGroups(ChatSession session)
    {
        if (session?.Messages == null)
            return;

        // Group by explicit send ID and sender, never by clock time. Keep the
        // first arrival as the visible root, even when later parts interleave.
        var roots = new List<ChatMessage>();
        var batches = new Dictionary<(string Sender, string Batch, bool IsMine), List<ChatMessage>>();
        foreach (var message in session.Messages)
        {
            if (message.IsSystem || string.IsNullOrEmpty(message.SendBatchId) ||
                string.IsNullOrEmpty(message.SenderId))
            {
                roots.Add(message);
                continue;
            }
            var key = (message.SenderId, message.SendBatchId, message.IsMine);
            if (!batches.TryGetValue(key, out var batch))
            {
                batch = new List<ChatMessage>();
                batches.Add(key, batch);
                roots.Add(message);
            }
            batch.Add(message);
        }

        var groupedRoots = new Dictionary<ChatMessage, ChatMessage[]>();
        foreach (var batch in batches.Values)
        {
            if (batch.Count > 1)
                groupedRoots[batch[0]] = batch.OrderBy(m => m.SendBatchIndex).ToArray();
        }
        foreach (var message in session.Messages)
            message.SetBatchParts(groupedRoots.TryGetValue(message, out var ordered) ? ordered : Array.Empty<ChatMessage>());

        // Preserve the ListBox's existing containers, selection and scroll
        // whenever possible; appending a row does not reset the entire list.
        var visible = session.DisplayMessages;
        var rootSet = new HashSet<ChatMessage>(roots);
        for (int i = visible.Count - 1; i >= 0; i--)
        {
            if (!rootSet.Contains(visible[i]))
            {
                visible[i].SetBatchParts(Array.Empty<ChatMessage>());
                visible.RemoveAt(i);
            }
        }
        for (int i = 0; i < roots.Count; i++)
        {
            var root = roots[i];
            if (i < visible.Count && ReferenceEquals(visible[i], root))
                continue;
            int oldIndex = visible.IndexOf(root);
            if (oldIndex >= 0)
                visible.Move(oldIndex, i);
            else
                visible.Insert(i, root);
        }

        ChatMessage? prev = null;
        foreach (var m in roots)
        {
            ApplyGrouping(m, prev);
            prev = m;
        }
    }

    private static void ApplyGrouping(ChatMessage m, ChatMessage? prev)
    {
        var day = m.SentAt?.Date;
        m.DayCaption = m.IsSystem || day == null || prev?.SentAt?.Date == day ? ""
            : day == DateTime.Today ? "Bugün" : day == DateTime.Today.AddDays(-1) ? "Dün"
            : day.Value.ToString("d MMMM yyyy", CultureInfo.GetCultureInfo("tr-TR"));
        bool cont = false;
        if (prev != null && !m.IsSystem && !prev.IsSystem && m.SentAt?.Date == prev.SentAt?.Date &&
                !string.IsNullOrWhiteSpace(prev.SenderId) &&
                string.Equals(prev.SenderId, m.SenderId, StringComparison.OrdinalIgnoreCase) &&
                prev.IsMine == m.IsMine)
            {
                var t1 = ParseClock(prev.Time);
                var t2 = ParseClock(m.Time);
                cont = t1 == null || t2 == null || Math.Abs((t2.Value - t1.Value).TotalMinutes) <= 5;
            }
        if (m.IsGroupContinuation != cont) m.IsGroupContinuation = cont;
    }
    private static TimeSpan? ParseClock(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        return TimeSpan.TryParse(text.Trim(), out var t) ? t : null;
    }

    private const string RoomPeopleGeometry = "M9,12 A3,3 0 1 0 9,6 A3,3 0 1 0 9,12 M2,20 L2,18 C2,14 5,13 9,13 C13,13 16,14 16,18 L16,20 M17,6 A3,3 0 0 1 17,12 M18,14 C21,15 22,16 22,19";
    private const string RoomLockGeometry = "M5,11 L19,11 L19,22 L5,22 Z M8,11 L8,7 A4,4 0 0 1 16,7 L16,11 M12,15 L12,18";
    private const string RoomOpenGeometry = "M9,3 L5,21 M18,3 L14,21 M3,9 L21,9 M1,15 L19,15";
    private const string RoomShareGeometry = "M3,3 L21,3 L21,16 L3,16 Z M9,21 L15,21 M12,16 L12,21 M12,12 L12,6 M9,9 L12,6 L15,9";
    private const string RoomStopGeometry = "M5,5 L19,5 L19,19 L5,19 Z";
    private const string RoomCloseGeometry = "M4,6 L20,6 M8,6 L8,3 L16,3 L16,6 M6,6 L7,21 L17,21 L18,6 M10,10 L10,17 M14,10 L14,17";
    private const string RoomLeaveGeometry = "M11,3 L4,3 L4,21 L11,21 M10,12 L22,12 M17,7 L22,12 L17,17";

    private static System.Windows.Shapes.Path RoomIcon(string geometry, double size, string brushKey)
    {
        var icon = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse(geometry),
            Width = size,
            Height = size,
            Stretch = Stretch.Uniform,
            StrokeThickness = 1.7,
            StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            IsHitTestVisible = false,
            SnapsToDevicePixels = true
        };
        icon.SetResourceReference(Shape.StrokeProperty, brushKey);
        return icon;
    }

    private static StackPanel BuildRoomActionContent(string label, string geometry, string brushKey)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var icon = RoomIcon(geometry, 16, brushKey);
        icon.Margin = new Thickness(0, 0, 7, 0);
        var text = new TextBlock
        {
            Text = label,
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        };
        text.SetResourceReference(TextBlock.ForegroundProperty, brushKey);
        content.Children.Add(icon);
        content.Children.Add(text);
        return content;
    }

    private static DataTemplate BuildRoomMemberTemplate()
    {
        var template = new DataTemplate(typeof(RoomMemberItem));
        var row = new FrameworkElementFactory(typeof(DockPanel));
        row.SetValue(DockPanel.LastChildFillProperty, true);
        row.SetBinding(FrameworkElement.ToolTipProperty, new Binding(nameof(RoomMemberItem.DisplayText)));

        var avatarGrid = new FrameworkElementFactory(typeof(Grid));
        avatarGrid.SetValue(FrameworkElement.WidthProperty, 32.0);
        avatarGrid.SetValue(FrameworkElement.HeightProperty, 32.0);
        avatarGrid.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        avatarGrid.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 9, 0));
        avatarGrid.SetValue(DockPanel.DockProperty, Dock.Left);
        var avatar = new FrameworkElementFactory(typeof(Border));
        avatar.SetValue(Border.CornerRadiusProperty, new CornerRadius(16));
        avatar.SetBinding(Border.BackgroundProperty, new Binding(nameof(RoomMemberItem.AvatarBrush)));
        var initial = new FrameworkElementFactory(typeof(TextBlock));
        initial.SetBinding(TextBlock.TextProperty, new Binding(nameof(RoomMemberItem.Initial)));
        initial.SetBinding(TextBlock.ForegroundProperty, new Binding(nameof(RoomMemberItem.AvatarTextBrush)));
        initial.SetValue(TextBlock.FontSizeProperty, 13.0);
        initial.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
        initial.SetValue(TextBlock.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        initial.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center);
        avatar.AppendChild(initial);
        avatarGrid.AppendChild(avatar);
        var online = new FrameworkElementFactory(typeof(Border));
        online.SetValue(FrameworkElement.WidthProperty, 11.0);
        online.SetValue(FrameworkElement.HeightProperty, 11.0);
        online.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
        online.SetValue(Border.BorderThicknessProperty, new Thickness(1.5));
        online.SetResourceReference(Border.BackgroundProperty, "RoomMemberOnlineBrush");
        online.SetResourceReference(Border.BorderBrushProperty, "RoomPanelBackgroundBrush");
        online.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Right);
        online.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Bottom);
        avatarGrid.AppendChild(online);
        row.AppendChild(avatarGrid);

        var labels = new FrameworkElementFactory(typeof(StackPanel));
        labels.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        var name = new FrameworkElementFactory(typeof(TextBlock));
        name.SetBinding(TextBlock.TextProperty, new Binding(nameof(RoomMemberItem.MemberName)));
        name.SetBinding(TextBlock.ForegroundProperty, new Binding(nameof(RoomMemberItem.NameBrush)));
        name.SetValue(TextBlock.FontSizeProperty, 12.5);
        name.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
        name.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        var memberLine = new FrameworkElementFactory(typeof(DockPanel));
        var liveBadge = new FrameworkElementFactory(typeof(Border));
        liveBadge.SetValue(DockPanel.DockProperty,Dock.Right);
        liveBadge.SetValue(Border.CornerRadiusProperty,new CornerRadius(5));
        liveBadge.SetValue(Border.PaddingProperty,new Thickness(5,2,5,2));
        liveBadge.SetValue(FrameworkElement.MarginProperty,new Thickness(4,0,0,0));
        liveBadge.SetResourceReference(Border.BackgroundProperty,"RoomDangerBackgroundBrush");
        liveBadge.SetBinding(UIElement.VisibilityProperty,new Binding(nameof(RoomMemberItem.IsSharingScreen))
        {
            Converter = new BooleanToVisibilityConverter()
        });
        var liveText = new FrameworkElementFactory(typeof(TextBlock));
        liveText.SetBinding(TextBlock.TextProperty,new Binding(nameof(RoomMemberItem.ScreenBadge)));
        liveText.SetResourceReference(TextBlock.ForegroundProperty,"RoomDangerForegroundBrush");
        liveText.SetValue(TextBlock.FontSizeProperty,10.0);
        liveText.SetValue(TextBlock.FontWeightProperty,FontWeights.Bold);
        liveBadge.AppendChild(liveText);
        memberLine.AppendChild(liveBadge);
        memberLine.AppendChild(name);
        labels.AppendChild(memberLine);

        var roleRow = new FrameworkElementFactory(typeof(DockPanel));
        roleRow.SetBinding(UIElement.VisibilityProperty, new Binding(nameof(RoomMemberItem.RoleVisibility)));
        roleRow.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 2, 0, 0));
        var crown = new FrameworkElementFactory(typeof(System.Windows.Shapes.Path));
        crown.SetValue(System.Windows.Shapes.Path.DataProperty, Geometry.Parse("M2,5 L7,10 L12,3 L17,10 L22,5 L19,19 L5,19 Z M5,22 L19,22"));
        crown.SetValue(FrameworkElement.WidthProperty, 11.0);
        crown.SetValue(FrameworkElement.HeightProperty, 11.0);
        crown.SetValue(Shape.StretchProperty, Stretch.Uniform);
        crown.SetValue(Shape.StrokeThicknessProperty, 1.5);
        crown.SetValue(Shape.StrokeLineJoinProperty, PenLineJoin.Round);
        crown.SetResourceReference(Shape.StrokeProperty, "RoomOwnerRoleBrush");
        crown.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 4, 0));
        crown.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        crown.SetValue(DockPanel.DockProperty, Dock.Left);
        crown.SetBinding(UIElement.VisibilityProperty, new Binding(nameof(RoomMemberItem.OwnerVisibility)));
        roleRow.AppendChild(crown);
        var role = new FrameworkElementFactory(typeof(TextBlock));
        role.SetBinding(TextBlock.TextProperty, new Binding(nameof(RoomMemberItem.RoleText)));
        role.SetBinding(TextBlock.ForegroundProperty, new Binding(nameof(RoomMemberItem.RoleBrush)));
        role.SetValue(TextBlock.FontSizeProperty, 10.5);
        role.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        roleRow.AppendChild(role);
        labels.AppendChild(roleRow);

        var status = new FrameworkElementFactory(typeof(TextBlock));
        status.SetBinding(TextBlock.TextProperty, new Binding(nameof(RoomMemberItem.StatusText)));
        status.SetBinding(UIElement.VisibilityProperty, new Binding(nameof(RoomMemberItem.StatusVisibility)));
        status.SetResourceReference(TextBlock.ForegroundProperty, "LeftMutedBrush");
        status.SetValue(TextBlock.FontSizeProperty, 10.5);
        status.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        status.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 2, 0, 0));
        labels.AppendChild(status);
        row.AppendChild(labels);
        template.VisualTree = row;
        return template;
    }

    private ChatSession CreateSessionTab(
        string sessionId,
        string roomId,
        string title,
        string subtitle,
        string? targetPeerId,
        bool closable, bool select = true)
    {
        if (sessions.TryGetValue(sessionId, out var existing))
        {
            if (select && AppSettings.Current.HiddenChats.Remove(sessionId)) AppSettings.Save();
            if (select) ChatTabs.SelectedItem = existing.Tab;
            return existing;
        }

        var messages = new ObservableCollection<ChatMessage>();
        var messagesList = new ListBox
        {
            Margin = new Thickness(20, 12, 20, 18),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0)
        };
        VirtualizingPanel.SetIsVirtualizing(messagesList, true);
        VirtualizingPanel.SetVirtualizationMode(messagesList, VirtualizationMode.Recycling);
        // Pixel scrolling avoids jumping by a whole (sometimes very tall) code message.
        VirtualizingPanel.SetScrollUnit(messagesList, ScrollUnit.Pixel);
        VirtualizingPanel.SetCacheLength(messagesList, new VirtualizationCacheLength(0.75));
        VirtualizingPanel.SetCacheLengthUnit(messagesList, VirtualizationCacheLengthUnit.Page);
        ScrollViewer.SetCanContentScroll(messagesList, true);
        ScrollViewer.SetHorizontalScrollBarVisibility(messagesList, ScrollBarVisibility.Disabled);
        ScrollViewer.SetVerticalScrollBarVisibility(messagesList, ScrollBarVisibility.Auto);

        var itemContainerStyle = new Style(typeof(ListBoxItem));
        itemContainerStyle.Setters.Add(new Setter(HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));
        itemContainerStyle.Setters.Add(new Setter(BackgroundProperty, Brushes.Transparent));
        itemContainerStyle.Setters.Add(new Setter(BorderThicknessProperty, new Thickness(0)));
        // Alt boşluk üst boşluktan büyük tutulur: en alttaki mesaj balonunun
        // alt kenarı sohbet alanının tabana yapışmamasını, nefes payı bırakır.
        itemContainerStyle.Setters.Add(new Setter(MarginProperty, new DynamicResourceExtension("ChatRowSpacing")));
        var continuationItem = new DataTrigger { Binding = new Binding(nameof(ChatMessage.IsVisualContinuation)), Value = true };
        continuationItem.Setters.Add(new Setter(MarginProperty, new DynamicResourceExtension("ChatContinuationSpacing")));
        itemContainerStyle.Triggers.Add(continuationItem);
        var systemItemTrigger = new DataTrigger { Binding = new Binding(nameof(ChatMessage.IsSystem)), Value = true };
        systemItemTrigger.Setters.Add(new Setter(MarginProperty, new Thickness(0, 2, 0, 5)));
        itemContainerStyle.Triggers.Add(systemItemTrigger);
        itemContainerStyle.Setters.Add(new Setter(FocusableProperty, false));
        itemContainerStyle.Setters.Add(new Setter(Control.IsTabStopProperty, false));

        // Seçili satırda sistemin çizdiği geniş yatyalı vurgunun/şeridin
        // balon sınırlarını bozmasını engelle: şeffaf, kenarsız şablon;
        // balonun kendi kenarlığı/arkaplanı okunabilirliği sürdürür.
        var itemTemplate = new ControlTemplate(typeof(ListBoxItem));
        var itemBorderFactory = new FrameworkElementFactory(typeof(Border));
        itemBorderFactory.Name = "Bd";
        itemBorderFactory.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        itemBorderFactory.SetValue(Border.BorderBrushProperty, Brushes.Transparent);
        itemBorderFactory.SetValue(Border.BorderThicknessProperty, new Thickness(0));
        itemBorderFactory.SetValue(Border.PaddingProperty, new Thickness(0));
        itemBorderFactory.SetValue(FrameworkElement.SnapsToDevicePixelsProperty, true);
        var presenterFactory = new FrameworkElementFactory(typeof(ContentPresenter));
        presenterFactory.SetValue(ContentPresenter.ContentSourceProperty, "Content");
        presenterFactory.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Stretch);
        presenterFactory.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        presenterFactory.SetValue(FrameworkElement.MarginProperty, new Thickness(0));
        itemBorderFactory.AppendChild(presenterFactory);
        itemTemplate.VisualTree = itemBorderFactory;
        itemContainerStyle.Setters.Add(new Setter(Control.TemplateProperty, itemTemplate));

        messagesList.ItemContainerStyle = itemContainerStyle;

        var inputBox = new TextBox
        {
            Style = ControlStyles.TextBoxStyle(),
            FontSize = 14,
            FontFamily = new FontFamily("Segoe UI Emoji, Segoe UI"),
            MinHeight = 32,
            MaxHeight = 140,
            Padding = new Thickness(10, 6, 10, 6),
            Background = Brushes.Transparent,
            Foreground = ChatTheme.Text,
            CaretBrush = ChatTheme.Text,
            BorderThickness = new Thickness(0),
            VerticalContentAlignment = VerticalAlignment.Top,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(4, 0, 4, 0),
            Visibility = Visibility.Visible,
            AcceptsReturn = true,
            AcceptsTab = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        inputBox.SetResourceReference(Control.ForegroundProperty, "LeftTextBrush");
        inputBox.SetResourceReference(TextBox.CaretBrushProperty, "LeftTextBrush");
        inputBox.ContextMenu = CreateInputContextMenu(inputBox);

        var fileAddIcon = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M2,9 L16,9 M9,2 L9,16"),
            Width = 18,
            Height = 18,
            Stretch = Stretch.Uniform,
            StrokeThickness = 2.2,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            SnapsToDevicePixels = true
        };
        fileAddIcon.SetResourceReference(System.Windows.Shapes.Path.StrokeProperty, "LeftTextBrush");

        var fileButton = new Button
        {
            Content = fileAddIcon,
            Width = 36,
            MinWidth = 36,
            Height = 34,
            Foreground = ChatTheme.Text,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Margin = new Thickness(2, 0, 2, 0),
            Cursor = Cursors.Hand,
            ToolTip = "Dosya veya görsel gönder (En fazla 5 GB)",
            Style = ControlStyles.RoundedButtonStyle(8)
        };

        var emojiButton = new Button
        {
            Content = RoomIcon("M10,2 A8,8 0 1 0 10,18 A8,8 0 1 0 10,2 M6,7 H6.2 M14,7 H14.2 M6,11 Q10,15 14,11", 19, "LeftTextBrush"),
            Width = 36,
            MinWidth = 36,
            Height = 34,
            Foreground = ChatTheme.Text,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Margin = new Thickness(2, 0, 6, 0),
            Cursor = Cursors.Hand,
            ToolTip = "Emoji ekle",
            Style = ControlStyles.RoundedButtonStyle(8)
        };

        fileButton.SetResourceReference(Control.ForegroundProperty, "LeftTextBrush");
        emojiButton.SetResourceReference(Control.ForegroundProperty, "LeftTextBrush");

        var sendButton = new Button
        {
            Content = RoomIcon("M3,3 L21,10 L3,17 L6,10 Z M6,10 H21", 21, "AccentForegroundBrush"),
            Width = 46,
            MinWidth = 46,
            Height = 44,
            Padding = new Thickness(0),
            Foreground = ChatTheme.AccentForeground,
            Background = AppTheme.AccentBrush,
            BorderBrush = ChatTheme.BorderStrong,
            BorderThickness = new Thickness(1),
            Margin = new Thickness(10, 0, 0, 0),
            Cursor = Cursors.Hand,
            ToolTip = "Gönder (Enter)",
            Style = ControlStyles.RoundedButtonStyle(13)
        };
        sendButton.SetResourceReference(Control.BackgroundProperty, "AccentBrushRes");
        sendButton.SetResourceReference(Control.ForegroundProperty, "AccentForegroundBrush");
        sendButton.SetResourceReference(Control.BorderBrushProperty, "ComposerHoverBorderBrush");

        var transferBorder = new Border
        {
            Background = ChatTheme.CardBg,
            BorderBrush = ChatTheme.BorderStrong,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(14, 10, 14, 12),
            Margin = new Thickness(20, 0, 20, 10),
            HorizontalAlignment = HorizontalAlignment.Center,
            MinWidth = 360,
            MaxWidth = 520,
            Visibility = Visibility.Collapsed,
            Effect = ChatTheme.CardShadow
        };

        var transferStack = new StackPanel();
        var transferHeaderDock = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };

        var transferBadge = new TextBlock
        {
            Text = "📎 DOSYA AKTARIMI",
            Foreground = AppTheme.AccentBrush,
            FontSize = 10.5,
            FontWeight = FontWeights.Bold,
            VerticalAlignment = VerticalAlignment.Center
        };
        transferBadge.SetResourceReference(TextBlock.ForegroundProperty, "AccentTextBrush");
        DockPanel.SetDock(transferBadge, Dock.Left);

        var transferPercentText = new TextBlock
        {
            Text = "%0",
            Foreground = ChatTheme.Green,
            FontSize = 11.5,
            FontWeight = FontWeights.Bold,
            VerticalAlignment = VerticalAlignment.Center
        };
        transferPercentText.SetResourceReference(TextBlock.ForegroundProperty, "RoomMemberOnlineBrush");
        DockPanel.SetDock(transferPercentText, Dock.Right);

        transferHeaderDock.Children.Add(transferBadge);
        transferHeaderDock.Children.Add(transferPercentText);

        var transferLabel = new TextBlock
        {
            Text = "Dosya aktarılıyor...",
            Foreground = ChatTheme.Text,
            FontSize = 12,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(0, 0, 0, 7)
        };

        var transferBar = new ProgressBar
        {
            Height = 6,
            Minimum = 0,
            Maximum = 100,
            Value = 0,
            Background = ChatTheme.InputBg,
            Foreground = ChatTheme.Green,
            BorderThickness = new Thickness(0)
        };

        transferBar.SetResourceReference(Control.BackgroundProperty, "FileCardIconBackgroundBrush");
        transferBar.SetResourceReference(Control.ForegroundProperty, "AccentBrushRes");
        transferStack.Children.Add(transferHeaderDock);
        transferStack.Children.Add(transferLabel);
        transferStack.Children.Add(transferBar);
        transferBorder.Child = transferStack;

        var roomMembersList = new ListBox
        {
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = ChatTheme.Text,
            FontSize = 12
        };
        roomMembersList.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled);
        roomMembersList.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Auto);
        roomMembersList.SetResourceReference(Control.ForegroundProperty, "LeftTextBrush");
        var memberItemStyle = new Style(typeof(ListBoxItem));
        memberItemStyle.Setters.Add(new Setter(HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));
        memberItemStyle.Setters.Add(new Setter(BackgroundProperty, Brushes.Transparent));
        memberItemStyle.Setters.Add(new Setter(BorderThicknessProperty, new Thickness(0)));
        memberItemStyle.Setters.Add(new Setter(PaddingProperty, new Thickness(5, 6, 5, 6)));
        memberItemStyle.Setters.Add(new Setter(MarginProperty, new Thickness(0, 0, 0, 2)));
        memberItemStyle.Setters.Add(new Setter(CursorProperty, Cursors.Hand));
        var memberContainerTemplate = new ControlTemplate(typeof(ListBoxItem));
        var memberBorder = new FrameworkElementFactory(typeof(Border));
        memberBorder.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        memberBorder.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
        memberBorder.SetValue(Border.CornerRadiusProperty, new CornerRadius(9));
        var memberPresenter = new FrameworkElementFactory(typeof(ContentPresenter));
        memberPresenter.SetValue(ContentPresenter.ContentSourceProperty, "Content");
        memberPresenter.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Stretch);
        memberPresenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        memberBorder.AppendChild(memberPresenter);
        memberContainerTemplate.VisualTree = memberBorder;
        memberItemStyle.Setters.Add(new Setter(Control.TemplateProperty, memberContainerTemplate));
        var memberHover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        memberHover.Setters.Add(new Setter(BackgroundProperty, new DynamicResourceExtension("LeftItemHoverBrush")));
        memberItemStyle.Triggers.Add(memberHover);
        var memberSelected = new Trigger { Property = ListBoxItem.IsSelectedProperty, Value = true };
        memberSelected.Setters.Add(new Setter(BackgroundProperty, new DynamicResourceExtension("LeftItemSelectedBrush")));
        memberItemStyle.Triggers.Add(memberSelected);
        var watchable = new MultiDataTrigger();
        watchable.Conditions.Add(new Condition(new Binding(nameof(RoomMemberItem.IsSharingScreen)), true));
        watchable.Conditions.Add(new Condition(new Binding(nameof(RoomMemberItem.IsSelf)), false));
        watchable.Setters.Add(new Setter(CursorProperty,Cursors.Hand));
        watchable.Setters.Add(new Setter(ToolTipProperty,"Yayını izle"));
        memberItemStyle.Triggers.Add(watchable);
        roomMembersList.ItemContainerStyle = memberItemStyle;
        roomMembersList.ItemTemplate = BuildRoomMemberTemplate();
        roomMembersList.PreviewMouseRightButtonDown += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject source)
                roomMembersList.SelectedItem = (ItemsControl.ContainerFromElement(roomMembersList, source) as ListBoxItem)?.Content;
        };

        bool isRoomTab = roomId != GeneralRoomId && string.IsNullOrWhiteSpace(targetPeerId);
        bool canCloseInitial = isRoomTab &&
            knownRooms.TryGetValue(roomId, out var initRoom) &&
            CanCloseRoom(initRoom);

        var closeRoomButton = new Button
        {
            Content = BuildRoomActionContent("Odayı Kapat", RoomCloseGeometry, "RoomDangerForegroundBrush"),
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Padding = new Thickness(10, 7, 10, 7),
            Margin = new Thickness(0, 8, 0, 0),
            MinHeight = 34,
            BorderThickness = new Thickness(1),
            Cursor = Cursors.Hand,
            Visibility = canCloseInitial ? Visibility.Visible : Visibility.Collapsed,
            Style = ControlStyles.RoundedButtonStyle(8),
            ToolTip = "Odayı kapat (kırmızı yönetim eylemi)"
        };
        closeRoomButton.SetResourceReference(Control.BackgroundProperty, "RoomDangerBackgroundBrush");
        closeRoomButton.SetResourceReference(Control.BorderBrushProperty, "RoomDangerBorderBrush");
        closeRoomButton.SetResourceReference(Control.ForegroundProperty, "RoomDangerForegroundBrush");

        var leaveRoomButton = new Button
        {
            Content = BuildRoomActionContent("Odadan Ayrıl", RoomLeaveGeometry, "LeftTextBrush"),
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Padding = new Thickness(10, 7, 10, 7),
            Margin = new Thickness(0, 8, 0, 0),
            MinHeight = 34,
            BorderThickness = new Thickness(1),
            Cursor = Cursors.Hand,
            Style = ControlStyles.RoundedButtonStyle(8),
            Visibility = isRoomTab && !canCloseInitial ? Visibility.Visible : Visibility.Collapsed
        };
        leaveRoomButton.SetResourceReference(Control.BackgroundProperty, "FileCardBackgroundBrush");
        leaveRoomButton.SetResourceReference(Control.BorderBrushProperty, "FileCardBorderBrush");
        leaveRoomButton.SetResourceReference(Control.ForegroundProperty, "LeftTextBrush");
        leaveRoomButton.Click += async (_, _) => await LeaveRoomAsync(roomId);

        var shareScreenButton = new Button
        {
            Content = BuildRoomActionContent("Ekran Paylaş", RoomShareGeometry, "RoomAccentForegroundBrush"),
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Padding = new Thickness(10, 7, 10, 7),
            Margin = new Thickness(0, 8, 0, 0),
            MinHeight = 34,
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand,
            Style = ControlStyles.RoundedButtonStyle(8),
            Visibility = isRoomTab ? Visibility.Visible : Visibility.Collapsed
        };
        shareScreenButton.SetResourceReference(Control.BackgroundProperty, "AccentBrushRes");
        shareScreenButton.SetResourceReference(Control.ForegroundProperty, "RoomAccentForegroundBrush");

        var roomMembersPanel = new Border
        {
            Width = 210,
            BorderThickness = new Thickness(1, 0, 0, 0),
            Padding = new Thickness(12),
            Visibility = roomId != GeneralRoomId && targetPeerId == null
                ? Visibility.Visible
                : Visibility.Collapsed
        };
        roomMembersPanel.SetResourceReference(Border.BackgroundProperty, "RoomPanelBackgroundBrush");
        roomMembersPanel.SetResourceReference(Border.BorderBrushProperty, "RoomPanelBorderBrush");

        var session = new ChatSession
        {
            SessionId = sessionId,
            RoomId = roomId,
            Title = title,
            TargetPeerId = targetPeerId,
            Messages = messages,
            MessagesList = messagesList,
            InputBox = inputBox,
            TransferPanel = transferBorder,
            TransferLabel = transferLabel,
            TransferPercentText = transferPercentText,
            TransferBar = transferBar,
            RoomMembersPanel = roomMembersPanel,
            RoomMembersList = roomMembersList,
            CloseRoomButton = closeRoomButton,
            LeaveRoomButton = leaveRoomButton,
            SendButton = sendButton
        };

        messagesList.ItemsSource = session.DisplayMessages;
        session.Messages.CollectionChanged += (_, args) =>
        {
            if (args.NewItems == null || session.TargetPeerId == null) return;
            session.LastActivity = (args.NewItems[0] as ChatMessage)?.SentAt?.Ticks ?? 0;
            if (!restoringHistory && DirectSidebar.IsVisible) RefreshRoomsList();
        };
        shareScreenButton.Click += (_, _) => ToggleMyScreenShareInRoom(session, shareScreenButton);

        Brush clockBrush = ChatTheme.IsDark ? ChatTheme.Make("#B5C2DC") : ChatTheme.TextMuted;
        messagesList.ItemTemplate = BuildMessageTemplate(clockBrush, async (sender, _) =>
        {
            if (sender is Button { DataContext: ChatMessage { IsFileCard: true } msg } button)
            {
                if (Equals(button.Tag, "image-download"))
                    await DownloadChatImageAsync(session, msg);
                else
                    await DownloadFileFromCard(session, msg);
            }
        }, session);

        session.Messages.CollectionChanged += (_, change) =>
        {
            if (restoringHistory) return;
            if (change.NewItems != null) SyncSessionAvatars(session, change.NewItems.Cast<ChatMessage>());
            if (change.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Add &&
                change.NewStartingIndex == session.Messages.Count - 1 &&
                change.NewItems?[0] is ChatMessage added && string.IsNullOrEmpty(added.SendBatchId))
            {
                ApplyGrouping(added, session.DisplayMessages.LastOrDefault());
                session.DisplayMessages.Add(added);
            }
            else RecomputeMessageGroups(session);
        };
        messagesList.Loaded += (_, _) =>
        {
            SyncSessionAvatars(session);
            RecomputeMessageGroups(session);
        };
        messagesList.CacheMode = null;

        AttachMessageCopyPopup(messagesList);
        AttachMessageCopyPopupScroll(messagesList);

        messagesList.PreviewMouseRightButtonDown += (_, e) =>
        {
            var bubble = FindAncestorWithChatMessage(e.OriginalSource as DependencyObject, messagesList);
            if (bubble?.DataContext is not ChatMessage cmMsg)
                return;

            var ctx = CreateDarkContextMenu();

            var copyItem = DarkMenuItem("📋  Mesajı Kopyala");
            if (cmMsg.IsFileCard && copyItem.Header is TextBlock copyHeader) copyHeader.Text = "Dosya adını kopyala";
            copyItem.Click += (_, _) => TrySetClipboard(cmMsg.IsFileCard ? cmMsg.FileName ?? "" : cmMsg.Text ?? "");

            var copyFullItem = DarkMenuItem("📄  Gönderen ve Saatle Kopyala");
            copyFullItem.Click += (_, _) => TrySetClipboard($"[{cmMsg.Time}] {cmMsg.Name}: {(cmMsg.IsFileCard ? cmMsg.FileName : cmMsg.Text)}");

            var deleteItem = DarkMenuItem("🗑️  Mesajı Sil", ChatTheme.Danger);
            deleteItem.IsEnabled = CanDeleteMessage(session, cmMsg);
            deleteItem.Click += async (_, _) => await DeleteMessageInSessionAsync(session, cmMsg);

            if (!cmMsg.IsSystem)
            {
                var replyItem = DarkMenuItem("Yanıtla");
                replyItem.Click += (_, _) => SetReplyTarget(session, CreateReplyReference(cmMsg));
                var reactItem = DarkMenuItem("Tepki ekle");
                reactItem.Click += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Input,
                    new Action(() => OpenEmojiPopup(bubble, emoji => _ = ToggleReactionAsync(session, cmMsg, emoji))));
                ctx.Items.Add(replyItem);
                ctx.Items.Add(reactItem);
                if (cmMsg.IsMine && !cmMsg.IsFileCard)
                {
                    var edit = DarkMenuItem("Mesajı düzenle");
                    edit.Click += async (_, _) => await EditOwnMessageAsync(session, cmMsg);
                    ctx.Items.Add(edit);
                }
                ctx.Items.Add(DarkSeparator());
            }
            ctx.Items.Add(copyItem);
            ctx.Items.Add(copyFullItem);
            ctx.Items.Add(DarkSeparator());
            ctx.Items.Add(deleteItem);

            bubble.ContextMenu = ctx;
            ctx.PlacementTarget = bubble;
            ctx.IsOpen = true;
            e.Handled = true;
        };

        emojiButton.Click += (_, _) => OpenEmojiPopup(emojiButton, inputBox);
        fileButton.Click += (_, _) =>
        {
            var dialog = new OpenFileDialog { Title = "Gönderilecek dosyayı veya görseli seç", Multiselect = true };
            if (dialog.ShowDialog() == true)
                QueuePendingFiles(session, dialog.FileNames);
        };
        sendButton.Click += async (_, _) => await SendMessageToSession(session);
        // TextBox does not normally execute Paste for an image-only clipboard.
        inputBox.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.V && Keyboard.Modifiers == ModifierKeys.Control && TryQueueClipboardImage(session))
                e.Handled = true;
        };
        DataObject.AddPastingHandler(inputBox, (_, e) =>
        {
            if (TryQueueClipboardImage(session)) e.CancelCommand();
        });
        inputBox.PreviewKeyDown += async (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                if (Keyboard.Modifiers != ModifierKeys.Control &&
                    (Keyboard.Modifiers != ModifierKeys.None || !AppSettings.Current.EnterSends))
                    return;
                e.Handled = true;
                await SendMessageToSession(session);
            }
            else if (e.Key == Key.Escape)
            {
                e.Handled = true;
                if (session.PendingReply != null)
                {
                    SetReplyTarget(session, null);
                    return;
                }
                session.InputBox.Clear();
                session.InputBox.Focus();
                Keyboard.ClearFocus();
            }
        };

        // Her sekmenin yazma bildirimi kendi zamanına bağlıdır; ilk tuşta
        // gönder, sürekli yazarken paketleri sınırla, durunca alıcıda kaybolsun.
        RestoreDraft(session);
        DateTime lastTypingSentUtc = DateTime.MinValue;
        inputBox.TextChanged += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(inputBox.Text))
            {
                lastTypingSentUtc = DateTime.MinValue;
                return;
            }

            var now = DateTime.UtcNow;
            if (now - lastTypingSentUtc >= typingThrottle)
            {
                lastTypingSentUtc = now;
                if (session.TargetPeerId != myId && AppSettings.Current.ShareTyping) SendTypingNotification(session);
            }
        };

        var headerBorder = new Border
        {
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(22, 14, 22, 14)
        };
        headerBorder.SetResourceReference(Border.BackgroundProperty, "RoomHeaderBackgroundBrush");
        headerBorder.SetResourceReference(Border.BorderBrushProperty, "RoomPanelBorderBrush");
        Grid.SetRow(headerBorder, 0);
        Grid.SetColumnSpan(headerBorder, 2);

        var headerStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var headerTitle = new TextBlock
        {
            Text = title,
            FontSize = 18,
            FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        headerTitle.SetResourceReference(TextBlock.ForegroundProperty, "LeftTextBrush");
        var headerSubtitle = new TextBlock
        {
            Text = subtitle,
            FontSize = 11.5,
            Margin = new Thickness(0, 3, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        headerSubtitle.SetResourceReference(TextBlock.ForegroundProperty, "LeftMutedBrush");
        if (isRoomTab)
        {
            var titleRow = new DockPanel { LastChildFill = true };
            bool locked = knownRooms.TryGetValue(roomId, out var headerRoom) && headerRoom.IsLocked;
            headerTitle.Text = headerRoom?.Name ?? title;
            headerTitle.ToolTip = headerTitle.Text;
            var headerIcon = RoomIcon(locked ? RoomLockGeometry : RoomOpenGeometry, 18, "LeftMutedBrush");
            headerIcon.Margin = new Thickness(0, 0, 8, 0);
            DockPanel.SetDock(headerIcon, Dock.Left);
            titleRow.Children.Add(headerIcon);
            titleRow.Children.Add(headerTitle);
            headerStack.Children.Add(titleRow);
            headerSubtitle.SetBinding(TextBlock.TextProperty, new Binding("Items.Count")
            {
                Source = roomMembersList,
                StringFormat = (locked ? "Şifreli oda" : "Açık oda") + " • {0} kişi"
            });
            headerStack.Children.Add(headerSubtitle);

            // Bu düğme panel kapatıldığında da başlıkta kalır; Auto sütun
            // görünür olmayan panel için sıfır genişliğe iner.
            var toggleContent = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var toggleIcon = RoomIcon(RoomPeopleGeometry, 17, "LeftTextBrush");
            toggleIcon.Margin = new Thickness(0, 0, 6, 0);
            var toggleCount = new TextBlock
            {
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            toggleCount.SetBinding(TextBlock.TextProperty, new Binding("Items.Count") { Source = roomMembersList });
            toggleCount.SetResourceReference(TextBlock.ForegroundProperty, "LeftTextBrush");
            toggleContent.Children.Add(toggleIcon);
            toggleContent.Children.Add(toggleCount);
            var membersToggle = new Button
            {
                Content = toggleContent,
                MinWidth = 54,
                Height = 34,
                Padding = new Thickness(10, 5, 10, 5),
                Margin = new Thickness(10, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand,
                Style = ControlStyles.RoundedButtonStyle(8)
            };
            membersToggle.SetResourceReference(Control.BorderBrushProperty, "RoomPanelBorderBrush");
            void SyncPanelToggle()
            {
                bool shown = roomMembersPanel.Visibility == Visibility.Visible;
                membersToggle.SetResourceReference(Control.BackgroundProperty,
                    shown ? "LeftItemSelectedBrush" : "FileCardBackgroundBrush");
                membersToggle.ToolTip = shown ? "Odadakileri gizle" : "Odadakileri göster";
                System.Windows.Automation.AutomationProperties.SetName(membersToggle, (string)membersToggle.ToolTip);
            }
            membersToggle.Click += (_, _) =>
            {
                roomMembersPanel.Visibility = roomMembersPanel.Visibility == Visibility.Visible
                    ? Visibility.Collapsed : Visibility.Visible;
                SyncPanelToggle();
            };
            roomMembersPanel.IsVisibleChanged += (_,_) => SyncPanelToggle();
            SyncPanelToggle();
            var headerDock = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(membersToggle, Dock.Right);
            headerDock.Children.Add(membersToggle);
            headerDock.Children.Add(headerStack);
            headerBorder.Child = headerDock;
        }
        else
        {
            headerStack.Children.Add(headerTitle);
            headerStack.Children.Add(headerSubtitle);
            headerBorder.Child = headerStack;
        }
        session.HeaderStack = headerStack;

        Grid.SetRow(messagesList, 1);
        Grid.SetColumn(messagesList, 0);
        Grid.SetRow(roomMembersPanel, 1);
        Grid.SetColumn(roomMembersPanel, 1);

        var footerBorder = new Border
        {
            Background = ChatTheme.PanelBg,
            BorderBrush = ChatTheme.Border,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(20, 12, 20, 14)
        };

        footerBorder.SetResourceReference(Border.BackgroundProperty, "ComposerFooterBrush");
        footerBorder.SetResourceReference(Border.BorderBrushProperty, "ComposerFooterBorderBrush");

        var footerGrid = new Grid();
        footerGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var pendingFilesPanel = CreatePendingFilesOverlay(session);
        // Yazma durumu giriş panelinin dışında, sohbet zemini üzerinde görünür.
        var typingPanel = new Border
        {
            Visibility = Visibility.Collapsed,
            Background = Brushes.Transparent,
            Margin = new Thickness(20, 0, 20, 0),
            Padding = new Thickness(4, 3, 4, 6),
            IsHitTestVisible = false
        };
        var typingDock = new DockPanel { LastChildFill = true };
        var typingDots = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0)
        };
        for (int i = 0; i < 3; i++)
        {
            var dot = new Ellipse
            {
                Width = 4,
                Height = 4,
                Margin = new Thickness(0, 0, i == 2 ? 0 : 3, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            dot.SetResourceReference(Shape.FillProperty, "LeftMutedBrush");
            typingDots.Children.Add(dot);
        }
        DockPanel.SetDock(typingDots, Dock.Left);
        var typingText = new TextBlock
        {
            FontSize = 12,
            FontWeight = FontWeights.Medium,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        typingText.SetResourceReference(TextBlock.ForegroundProperty, "LeftMutedBrush");
        typingDock.Children.Add(typingDots);
        typingDock.Children.Add(typingText);
        typingPanel.Child = typingDock;
        session.TypingPanel = typingPanel;
        session.TypingIndicatorText = typingText;
        session.TypingTimer = new DispatcherTimer { Interval = typingHideAfter };
        session.TypingTimer.Tick += (_, _) => HideTypingIndicator(session, session.TypingPeerId);

        // Mesaj giriş alanı: modern, geniş ve yuvarlatılmış; odaklanmada mavi kenarlık,
        // hover/pressed tepkileriyle.
        var composerBorder = new Border
        {
            Background = ChatTheme.InputBg,
            BorderBrush = ChatTheme.InputBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(16),
            Padding = new Thickness(10, 6, 10, 6),
            VerticalAlignment = VerticalAlignment.Center,
            SnapsToDevicePixels = true
        };

        // Dynamic resources also update hidden tabs and preserve the focus/hover state.
        composerBorder.ClearValue(Border.BorderBrushProperty);
        composerBorder.ClearValue(Border.BorderThicknessProperty);
        composerBorder.SetResourceReference(Border.BackgroundProperty, "ComposerBackgroundBrush");
        var composerStyle = new Style(typeof(Border));
        composerStyle.Setters.Add(new Setter(Border.BorderBrushProperty,
            new DynamicResourceExtension("ComposerBorderBrush")));
        composerStyle.Setters.Add(new Setter(Border.BorderThicknessProperty, new Thickness(1)));
        var composerHover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        composerHover.Setters.Add(new Setter(Border.BorderBrushProperty,
            new DynamicResourceExtension("ComposerHoverBorderBrush")));
        composerStyle.Triggers.Add(composerHover);
        var composerFocus = new Trigger { Property = UIElement.IsKeyboardFocusWithinProperty, Value = true };
        composerFocus.Setters.Add(new Setter(Border.BorderBrushProperty,
            new DynamicResourceExtension("AccentBrushRes")));
        composerFocus.Setters.Add(new Setter(Border.BorderThicknessProperty, new Thickness(1.5)));
        composerStyle.Triggers.Add(composerFocus);
        composerBorder.Style = composerStyle;
        var composerGrid = new Grid();
        composerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        composerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        composerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        Grid.SetColumn(fileButton, 0);
        Grid.SetColumn(emojiButton, 1);
        Grid.SetColumn(inputBox, 2);

        // Gerçek TextBox metnini değiştirme: ipucu gönderilmez, yazarken kaybolur.
        var inputPlaceholder = new TextBlock
        {
            Text = "Bir mesaj yaz...",
            FontSize = inputBox.FontSize,
            Margin = new Thickness(14, 0, 14, 0),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            IsHitTestVisible = false,
            Focusable = false
        };
        inputPlaceholder.SetResourceReference(TextBlock.ForegroundProperty, "LeftMutedBrush");
        var placeholderStyle = new Style(typeof(TextBlock));
        placeholderStyle.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Collapsed));
        var emptyInputTrigger = new DataTrigger
        {
            Binding = new Binding(nameof(TextBox.Text)) { Source = inputBox },
            Value = ""
        };
        emptyInputTrigger.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Visible));
        placeholderStyle.Triggers.Add(emptyInputTrigger);
        inputPlaceholder.Style = placeholderStyle;
        Grid.SetColumn(inputPlaceholder, 2);

        composerGrid.Children.Add(fileButton);
        composerGrid.Children.Add(emojiButton);
        inputBox.Loaded += AttachColorEmojiOverlay;
        composerGrid.Children.Add(inputBox);
        composerGrid.Children.Add(inputPlaceholder);
        composerBorder.Child = composerGrid;

        Grid.SetColumn(composerBorder, 0);
        Grid.SetRow(composerBorder, 0);
        Grid.SetColumn(sendButton, 1);
        Grid.SetRow(sendButton, 0);

        footerGrid.Children.Add(composerBorder);
        footerGrid.Children.Add(sendButton);
        footerBorder.Child = footerGrid;

        var bottomStack = new StackPanel
        {
            Visibility = Visibility.Visible,
            VerticalAlignment = VerticalAlignment.Bottom
        };
        bottomStack.Children.Add(typingPanel);
        bottomStack.Children.Add(BuildReplyComposer(session));
        bottomStack.Children.Add(transferBorder);
        bottomStack.Children.Add(footerBorder);
        Grid.SetRow(bottomStack, 2);
        Grid.SetColumnSpan(bottomStack, 2);

        var tabGrid = new Grid { AllowDrop = true, Background = Brushes.Transparent };
        tabGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        tabGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        tabGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        tabGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        tabGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        // İndirme progress overlay'i (chat alanının üstünde, tabGrid'in içinde, başlangıçta gizli)
        var progressOverlay = new Border
        {
            Tag = "file-download-overlay",
            Visibility = Visibility.Collapsed,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch
        };
        progressOverlay.SetResourceReference(Border.BackgroundProperty, "FileDownloadOverlayBrush");
        var progressStack = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(20)
        };
        var progressFileNameText = new TextBlock
        {
            Text = "",
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            Foreground = ChatTheme.Text,
            TextAlignment = TextAlignment.Center,
            MaxWidth = 320,
            MaxHeight = 84,
            TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(0, 0, 0, 10)
        };
        var progressBar = new ProgressBar
        {
            Width = 320,
            Height = 6,
            Minimum = 0,
            Maximum = 100,
            Value = 0,
            Background = ChatTheme.InputBg,
            Foreground = ChatTheme.Accent,
            BorderThickness = new Thickness(0),
            Margin = new Thickness(0, 0, 0, 10)
        };
        var progressPercentText = new TextBlock
        {
            Text = "%0",
            FontSize = 12,
            Foreground = ChatTheme.TextMuted,
            TextAlignment = TextAlignment.Center,
            Margin = new Thickness(0, 0, 0, 16)
        };
        var progressCancelBtn = new Button
        {
            Content = "İptal",
            Width = 100,
            Height = 32,
            Background = ChatTheme.CardBg,
            Foreground = ChatTheme.Text,
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand,
            HorizontalAlignment = HorizontalAlignment.Center,
            Style = ControlStyles.RoundedButtonStyle(6)
        };
        progressFileNameText.SetResourceReference(TextBlock.ForegroundProperty, "LeftTextBrush");
        progressBar.SetResourceReference(Control.BackgroundProperty, "FileCardIconBackgroundBrush");
        progressBar.SetResourceReference(Control.ForegroundProperty, "AccentBrushRes");
        progressPercentText.SetResourceReference(TextBlock.ForegroundProperty, "LeftMutedBrush");
        progressCancelBtn.SetResourceReference(Control.BackgroundProperty, "FileCardBackgroundBrush");
        progressCancelBtn.SetResourceReference(Control.ForegroundProperty, "LeftTextBrush");
        progressCancelBtn.SetResourceReference(Control.BorderBrushProperty, "FileCardBorderBrush");
        progressCancelBtn.BorderThickness = new Thickness(1);
        progressCancelBtn.Click += (_, _) =>
        {
            if (session.DownloadCancellation is { IsCancellationRequested: false } download)
            {
                session.DownloadCancelledByUser = true;
                download.Cancel();
            }
        };
        progressStack.Children.Add(progressFileNameText);
        progressStack.Children.Add(progressBar);
        progressStack.Children.Add(progressPercentText);
        progressStack.Children.Add(progressCancelBtn);
        progressOverlay.Child = progressStack;
        Grid.SetRow(progressOverlay, 0);
        Grid.SetRowSpan(progressOverlay, 3);
        Grid.SetColumn(progressOverlay, 0);
        Grid.SetColumnSpan(progressOverlay, 2);
        tabGrid.Children.Add(progressOverlay);

        session.ProgressOverlay = progressOverlay;
        session.ProgressFileNameText = progressFileNameText;
        session.ProgressBar = progressBar;
        session.ProgressPercentText = progressPercentText;

        // Floating cards occupy the chat row, not the footer's auto-height row.
        Grid.SetRow(pendingFilesPanel, 1);
        Grid.SetColumn(pendingFilesPanel, 0);
        Panel.SetZIndex(pendingFilesPanel, 5);
        tabGrid.Children.Add(pendingFilesPanel);

        // The drop target is visual-only; the tab itself continues to receive file drop events.
        var fileDropOverlay = CreateFileDropOverlay();
        Grid.SetRow(fileDropOverlay, 0);
        Grid.SetRowSpan(fileDropOverlay, 3);
        Grid.SetColumnSpan(fileDropOverlay, 2);
        Panel.SetZIndex(fileDropOverlay, 30);
        Panel.SetZIndex(progressOverlay, 20);
        tabGrid.Children.Add(fileDropOverlay);
        AttachFileDropHandlers(tabGrid, fileDropOverlay, files => QueuePendingFiles(session, files));
        tabGrid.Children.Add(headerBorder);
        AttachChatSearch(session, tabGrid, headerBorder);
        tabGrid.Children.Add(messagesList);
        tabGrid.Children.Add(roomMembersPanel);
        tabGrid.Children.Add(bottomStack);

        var roomModMenu = CreateDarkContextMenu();

        var muteMenuItem = DarkMenuItem("🔇  Sustur / Susturmayı Kaldır");
        var kickMenuItem = DarkMenuItem("👢  Odadan At", ChatTheme.Danger);
        var dmMemberItem = DarkMenuItem("💬  Özel mesaj gönder");
        var watchScreenMenuItem = DarkMenuItem("📺  Yayını İzle");

        roomModMenu.Opened += (_, _) =>
        {
            bool hasTarget = roomMembersList.SelectedItem is RoomMemberItem;
            muteMenuItem.IsEnabled = hasTarget && CanModerateRoom(session);
            kickMenuItem.IsEnabled = hasTarget && CanModerateRoom(session);
            if (!hasTarget) { roomModMenu.IsOpen = false; return; }
            bool other = roomMembersList.SelectedItem is RoomMemberItem member && member.UserId != myId;
            dmMemberItem.IsEnabled = other;
            muteMenuItem.IsEnabled &= other;
            kickMenuItem.IsEnabled &= other;

            if (hasTarget && roomMembersList.SelectedItem is RoomMemberItem targetMember)
            {
                bool canWatch = targetMember.IsSharingScreen;
                bool alreadyWatching = canWatch &&
                    string.Equals(session.WatchingPeerId, targetMember.UserId, StringComparison.OrdinalIgnoreCase);

                watchScreenMenuItem.Visibility = canWatch ? Visibility.Visible : Visibility.Collapsed;
                watchScreenMenuItem.IsEnabled = canWatch;
                watchScreenMenuItem.Header = new TextBlock
                {
                    Text = targetMember.UserId == myId
                            ? (alreadyWatching ? "Önizlemeyi kapat" : "Önizlemeyi aç")
                            : (alreadyWatching ? "İzlemeyi bırak" : "Yayını izle"),
                    Foreground = ChatTheme.Text,
                    FontSize = 13,
                    VerticalAlignment = VerticalAlignment.Center
                };
            }
            else
            {
                watchScreenMenuItem.Visibility = Visibility.Collapsed;
            }
        };

        watchScreenMenuItem.Click += (_, _) =>
        {
            if (roomMembersList.SelectedItem is not RoomMemberItem targetMember)
                return;

            if (string.Equals(session.WatchingPeerId, targetMember.UserId, StringComparison.OrdinalIgnoreCase))
                CloseScreenShareViewer(session);
            else
                OpenScreenShareViewer(session, targetMember.UserId, targetMember.UserName);
        };

        muteMenuItem.Click += async (_, _) =>
        {
            if (roomMembersList.SelectedItem is RoomMemberItem m)
                await ToggleMuteUserInRoomAsync(session, m);
        };

        kickMenuItem.Click += async (_, _) =>
        {
            if (roomMembersList.SelectedItem is RoomMemberItem m)
                await KickUserFromRoomAsync(session, m);
        };

        dmMemberItem.Click += (_, _) =>
        {
            if (roomMembersList.SelectedItem is RoomMemberItem m)
                OpenDirectMessage(m.UserId);
        };

        roomModMenu.Items.Add(dmMemberItem);
        roomModMenu.Items.Add(watchScreenMenuItem);
        roomModMenu.Items.Add(DarkSeparator());
        roomModMenu.Items.Add(muteMenuItem);
        roomModMenu.Items.Add(kickMenuItem);
        AddGrantActions(roomModMenu, () => (roomMembersList.SelectedItem as RoomMemberItem)?.UserId);
        roomMembersList.ContextMenu = roomModMenu;
        roomMembersList.MouseLeftButtonUp += (_,e) =>
        {
            if (e.OriginalSource is DependencyObject source &&
                ItemsControl.ContainerFromElement(roomMembersList,source) is ListBoxItem { Content: RoomMemberItem member } &&
                member.IsSharingScreen && member.UserId != myId && member.UserId != session.WatchingPeerId)
                OpenScreenShareViewer(session,member.UserId,member.UserName);
        };

        var modStack = new DockPanel { LastChildFill = true };
        var modHeader = new DockPanel { LastChildFill = true, Margin = new Thickness(2, 1, 2, 10) };
        var modCount = new TextBlock
        {
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        };
        modCount.SetBinding(TextBlock.TextProperty, new Binding("Items.Count") { Source = roomMembersList });
        modCount.SetResourceReference(TextBlock.ForegroundProperty, "LeftMutedBrush");
        DockPanel.SetDock(modCount, Dock.Right);
        var modTitle = new TextBlock
        {
            Text = "ODADAKİLER",
            FontSize = 11.5,
            FontWeight = FontWeights.Bold,
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "Üyeleri yönetmek için sağ tıkla"
        };
        modTitle.SetResourceReference(TextBlock.ForegroundProperty, "LeftMutedBrush");
        modHeader.Children.Add(modCount);
        modHeader.Children.Add(modTitle);
        DockPanel.SetDock(modHeader, Dock.Top);
        modStack.Children.Add(modHeader);
        var roomActions = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        var actionDivider = new Border { Height = 1 };
        actionDivider.SetResourceReference(Border.BackgroundProperty, "RoomPanelBorderBrush");
        roomActions.Children.Add(actionDivider);
        roomActions.Children.Add(shareScreenButton);
        roomActions.Children.Add(leaveRoomButton);
        roomActions.Children.Add(closeRoomButton);
        DockPanel.SetDock(roomActions, Dock.Bottom);
        modStack.Children.Add(roomActions);
        modStack.Children.Add(roomMembersList);
        roomMembersPanel.Child = modStack;

        closeRoomButton.Click += async (_, _) => await CloseRoomAsync(roomId);

        var headerPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(6, 3, 6, 3),
            VerticalAlignment = VerticalAlignment.Center
        };
        headerPanel.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 13,
            FontWeight = FontWeights.Medium,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(2, 0, 2, 0)
        });

        if (closable)
        {
            var closeBtn = new Button
            {
                Content = "✕",
                Margin = new Thickness(12, 0, 0, 0),
                Padding = new Thickness(5, 1, 5, 1),
                FontSize = 11,
                Background = Brushes.Transparent,
                Foreground = ChatTheme.TextMuted,
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand
            };
            closeBtn.Click += async (_, _) =>
            {
                session.DownloadCancelledByUser = true;
                session.DownloadCancellation?.Cancel();
                if (roomId != GeneralRoomId && string.IsNullOrWhiteSpace(targetPeerId))
                {
                    await LeaveRoomAsync(roomId);
                    return;
                }

                EndPrivateStream(session);
                sessions.Remove(sessionId);
                ChatTabs.Items.Remove(session.Tab);
                RefreshRoomsList();
                if (generalSession != null)
                    ChatTabs.SelectedItem = generalSession.Tab;
            };
            headerPanel.Children.Add(closeBtn);
        }

        var unreadBadge = new Border
        {
            Width = 20,
            Height = 20,
            CornerRadius = new CornerRadius(10),
            Background = AppTheme.AccentBrush,
            Child = new TextBlock
            {
                Text = "0",
                FontSize = 10,
                FontWeight = FontWeights.Bold,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            },
            Visibility = Visibility.Collapsed,
            Margin = new Thickness(6, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        unreadBadge.SetResourceReference(Border.BackgroundProperty, "AccentBrushRes");
        ((TextBlock)unreadBadge.Child).SetResourceReference(TextBlock.ForegroundProperty, "AccentForegroundBrush");
        session.UnreadBadge = unreadBadge;
        session.UnreadBadgeTextBlock = (TextBlock)unreadBadge.Child;
        headerPanel.Children.Add(unreadBadge);

        var tabItem = new TabItem
        {
            Header = headerPanel,
            Content = tabGrid,
            Margin = new Thickness(0, 0, 8, 0),
            Padding = new Thickness(12, 6, 12, 6)
        };

        session.Tab = tabItem;
        sessions[sessionId] = session;
        AttachScreenShareViewer(session, tabGrid, messagesList, bottomStack);
        ChatTabs.Items.Add(tabItem);
        if (select) ChatTabs.SelectedItem = tabItem;
        else if (!restoringHistory) RefreshRoomsList();

        return session;
    }

    private static Border CreatePendingFilesOverlay(ChatSession session)
    {
        var files = new WrapPanel { Orientation = Orientation.Horizontal };
        var scroll = new ScrollViewer
        {
            Content = files,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            CanContentScroll = false,
            Focusable = false,
            PanningMode = PanningMode.HorizontalOnly
        };
        var panel = new Border
        {
            Child = scroll,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(20, 0, 20, 7),
            MaxHeight = 78,
            Visibility = Visibility.Collapsed
        };
        session.PendingFilesPanel = panel;
        session.PendingFilesList = files;
        return panel;
    }

    private static void QueuePendingFiles(ChatSession session, IEnumerable<string> paths)
    {
        foreach (var path in paths)
            if (File.Exists(path) && !session.PendingFiles.Contains(path, StringComparer.OrdinalIgnoreCase))
                session.PendingFiles.Add(path);

        RefreshPendingFilesPanel(session);
    }

    private static void RefreshPendingFilesPanel(ChatSession session)
    {
        if (session.PendingFilesPanel == null || session.PendingFilesList == null)
            return;

        session.PendingFilesList.Children.Clear();
        foreach (var path in session.PendingFiles)
        {
            var card = CreatePendingFileCard(path, () =>
            {
                session.PendingFiles.Remove(path);
                if (session.PastedFiles.Remove(path))
                {
                    try { File.Delete(path); } catch { }
                }
                RefreshPendingFilesPanel(session);
            });
            session.PendingFilesList.Children.Add(card);
        }
        session.PendingFilesPanel.Visibility = session.PendingFiles.Count == 0
            ? Visibility.Collapsed : Visibility.Visible;
    }

    private const int ImagePreviewMaxSide = 512;
    private const int ImagePreviewMaxBytes = 48 * 1024;

    internal static bool IsPreviewImageFile(string? path) =>
        System.IO.Path.GetExtension(path)?.ToLowerInvariant() is
            ".jpg" or ".jpeg" or ".png" or ".gif" or ".bmp" or ".webp" or ".ico" or ".tif" or ".tiff";

    // Clipboard images become ordinary, persistent PNG attachments. The original
    // stays accessible for the sender and for subsequent authorized file requests.
    private bool TryQueueClipboardImage(ChatSession session)
    {
        string? created = null;
        bool recognized = false;
        try
        {
            if (Clipboard.ContainsFileDropList())
            {
                var paths = Clipboard.GetFileDropList().Cast<string>()
                    .Where(path => IsPreviewImageFile(path) && File.Exists(path)).ToArray();
                if (paths.Length > 0)
                {
                    QueuePendingFiles(session, paths);
                    return true;
                }
            }

            if (!Clipboard.ContainsImage()) return false;
            recognized = true;
            var image = Clipboard.GetImage();
            if (image == null) return false;
            if ((long)image.PixelWidth * image.PixelHeight > 64_000_000)
            {
                AddSystemMessage(session, "Görsel çok büyük. Dosya olarak ekleyebilirsin.");
                return true;
            }
            string folder = System.IO.Path.Combine(DataRoot, "PanoEkleri");
            Directory.CreateDirectory(folder);
            created = System.IO.Path.Combine(folder, $"Gorsel_{DateTime.Now:yyyyMMdd_HHmmss}_{Guid.NewGuid():N}.png");
            using (var stream = new FileStream(created, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(image));
                encoder.Save(stream);
            }
            session.PastedFiles.Add(created);
            QueuePendingFiles(session, new[] { created });
            return true;
        }
        catch (Exception)
        {
            if (created != null)
            {
                session.PastedFiles.Remove(created);
                session.PendingFiles.Remove(created);
                try { File.Delete(created); } catch { }
            }
            if (recognized) AddSystemMessage(session, "Panodaki görsel eklenemedi. Tekrar kopyalayıp dene.");
            return recognized;
        }
    }

    // Only a bounded preview is sent in the file offer; the file itself retains
    // its original resolution, format and the existing download protocol.
    private static BitmapSource? LoadBoundedImage(string path, int maxSide)
    {
        if (!IsPreviewImageFile(path)) return null;
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length == 0 || info.Length > 64L * 1024 * 1024) return null;
            int width, height;
            using (var metadata = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                var frame = BitmapDecoder.Create(metadata, BitmapCreateOptions.DelayCreation, BitmapCacheOption.OnDemand).Frames[0];
                width = frame.PixelWidth;
                height = frame.PixelHeight;
            }
            if (width <= 0 || height <= 0 || (long)width * height > 64_000_000) return null;
            using var source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            if (width >= height) bitmap.DecodePixelWidth = Math.Min(width, maxSide);
            else bitmap.DecodePixelHeight = Math.Min(height, maxSide);
            bitmap.StreamSource = source;
            bitmap.EndInit();
            if (bitmap.PixelWidth > maxSide || bitmap.PixelHeight > maxSide) return null;
            bitmap.Freeze();
            return bitmap;
        }
        catch { return null; }
    }

    private static byte[]? CreateImagePreviewBytes(string path)
    {
        var bitmap = LoadBoundedImage(path, ImagePreviewMaxSide);
        if (bitmap == null) return null;
        try
        {
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bitmap));
            using var buffer = new MemoryStream();
            png.Save(buffer);
            if (buffer.Length <= ImagePreviewMaxBytes) return buffer.ToArray();

            foreach (int quality in new[] { 75, 50, 30, 15 })
            {
                buffer.SetLength(0);
                buffer.Position = 0;
                var jpeg = new JpegBitmapEncoder { QualityLevel = quality };
                jpeg.Frames.Add(BitmapFrame.Create(bitmap));
                jpeg.Save(buffer);
                if (buffer.Length <= ImagePreviewMaxBytes) return buffer.ToArray();
            }
            // Exceptionally detailed images may need a smaller preview.
            var smaller = new TransformedBitmap(bitmap, new ScaleTransform(0.5, 0.5));
            buffer.SetLength(0);
            buffer.Position = 0;
            var fallback = new JpegBitmapEncoder { QualityLevel = 50 };
            fallback.Frames.Add(BitmapFrame.Create(smaller));
            fallback.Save(buffer);
            if (buffer.Length <= ImagePreviewMaxBytes) return buffer.ToArray();
        }
        catch { /* Files without a readable preview retain the ordinary file card. */ }
        return null;
    }

    private static bool IsValidImagePreview(byte[]? bytes)
    {
        if (bytes is not { Length: > 8 } || bytes.Length > ImagePreviewMaxBytes) return false;
        // Bound dimensions before creating a decoded surface. Accept only the
        // two formats produced above, never arbitrary incoming image content.
        try
        {
            using var metadata = new MemoryStream(bytes, writable: false);
            var decoder = BitmapDecoder.Create(metadata, BitmapCreateOptions.DelayCreation, BitmapCacheOption.OnDemand);
            if (decoder is not PngBitmapDecoder && decoder is not JpegBitmapDecoder) return false;
            var frame = decoder.Frames[0];
            return frame.PixelWidth > 0 && frame.PixelHeight > 0 &&
                frame.PixelWidth <= ImagePreviewMaxSide && frame.PixelHeight <= ImagePreviewMaxSide;
        }
        catch { return false; }
    }

    internal static BitmapSource? DecodeImagePreview(byte[]? bytes)
    {
        if (!IsValidImagePreview(bytes)) return null;
        try
        {
            using var stream = new MemoryStream(bytes!, writable: false);
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.StreamSource = stream;
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch { return null; }
    }

    private static byte[]? ValidateImagePreview(string? fileName, byte[]? preview) =>
        IsPreviewImageFile(fileName) && IsValidImagePreview(preview) ? preview : null;

    private void UpdateFileImagePreview(ChatSession session, ChatMessage message, byte[]? bytes)
    {
        if (message.ImagePreviewBytes != null || ValidateImagePreview(message.FileName, bytes) == null) return;
        message.ImagePreviewBytes = bytes;
        lock (historyLock)
        {
            var entry = historyEntries.FirstOrDefault(h => h.SessionId == session.SessionId &&
                h.MessageId == message.MessageId && h.IsFileCard);
            if (entry == null) return;
            entry.ImagePreviewBytes = bytes;
            TrimImagePreviewHistory();
            ScheduleHistorySave();
        }
    }

    private static Border CreatePendingFileCard(string path, Action remove)
    {
        string fileName = System.IO.Path.GetFileName(path);
        string extension = System.IO.Path.GetExtension(path).ToLowerInvariant();
        bool imageFile = IsPreviewImageFile(path) || extension == ".svg";
        bool archive = extension is ".zip" or ".rar" or ".7z" or ".tar" or ".gz";
        string size = "Dosya";
        BitmapSource? thumbnail = null;
        try
        {
            var info = new FileInfo(path);
            if (info.Exists)
            {
                size = info.Length < 1024 ? $"{info.Length} bayt" : FormatBytes(info.Length);
                // Decode a small on-load thumbnail; leave the original file unlocked.
                if (imageFile && extension != ".svg")
                    thumbnail = LoadBoundedImage(path, 80);
            }
            else size = "Dosya bulunamadı";
        }
        catch { /* Unsupported image formats retain a vector icon. */ }

        var card = new Border
        {
            Width = 218,
            Height = 58,
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(8, 6, 6, 6),
            Margin = new Thickness(0, 0, 8, 3),
            ToolTip = fileName,
            SnapsToDevicePixels = true
        };
        card.SetResourceReference(Border.BackgroundProperty, "FileCardBackgroundBrush");
        card.SetResourceReference(Border.BorderBrushProperty, "FileCardBorderBrush");

        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var tile = new Border
        {
            Width = 40,
            Height = 40,
            CornerRadius = new CornerRadius(7),
            Margin = new Thickness(0, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        tile.SetResourceReference(Border.BackgroundProperty, "FileCardIconBackgroundBrush");
        if (thumbnail != null)
        {
            tile.Background = new ImageBrush(thumbnail) { Stretch = Stretch.UniformToFill };
        }
        else
        {
            string geometry = archive
                ? "M4,2 L20,2 L20,22 L4,22 Z M11,2 L11,5 M13,5 L13,8 M11,8 L11,11 M13,11 L13,14 M10,15 L14,15 L14,19 L10,19 Z"
                : imageFile
                    ? "M3,3 L21,3 L21,21 L3,21 Z M3,17 L9,11 L13,15 L17,10 L21,14 M8,7 A1.5,1.5 0 1 0 8,10 A1.5,1.5 0 1 0 8,7"
                    : "M5,2 L14,2 L19,7 L19,22 L5,22 Z M14,2 L14,7 L19,7 M8,12 L16,12 M8,16 L16,16";
            tile.Child = RoomIcon(geometry, 23, "LeftTextBrush");
        }

        var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var name = new TextBlock
        {
            Text = fileName,
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        name.SetResourceReference(TextBlock.ForegroundProperty, "LeftTextBrush");
        var detail = new TextBlock
        {
            Text = (extension.Length > 1 ? extension[1..].ToUpperInvariant() + " · " : "") + size,
            FontSize = 10.5,
            Margin = new Thickness(0, 3, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        detail.SetResourceReference(TextBlock.ForegroundProperty, "LeftMutedBrush");
        labels.Children.Add(name);
        labels.Children.Add(detail);

        var removeBtn = new Button
        {
            Content = RoomIcon("M4,4 L12,12 M12,4 L4,12", 10, "LeftTextBrush"),
            Width = 24,
            Height = 24,
            Padding = new Thickness(0),
            Margin = new Thickness(5, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Top,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Style = ControlStyles.RoundedButtonStyle(6),
            Cursor = Cursors.Hand,
            ToolTip = "Eki kaldır"
        };
        System.Windows.Automation.AutomationProperties.SetName(removeBtn, "Eki kaldır: " + fileName);
        removeBtn.Click += (_, e) => { e.Handled = true; remove(); };
        Grid.SetColumn(labels, 1);
        Grid.SetColumn(removeBtn, 2);
        row.Children.Add(tile);
        row.Children.Add(labels);
        row.Children.Add(removeBtn);
        card.Child = row;
        if (thumbnail != null)
        {
            card.Tag = (path, thumbnail);
            card.Cursor = Cursors.Hand;
            card.ToolTip = fileName + " • Görseli büyüt";
            card.MouseLeftButtonUp += (_, e) =>
            {
                if (removeBtn.IsMouseOver) return;
                e.Handled = true;
                ShowImageLightbox(card, thumbnail, path, fileName);
            };
        }
        return card;
    }

    private static void OpenChatImagePreview(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Image { Source: { } source, DataContext: ChatMessage message } image) return;
        e.Handled = true;
        string? path = message.IsMine ? message.LocalFilePath : message.DownloadedPath;
        ShowImageLightbox(image, source, path, message.FileName ?? "Görsel");
    }

    private static void ShowImageLightbox(FrameworkElement anchor, ImageSource fallback, string? localPath, string fileName)
    {
        var owner = Window.GetWindow(anchor);
        if (owner == null || !owner.IsLoaded) return;

        // Leave a safe margin inside the current monitor's working area, even
        // when the parent is maximized (its resize border extends off-screen).
        var dpi = VisualTreeHelper.GetDpi(owner);
        double availableWidth = SystemParameters.WorkArea.Width;
        double availableHeight = SystemParameters.WorkArea.Height;
        var placement = WindowStartupLocation.CenterOwner;
        try
        {
            var screen = System.Windows.Forms.Screen.FromHandle(new System.Windows.Interop.WindowInteropHelper(owner).Handle);
            var work = screen.WorkingArea;
            availableWidth = work.Width / dpi.DpiScaleX;
            availableHeight = work.Height / dpi.DpiScaleY;
            var origin = owner.PointToScreen(new Point(0, 0));
            if (owner.WindowState == WindowState.Maximized ||
                origin.X < work.Left - 16 || origin.Y < work.Top - 16 ||
                origin.X + owner.ActualWidth * dpi.DpiScaleX > work.Right + 16 ||
                origin.Y + owner.ActualHeight * dpi.DpiScaleY > work.Bottom + 16)
                placement = WindowStartupLocation.CenterScreen;
        }
        catch { placement = WindowStartupLocation.CenterScreen; }

        var viewer = new Window
        {
            Owner = owner,
            Title = fileName,
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            ShowInTaskbar = false,
            WindowStartupLocation = placement,
            Width = Math.Max(1, Math.Min(owner.ActualWidth, availableWidth) - 40),
            Height = Math.Max(1, Math.Min(owner.ActualHeight, availableHeight) - 40)
        };
        // Owned windows do not inherit the owner's Window.Resources. Install
        // the active palette locally so the backdrop, text and close button
        // cannot disappear on a real MainWindow.
        ApplyThemeResources(viewer.Resources);
        var root = new Grid { ClipToBounds = true };
        root.Background = OverlayTint(true);
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(68) });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(64) });
        viewer.Content = new Border
        {
            Child = root, BorderThickness = new Thickness(1),
            BorderBrush = ChatTheme.BorderStrong
        };

        Button ActionButton(string label, string geometry, string tip, bool accent = false)
        {
            string ink = accent ? "AccentForegroundBrush" : "LeftTextBrush";
            var b = new Button
            {
                Content = label.Length > 0 ? BuildRoomActionContent(label, geometry, ink) : RoomIcon(geometry, 16, ink),
                Height = 36, MinWidth = 36, Padding = new Thickness(label.Length > 0 ? 14 : 0, 0, label.Length > 0 ? 14 : 0, 0),
                Style = ControlStyles.RoundedButtonStyle(9), Cursor = Cursors.Hand,
                BorderThickness = new Thickness(0), ToolTip = tip, VerticalAlignment = VerticalAlignment.Center
            };
            b.SetResourceReference(Control.BackgroundProperty, accent ? "AccentBrushRes" : "FileCardBackgroundBrush");
            b.SetResourceReference(Control.ForegroundProperty, ink);
            System.Windows.Automation.AutomationProperties.SetName(b, tip);
            return b;
        }

        var header = new DockPanel { Margin = new Thickness(20, 0, 18, 0) };
        var bar = new Border { Child = header, BorderThickness = new Thickness(0, 0, 0, 1) };
        bar.SetResourceReference(Border.BackgroundProperty, "RoomHeaderBackgroundBrush");
        bar.SetResourceReference(Border.BorderBrushProperty, "SurfaceBorderBrush");
        root.Children.Add(bar);
        var close = ActionButton("Kapat", "M3,3 L17,17 M17,3 L3,17", "Kapat (Esc)", true);
        close.Click += (_, _) => viewer.Close();
        DockPanel.SetDock(close, Dock.Right);
        header.Children.Add(close);
        var main = owner as MainWindow;
        var current = anchor is Image ? anchor.DataContext as ChatMessage : null;
        var session = current == null ? null : main?.sessions.Values.FirstOrDefault(s => s.Messages.Contains(current));
        var slides = new List<(string Name, string? Path, ImageSource? Thumb, ChatMessage? Message)>();
        int index = 0;
        if (current != null && session != null)
        {
            var batch = session.DisplayMessages.FirstOrDefault(m => m.BatchParts.Contains(current));
            if (batch != null)
                foreach (var m in batch.BatchParts.Where(m => m.ImagePreviewBytes != null))
                {
                    if (m == current) index = slides.Count;
                    slides.Add((m.FileName ?? "Görsel", m.IsMine ? m.LocalFilePath : m.DownloadedPath, null, m));
                }
        }
        else if (anchor is Border && anchor.Parent is WrapPanel pending)
        {
            foreach (var card in pending.Children.OfType<Border>())
                if (card.Tag is ValueTuple<string, BitmapSource> data)
                {
                    if (card == anchor) index = slides.Count;
                    slides.Add((System.IO.Path.GetFileName(data.Item1), data.Item1, data.Item2, null));
                }
        }
        if (slides.Count == 0) slides.Add((fileName, localPath, fallback, current));
        var download = ActionButton("İndir", "M10,2 L10,14 M5,9 L10,14 L15,9 M2,14 L2,18 L18,18 L18,14", "Orijinal görseli indir");
        download.Margin = new Thickness(0, 0, 10, 0);
        download.Visibility = Visibility.Collapsed;
        download.Click += async (_, _) =>
        {
            var slide = slides[index];
            if (File.Exists(slide.Path))
            {
                await SaveOriginalImageAsync(viewer, slide.Path!, slide.Name);
                return;
            }
            if (main == null || session == null || current == null) return;
            var target = current;
            viewer.Close();
            await main.DownloadChatImageAsync(session, target);
        };
        DockPanel.SetDock(download, Dock.Right);
        header.Children.Add(download);
        var copyPicture = ActionButton("", "M7,7 H19 V19 H7 Z M3,14 H1 V1 H14 V3", "Görüntüyü kopyala (Ctrl+C)");
        copyPicture.Margin = new Thickness(0, 0, 10, 0);
        DockPanel.SetDock(copyPicture, Dock.Right);
        header.Children.Add(copyPicture);
        var mark = RoomIcon("M2,2 H20 V20 H2 Z M2,16 L8,10 L12,14 L16,10 L20,14 M13,6 A1.5,1.5 0 1 0 16,6 A1.5,1.5 0 1 0 13,6", 22, "AccentTextBrush");
        mark.Margin = new Thickness(0, 0, 13, 0);
        header.Children.Add(mark);
        var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
        var title = new TextBlock { Text = fileName, ToolTip = fileName, FontSize = 14, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        title.SetResourceReference(TextBlock.ForegroundProperty, "LeftTextBrush");
        var hint = new TextBlock { Text = "", FontSize = 12, Margin = new Thickness(0, 3, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "LeftMutedBrush");
        labels.Children.Add(title);
        labels.Children.Add(hint);
        header.Children.Add(labels);

        var area = new Grid { Background = Brushes.Transparent, ClipToBounds = true, Margin = new Thickness(16, 14, 16, 0) };
        Grid.SetRow(area, 1);
        root.Children.Add(area);
        var transform = new MatrixTransform();
        var picture = new Image
        {
            Source = fallback, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center, RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = transform, Cursor = Cursors.Hand
        };
        RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
        area.Children.Add(picture);

        var tools = new StackPanel { Orientation = Orientation.Horizontal };
        var toolbar = new Border
        {
            Child = tools, CornerRadius = new CornerRadius(14), Padding = new Thickness(5),
            BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        toolbar.SetResourceReference(Border.BackgroundProperty, "FileCardBackgroundBrush");
        toolbar.SetResourceReference(Border.BorderBrushProperty, "FileCardBorderBrush");
        Grid.SetRow(toolbar, 2);
        root.Children.Add(toolbar);
        var minus = ActionButton("", "M2,10 H18 M10,2 V2 M10,18 V18", "Uzaklaştır (-)");
        var plus = ActionButton("", "M2,10 H18 M10,2 V18", "Yakınlaştır (+)");
        var fit = ActionButton("Sığdır", "M2,8 V2 H8 M12,2 H18 V8 M18,12 V18 H12 M8,18 H2 V12", "Pencereye sığdır (0)");
        var ratio = new TextBlock { Width = 62, FontSize = 13, FontWeight = FontWeights.SemiBold,
            TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, ToolTip = "Pencereye sığan boyuta göre büyütme" };
        ratio.SetResourceReference(TextBlock.ForegroundProperty, "LeftTextBrush");
        var divider = new Border { Width = 1, Height = 20, Margin = new Thickness(6, 0, 0, 0) };
        divider.SetResourceReference(Border.BackgroundProperty, "FileCardBorderBrush");
        tools.Children.Add(minus);
        tools.Children.Add(ratio);
        tools.Children.Add(plus);
        tools.Children.Add(divider);
        tools.Children.Add(fit);

        double zoom = 1;
        Vector offset = default;
        Point? drag = null;
        void Draw()
        {
            double limitX = Math.Max(0, (picture.Width * zoom - area.ActualWidth) / 2);
            double limitY = Math.Max(0, (picture.Height * zoom - area.ActualHeight) / 2);
            offset.X = Math.Clamp(offset.X, -limitX, limitX);
            offset.Y = Math.Clamp(offset.Y, -limitY, limitY);
            transform.Matrix = new Matrix(zoom, 0, 0, zoom, offset.X, offset.Y);
            picture.Cursor = zoom > 1 ? Cursors.SizeAll : Cursors.Hand;
            ratio.Text = $"%{zoom * 100:0}";
            minus.IsEnabled = zoom > 1;
            plus.IsEnabled = zoom < 8;
        }
        void ResizeImage()
        {
            if (picture.Source is not { Width: > 0, Height: > 0 } src || area.ActualWidth <= 0 || area.ActualHeight <= 0) return;
            double scale = Math.Min(area.ActualWidth / src.Width, area.ActualHeight / src.Height);
            picture.Width = src.Width * scale;
            picture.Height = src.Height * scale;
            Draw();
        }
        void ZoomTo(double target, Point? at = null)
        {
            double next = Math.Clamp(target, 1, 8);
            Vector focus = at.HasValue ? at.Value - new Point(area.ActualWidth / 2, area.ActualHeight / 2) : default;
            offset = focus + (offset - focus) * (next / zoom);
            zoom = next;
            Draw();
        }
        minus.Click += (_, _) => ZoomTo(zoom / 1.25);
        plus.Click += (_, _) => ZoomTo(zoom * 1.25);
        fit.Click += (_, _) => ZoomTo(1);
        area.SizeChanged += (_, _) => ResizeImage();
        area.PreviewMouseWheel += (_, e) =>
        {
            ZoomTo(zoom * Math.Pow(1.25, e.Delta / 120.0), e.GetPosition(area));
            e.Handled = true;
        };
        picture.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            if (e.ClickCount == 2) ZoomTo(zoom > 1 ? 1 : 2, e.GetPosition(area));
            else if (zoom > 1 && picture.CaptureMouse()) drag = e.GetPosition(area);
        };
        picture.MouseMove += (_, e) =>
        {
            if (drag is not Point previous || !picture.IsMouseCaptured) return;
            var point = e.GetPosition(area);
            offset += point - previous;
            drag = point;
            Draw();
        };
        picture.LostMouseCapture += (_, _) => drag = null;
        picture.MouseLeftButtonUp += (_, e) =>
        {
            if (picture.IsMouseCaptured) picture.ReleaseMouseCapture();
            e.Handled = true;
        };
        root.MouseLeftButtonUp += (_, e) =>
        {
            if (e.OriginalSource == area || e.OriginalSource == root) viewer.Close();
        };
        var previous = ActionButton("", "M14,2 L6,10 L14,18", "Önceki görsel (←)");
        var nextSlide = ActionButton("", "M6,2 L14,10 L6,18", "Sonraki görsel (→)");
        var position = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(9, 0, 9, 0) };
        position.SetResourceReference(TextBlock.ForegroundProperty, "LeftTextBrush");
        if (slides.Count > 1)
        {
            tools.Children.Add(previous);
            tools.Children.Add(position);
            tools.Children.Add(nextSlide);
        }
        int generation = 0;
        bool previewOnly = true;
        async Task SelectSlide(int target)
        {
            if (target < 0 || target >= slides.Count) return;
            var slide = slides[target];
            var source = slide.Thumb ?? slide.Message?.ImagePreview;
            if (source == null) return;
            int request = ++generation;
            index = target;
            current = slide.Message;
            previous.IsEnabled = index > 0;
            nextSlide.IsEnabled = index + 1 < slides.Count;
            position.Text = $"{index + 1} / {slides.Count}";
            title.Text = viewer.Title = slide.Name;
            title.ToolTip = slide.Name;
            if (picture.IsMouseCaptured) picture.ReleaseMouseCapture();
            zoom = 1;
            offset = default;
            picture.Source = source;
            ResizeImage();
            previewOnly = true;
            bool available = !string.IsNullOrEmpty(slide.Path) && File.Exists(slide.Path);
            download.Visibility = available || (current is { IsMine: false } && session != null)
                ? Visibility.Visible : Visibility.Collapsed;
            hint.Text = available ? "Görsel yükleniyor…" : "Önizleme";
            copyPicture.IsEnabled = !available;
            if (!available) return;
            await Task.Delay(80);
            if (request != generation || !viewer.IsVisible) return;
            var original = await Task.Run(() => LoadBoundedImage(slide.Path!, 4096));
            if (!viewer.IsVisible || request != generation) return;
            copyPicture.IsEnabled = true;
            previewOnly = original == null;
            if (original != null)
            {
                picture.Source = original;
                ResizeImage();
            }
            hint.Text = previewOnly ? "Önizleme" : current?.FileSizeText ?? "Yerel dosya";
        }
        void CopyPicture()
        {
            if (!copyPicture.IsEnabled || picture.Source is not BitmapSource bitmap) return;
            try
            {
                Clipboard.SetImage(bitmap);
                hint.Text = previewOnly ? "Önizleme kopyalandı" : "Görüntü kopyalandı";
            }
            catch { hint.Text = "Panoya erişilemedi. Tekrar dene."; }
        }
        copyPicture.Click += (_, _) => CopyPicture();
        previous.Click += async (_, _) => await SelectSlide(index - 1);
        nextSlide.Click += async (_, _) => await SelectSlide(index + 1);
        viewer.PreviewKeyDown += (_, e) =>
        {
            switch (e.Key)
            {
                case Key.Escape: viewer.Close(); break;
                case Key.Left when slides.Count > 1: _ = SelectSlide(index - 1); break;
                case Key.Right when slides.Count > 1: _ = SelectSlide(index + 1); break;
                case Key.C when Keyboard.Modifiers == ModifierKeys.Control: CopyPicture(); break;
                case Key.Add: case Key.OemPlus: ZoomTo(zoom * 1.25); break;
                case Key.Subtract: case Key.OemMinus: ZoomTo(zoom / 1.25); break;
                case Key.D0: case Key.NumPad0: ZoomTo(1); break;
                default: return;
            }
            e.Handled = true;
        };
        viewer.Loaded += async (_, _) =>
        {
            close.Focus();
            await SelectSlide(index);
        };
        ShowOverBlurredContent(viewer, owner.Content as UIElement);
    }

    private static Grid CreateFileDropOverlay()
    {
        var overlay = new Grid { Visibility = Visibility.Collapsed, IsHitTestVisible = false };
        var veil = new Border();
        veil.SetResourceReference(Border.BackgroundProperty, "FileDropVeilBrush");
        overlay.Children.Add(veil);

        var outline = new Rectangle
        {
            Margin = new Thickness(15),
            RadiusX = 16,
            RadiusY = 16,
            StrokeThickness = 1.5,
            StrokeDashArray = new DoubleCollection { 5, 4 },
            SnapsToDevicePixels = true
        };
        outline.SetResourceReference(Shape.StrokeProperty, "FileDropOutlineBrush");
        overlay.Children.Add(outline);

        var prompt = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MaxWidth = 370,
            Margin = new Thickness(28)
        };
        var symbol = new Border
        {
            Width = 54,
            Height = 54,
            CornerRadius = new CornerRadius(16),
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 15),
            BorderThickness = new Thickness(1)
        };
        symbol.SetResourceReference(Border.BackgroundProperty, "FileDropIconBrush");
        symbol.SetResourceReference(Border.BorderBrushProperty, "FileDropOutlineBrush");
        symbol.Child = RoomIcon("M12,17 L12,3 M6,9 L12,3 L18,9 M4,14 L4,21 L20,21 L20,14", 26, "FileDropOutlineBrush");

        var title = new TextBlock
        {
            Text = "Dosyaları buraya bırak",
            FontSize = 21,
            FontWeight = FontWeights.SemiBold,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap
        };
        title.SetResourceReference(TextBlock.ForegroundProperty, "LeftTextBrush");
        var hint = new TextBlock
        {
            Text = "Görsel, belge, ZIP veya diğer dosyalar · En fazla 5 GB / dosya",
            FontSize = 12,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 7, 0, 0)
        };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "LeftMutedBrush");
        prompt.Children.Add(symbol);
        prompt.Children.Add(title);
        prompt.Children.Add(hint);
        overlay.Children.Add(prompt);
        return overlay;
    }

    private static void AttachFileDropHandlers(Grid target, Grid overlay, Action<string[]> onDrop)
    {
        int dragVersion = 0;
        bool IsFileDrop(DragEventArgs e) => e.Data.GetDataPresent(DataFormats.FileDrop);
        void Reset()
        {
            dragVersion++;
            overlay.Visibility = Visibility.Collapsed;
        }
        void Show(DragEventArgs e)
        {
            if (!IsFileDrop(e))
                return;
            dragVersion++;
            bool canCopy = (e.AllowedEffects & DragDropEffects.Copy) != 0;
            e.Effects = canCopy ? DragDropEffects.Copy : DragDropEffects.None;
            overlay.Visibility = canCopy ? Visibility.Visible : Visibility.Collapsed;
            e.Handled = true;
        }
        target.PreviewDragEnter += (_, e) => Show(e);
        target.PreviewDragOver += (_, e) => Show(e);
        target.PreviewDragLeave += (_, e) =>
        {
            if (overlay.Visibility != Visibility.Visible)
                return;
            // Child-to-child drag transitions also raise leave; defer reset until
            // input events have been processed, and keep the overlay if drag-over resumes.
            int version = ++dragVersion;
            target.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                if (dragVersion == version)
                    Reset();
            }));
        };
        target.PreviewDrop += (_, e) =>
        {
            Reset();
            if (!IsFileDrop(e))
                return;
            e.Handled = true;
            bool canCopy = (e.AllowedEffects & DragDropEffects.Copy) != 0;
            e.Effects = canCopy ? DragDropEffects.Copy : DragDropEffects.None;
            if (canCopy && e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
                onDrop(files);
        };
        target.IsVisibleChanged += (_, _) => { if (!target.IsVisible) Reset(); };
        target.Unloaded += (_, _) => Reset();
    }
    private void AddFileCardMessage(ChatSession? session, string fileName, long fileSize, string senderId, string senderName, string messageId,
        bool isMine = false, bool saveToHistory = true, string? customTime = null,
        string? localFilePath = null, bool allowOwnerRefresh = false,
        string? sendBatchId = null, int sendBatchIndex = 1, string? batchSenderId = null, ReplyReference? reply = null, IReadOnlyList<MessageReaction>? reactions = null, byte[]? imagePreviewBytes = null, DateTime? sentAt = null)
    {
        if (session == null)
            return;

        sendBatchId = Guid.TryParseExact(sendBatchId, "N", out var batchGuid)
            ? batchGuid.ToString("N") : null;
        sendBatchIndex = Math.Max(1, sendBatchIndex);
        var existing = session.Messages.FirstOrDefault(m => m.MessageId == messageId);
        if (existing != null)
        {
            // A restarted owner may re-offer the same locally saved file with a
            // new presence ID. Never replace our own file or a still-online owner.
            if (allowOwnerRefresh && !existing.IsMine && existing.IsFileCard &&
                existing.FileSenderId != senderId && existing.FileSize == fileSize &&
                string.Equals(existing.FileName, fileName, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(existing.Name, senderName, StringComparison.OrdinalIgnoreCase) &&
                (string.IsNullOrWhiteSpace(existing.FileSenderId) ||
                 !peers.TryGetValue(existing.FileSenderId, out var previousOwner) ||
                 DateTime.Now - previousOwner.LastSeen > TimeSpan.FromSeconds(12)))
            {
                string previousSender = existing.SenderId;
                existing.FileSenderId = senderId;
                existing.SenderId = senderId;
                // A re-offered member of an established batch proves the old
                // owner has a new presence ID; retain the group's visual identity.
                if (existing.SendBatchId != null && existing.SendBatchId == sendBatchId)
                    foreach (var part in session.Messages.Where(m => !m.IsMine && m.SendBatchId == sendBatchId && m.SenderId == previousSender))
                        part.SenderId = senderId;
                lock (historyLock)
                {
                    var entry = historyEntries.FirstOrDefault(h => h.MessageId == messageId &&
                        h.SessionId == session.SessionId && !h.IsMine && h.IsFileCard);
                    if (entry != null)
                    {
                        entry.FileSenderId = senderId;
                        entry.SenderId = senderId;
                        if (existing.SendBatchId != null && existing.SendBatchId == sendBatchId)
                            foreach (var part in historyEntries.Where(h => !h.IsMine && h.SessionId == session.SessionId &&
                                h.SendBatchId == sendBatchId && h.SenderId == previousSender))
                                part.SenderId = senderId;
                        ScheduleHistorySave();
                    }
                }
                RecomputeMessageGroups(session);
            }
            if (existing.IsFileCard && existing.FileSenderId == senderId && existing.FileSize == fileSize &&
                string.Equals(existing.FileName, fileName, StringComparison.OrdinalIgnoreCase))
                UpdateFileImagePreview(session, existing, imagePreviewBytes);
            if (reactions != null)
            {
                foreach (var reaction in reactions.Take(2048))
                    if (reaction != null) ReceiveReaction(session, messageId, reaction, persist: false);
                PersistReactionState(session, existing);
            }
            return;
        }

        bool isDownloaded = false;
        string? downloadedPath = null;

        var msg = new ChatMessage
        {
            MessageId = messageId,
            SenderId = string.IsNullOrWhiteSpace(batchSenderId) ? senderId : batchSenderId,
            SendBatchId = sendBatchId,
            SendBatchIndex = sendBatchIndex,
            Reply = NormalizeReply(reply),
            IsMine = isMine,
            IsSystem = false,
            Name = senderName,
            Text = "",
            Time = customTime ?? DateTime.Now.ToString("HH:mm"),
            SentAt = sentAt ?? (customTime == null ? DateTime.Now : null),
            BubbleAlignment = isMine ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            BubbleBrush = ChatTheme.CardBg,
            TextBrush = ChatTheme.Text,
            NameBrush = GetUserDisplayBrush(senderId, isMine, isSystem: false),
            BorderBrush = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            BadgeVisibility = Visibility.Collapsed,
            IsFileCard = true,
            FileName = fileName,
            FileSize = fileSize,
            FileSenderId = senderId,
            LocalFilePath = isMine ? localFilePath : null,
            IsDownloaded = isDownloaded,
            DownloadedPath = downloadedPath,
            ImagePreviewBytes = ValidateImagePreview(fileName, imagePreviewBytes)
        };

        InitializeReactions(session, msg, reactions);
        session.Messages.Add(msg);
        if (allowOwnerRefresh) RecordIncoming(session, msg);
        session.OnChatAppend?.Invoke(msg, allowOwnerRefresh || (isMine && saveToHistory));

        // Dosya kartını geçmişe kalıcı yaz: yeniden başlatma/yeniden yükleme sonrasında
        // boş (IsFileCard = false) balona dönmesin.
        if (saveToHistory)
            SaveHistoryEntry(session, messageId, senderName, "", msg.Time, isMine, false, false,
                null, isFileCard: true, fileName: fileName, fileSize: fileSize, fileSenderId: senderId, localFilePath: localFilePath, senderId: msg.SenderId, sendBatchId: sendBatchId, sendBatchIndex: sendBatchIndex, reply: msg.Reply, reactions: msg.Reactions, imagePreviewBytes: msg.ImagePreviewBytes, sentAt: msg.SentAt);
    }

    private void OpenOwnSharedFile(ChatSession session, ChatMessage message)
    {
        if (string.IsNullOrWhiteSpace(message.LocalFilePath))
        {
            AddSystemMessage(session, "Bu eski dosya kaydında yerel dosya konumu bulunmuyor. Dosyayı yeniden seçebilirsin.");
            return;
        }
        if (!File.Exists(message.LocalFilePath))
        {
            AddSystemMessage(session, "Dosya taşınmış veya silinmiş. Orijinal konumunda bulunamadı.");
            return;
        }

        try
        {
            // Do not run executable attachments from the chat card. Open their
            // local folder instead so the user can inspect them deliberately.
            string ext = System.IO.Path.GetExtension(message.LocalFilePath).ToLowerInvariant();
            bool executable = ext is ".exe" or ".com" or ".msi" or ".bat" or ".cmd" or ".ps1" or ".vbs" or ".js" or ".scr" or ".lnk" or ".url" or ".reg" or ".hta";
            string target = executable ? System.IO.Path.GetDirectoryName(message.LocalFilePath)! : message.LocalFilePath;
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(target) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AddSystemMessage(session, $"Dosya açılamadı: {ex.Message}");
        }
    }

    private async Task DownloadChatImageAsync(ChatSession session, ChatMessage message)
    {
        string? path = message.IsMine ? message.LocalFilePath : message.DownloadedPath;
        if (File.Exists(path))
            await SaveOriginalImageAsync(this, path!, message.FileName ?? System.IO.Path.GetFileName(path));
        else
            await DownloadFileFromCard(session, message);
    }

    private static async Task SaveOriginalImageAsync(Window owner, string path, string fileName)
    {
        try
        {
            var dialog = new SaveFileDialog
            {
                Title = "Görseli kaydet",
                FileName = System.IO.Path.GetFileName(fileName),
                Filter = "Orijinal dosya|*.*",
                AddExtension = false,
                OverwritePrompt = true
            };
            if (dialog.ShowDialog(owner) != true) return;
            if (string.Equals(System.IO.Path.GetFullPath(path), System.IO.Path.GetFullPath(dialog.FileName),
                StringComparison.OrdinalIgnoreCase)) return;
            await Task.Run(() => File.Copy(path, dialog.FileName, overwrite: true));
        }
        catch (Exception ex)
        {
            MessageBox.Show(owner, $"Görsel kaydedilemedi: {ex.Message}", "Görseli kaydet",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async Task DownloadFileFromCard(ChatSession session, ChatMessage message)
    {
        if (session == null || message == null || !message.IsFileCard)
            return;

        if (message.IsMine)
        {
            OpenOwnSharedFile(session, message);
            return;
        }

        if (string.IsNullOrWhiteSpace(message.FileSenderId))
        {
            AddSystemMessage(session, "Dosyanın sahibi bilinmiyor. Dosyanın yeniden gönderilmesi gerekiyor.");
            return;
        }
        if (string.Equals(message.FileSenderId, myId, StringComparison.OrdinalIgnoreCase))
            return;

        if (message.IsDownloaded && File.Exists(message.DownloadedPath))
        {
            AddSystemMessage(session, $"Dosya zaten indirildi: {message.DownloadedPath}");
            return;
        }
        message.IsDownloaded = false;
        message.DownloadedPath = null;

        if (session.DownloadCancellation != null)
        {
            if (session.DownloadMessage != message && !session.DownloadQueue.Contains(message))
            {
                session.DownloadQueue.Enqueue(message);
                AddSystemMessage(session, $"{message.FileName} indirme sırasına eklendi.");
            }
            return;
        }
        if (!peers.TryGetValue(message.FileSenderId, out var owner) ||
            DateTime.Now - owner.LastSeen > TimeSpan.FromSeconds(12))
        {
            AddSystemMessage(session, "Dosya sahibi çevrimdışı veya bu dosya eski bir oturuma ait. Sahibinden yeniden göndermesini iste.");
            return;
        }

        using var download = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var completion = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        session.DownloadCancellation = download;
        session.DownloadMessage = message;
        session.DownloadRequestId = Guid.NewGuid().ToString("N");
        session.DownloadCompletion = completion;
        session.DownloadReceiving = false;
        session.DownloadCancelledByUser = false;

        try
        {
            UpdateFileDownloadProgress(session, "Dosya sahibine bağlanılıyor...", 0, waiting: true);
            if (session.ProgressOverlay != null)
                session.ProgressOverlay.Visibility = Visibility.Visible;

            var packet = new NetworkPacket
            {
                Type = "file_request",
                MessageId = message.MessageId,
                FileRequestId = session.DownloadRequestId,
                Id = myId,
                Name = username,
                IsAdmin = isAdminAuthenticated,
                AdminColorHex = MySpecialColorHex,
                TargetId = message.FileSenderId,
                RoomId = session.RoomId
            };
            bool sent = await SendTcpPacketAsync(owner, packet, cancellationToken: download.Token);
            if (!sent && !session.DownloadReceiving && !completion.Task.IsCompleted)
            {
                download.Token.ThrowIfCancellationRequested();
                throw new IOException("Dosya sahibine bağlanılamadı. Bağlantıyı kontrol edip yeniden dene.");
            }
            string savedPath;
            try
            {
                savedPath = await completion.Task.WaitAsync(download.Token);
            }
            catch (OperationCanceledException) when (session.DownloadReceiving)
            {
                // Alıcı akışı kapanıp yarım dosyayı temizleyene kadar oturumu serbest bırakma.
                savedPath = await completion.Task;
            }
            message.DownloadedPath = savedPath;
            message.IsDownloaded = true;
            lock (historyLock)
            {
                if (historyEntries.FirstOrDefault(h => h.MessageId == message.MessageId && h.SessionId == session.SessionId) is { } entry)
                {
                    entry.DownloadedPath = savedPath;
                    ScheduleHistorySave();
                }
            }
            if (message.ImagePreviewBytes == null && IsPreviewImageFile(message.FileName))
                UpdateFileImagePreview(session, message, await Task.Run(() => CreateImagePreviewBytes(savedPath)));
            AddSystemMessage(session, $"{message.FileName} indirildi → {savedPath}");
        }
        catch (OperationCanceledException)
        {
            AddSystemMessage(session, session.DownloadCancelledByUser
                ? "Dosya indirme iptal edildi."
                : "Dosya aktarımı zaman aşımına uğradı. Tekrar deneyebilirsin.");
        }
        catch (Exception ex)
        {
            AddSystemMessage(session, $"Dosya indirilemedi: {ex.Message}");
        }
        finally
        {
            session.DownloadCancellation = null;
            session.DownloadMessage = null;
            session.DownloadRequestId = null;
            session.DownloadCompletion = null;
            session.DownloadReceiving = false;
            if (session.ProgressOverlay != null)
                session.ProgressOverlay.Visibility = Visibility.Collapsed;
            if (session.ProgressBar != null)
                session.ProgressBar.IsIndeterminate = false;
            while (session.DownloadQueue.TryDequeue(out var next))
            {
                if (!sessions.ContainsKey(session.SessionId) || !session.Messages.Contains(next)) continue;
                await DownloadFileFromCard(session, next);
            }
        }
    }

    private void UpdateFileDownloadProgress(ChatSession session, string status, double percent, bool waiting = false)
    {
        Dispatcher.Invoke(() =>
        {
            if (session.ProgressFileNameText != null)
                session.ProgressFileNameText.Text = $"{session.DownloadMessage?.FileName ?? "Dosya"}\n{status}";
            if (session.ProgressBar != null)
            {
                session.ProgressBar.IsIndeterminate = waiting;
                session.ProgressBar.Value = Math.Clamp(percent, 0, 100);
            }
            if (session.ProgressPercentText != null)
                session.ProgressPercentText.Text = waiting ? "Bekleniyor" : $"%{Math.Clamp(percent, 0, 100):0}";
        });
    }

    private static void ApplyConversationPreferences(ResourceDictionary resources)
    {
        var settings = AppSettings.Current;
        resources["ChatBodySize"] = (double)Math.Clamp(settings.ChatFontSize, 12, 19);
        resources["ChatRowSpacing"] = settings.ChatSpacing switch
        {
            0 => new Thickness(0, 5, 0, 2),
            2 => new Thickness(0, 15, 0, 5),
            _ => new Thickness(0, 9, 0, 3)
        };
        resources["ChatContinuationSpacing"] = settings.ChatSpacing switch
        {
            0 => new Thickness(0, 0, 0, 1),
            2 => new Thickness(0, 2, 0, 5),
            _ => new Thickness(0, 1, 0, 3)
        };
        resources["ChatFloatingSurface"] = Tint(ChatTheme.PanelBg2, settings.TranslucentPanels ? 0.96 : 1);
        resources["ChatToolsSurface"] = Tint(ChatTheme.CardBg, settings.TranslucentPanels ? 0.94 : 1);
        var surface = ChatTheme.IsDark ? ChatTheme.MixBrush(ChatTheme.PanelBg, ChatTheme.CardBg, .58) : ChatTheme.WindowBg;
        resources["PreferencesSurface"] = surface;
        resources["PreferencesShade"] = OverlayTint();
        resources["PreferencesBlur"] = BackgroundBlur();
        resources["PreferencesRule"] = ChatTheme.MixBrush(surface, ChatTheme.Text, .11);
        resources["PreferencesSwitchOff"] = ChatTheme.MixBrush(surface, ChatTheme.Text, .32);
        resources["PreferencesThumb"] = ChatTheme.White;
        resources["PreferencesCheckedThumb"] = ThemeLibrary.CurrentTheme?.Id == "monokrom" ? ChatTheme.AccentForeground : ChatTheme.White;
        resources["ProfilePopupSurface"] = Tint(ChatTheme.PanelBg2, settings.TranslucentPanels ? (ChatTheme.IsDark ? .87 : .91) : 1);
    }

    private static string DownloadDirectory => string.IsNullOrWhiteSpace(AppSettings.Current.DownloadFolder)
        ? System.IO.Path.Combine(DataRoot, "Gelenler") : AppSettings.Current.DownloadFolder;

    private static Brush OverlayTint(bool image = false)
    {
        var color = ChatTheme.IsDark ? ChatTheme.WindowBg : ChatTheme.Text;
        double opacity = image ? .68 : ChatTheme.IsDark ? .48 : .32;
        if (!AppSettings.Current.TranslucentPanels) opacity = image ? 1 : .65;
        return Tint(color, SystemParameters.HighContrast ? 1 : opacity);
    }

    private static BlurEffect BackgroundBlur()
    {
        var effect = new BlurEffect
        {
            Radius = SystemParameters.HighContrast ? 0 : RenderCapability.Tier == 0 ? 5 : 10,
            RenderingBias = RenderingBias.Performance
        };
        effect.Freeze();
        return effect;
    }

    private static void ShowOverBlurredContent(Window dialog, UIElement? background)
    {
        var previous = background?.Effect;
        try
        {
            background?.SetCurrentValue(UIElement.EffectProperty, BackgroundBlur());
            dialog.ShowDialog();
        }
        finally
        {
            background?.SetCurrentValue(UIElement.EffectProperty, previous);
        }
    }

    private void ClosePreferences()
    {
        SettingsLayer.Visibility = Visibility.Collapsed;
        Workspace.ClearValue(UIElement.EffectProperty);
        SettingsLayer.Children.Clear();
        Workspace.IsHitTestVisible = true;
        ChatPreferencesButton.Focus();
    }

    private void OpenConversationPreferences(object sender, RoutedEventArgs e)
    {
        HideMessageCopyPopup();
        var st = AppSettings.Current;
        SettingsLayer.Children.Clear();
        Workspace.IsHitTestVisible = false;
        SettingsLayer.Visibility = Visibility.Visible;
        Workspace.SetResourceReference(UIElement.EffectProperty, "PreferencesBlur");
        var shade = new Border();
        shade.SetResourceReference(Border.BackgroundProperty, "PreferencesShade");
        shade.MouseLeftButtonDown += (_, _) => ClosePreferences();
        SettingsLayer.Children.Add(shade);
        var shell = new Grid();
        shell.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(196) });
        shell.ColumnDefinitions.Add(new ColumnDefinition());
        var frame = new Border { MaxWidth = 846, MaxHeight = 580, Margin = new Thickness(18), CornerRadius = new CornerRadius(18),
            BorderThickness = new Thickness(1), Child = shell, UseLayoutRounding = true };
        frame.SetResourceReference(Border.BackgroundProperty, "PreferencesSurface");
        frame.SetResourceReference(Border.BorderBrushProperty, "FileCardBorderBrush");
        SettingsLayer.Children.Add(frame);

        TextBlock Text(string text, double size = 13, bool bold = false, string key = "LeftTextBrush")
        {
            var label = new TextBlock { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal };
            label.SetResourceReference(TextBlock.ForegroundProperty, key);
            return label;
        }
        Button ButtonFor(string title, Action run)
        {
            var button = new Button { Content = title, Cursor = Cursors.Hand, MinHeight = 32, Padding = new Thickness(12,5,12,5),
                Style = ControlStyles.RoundedButtonStyle(9), BorderThickness = new Thickness(0) };
            button.SetResourceReference(Control.BackgroundProperty, "LeftItemHoverBrush");
            button.SetResourceReference(Control.ForegroundProperty, "LeftTextBrush");
            System.Windows.Automation.AutomationProperties.SetName(button, title);
            button.Click += (_, _) => run();
            return button;
        }
        void Select(Button b, bool active)
        {
            b.SetResourceReference(Control.BackgroundProperty, active ? "BgActiveRoomBrush" : "ChatToolsSurface");
            b.SetResourceReference(Control.ForegroundProperty, active ? "AccentTextBrush" : "LeftTextBrush");
            b.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
        }
        var rail = new StackPanel { Margin = new Thickness(12,20,12,12) };
        var nav = new Border { CornerRadius = new CornerRadius(17,0,0,17), BorderThickness = new Thickness(0,0,1,0),
            Child = new ScrollViewer { Content = rail, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled } };
        nav.SetResourceReference(Border.BackgroundProperty, "RoomHeaderBackgroundBrush");
        nav.SetResourceReference(Border.BorderBrushProperty, "SurfaceBorderBrush");
        shell.Children.Add(nav);
        var heading = Text("Ayarlar", 21, true);
        heading.Margin = new Thickness(11,0,0,14);
        rail.Children.Add(heading);
        var right = new DockPanel { Margin = new Thickness(26,20,22,14) };
        Grid.SetColumn(right, 1);
        shell.Children.Add(right);
        var top = new DockPanel { Margin = new Thickness(0,0,0,12) };
        DockPanel.SetDock(top, Dock.Top);
        right.Children.Add(top);
        var close = ButtonFor("Kapat", ClosePreferences);
        close.Background = Brushes.Transparent;
        close.Content = RoomIcon("M3,3 L17,17 M17,3 L3,17", 14, "LeftTextBrush");
        close.Padding = new Thickness(0);
        close.Width = 32;
        close.ToolTip = "Kapat (Esc)";
        DockPanel.SetDock(close, Dock.Right);
        top.Children.Add(close);
        var title = Text("", 21, true);
        top.Children.Add(title);
        var status = Text("", 12, false, "LeftMutedBrush");
        status.Margin = new Thickness(0,8,0,0);
        DockPanel.SetDock(status, Dock.Bottom);
        right.Children.Add(status);
        var body = new StackPanel { Margin = new Thickness(0,0,5,0) };
        var scroll = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        right.Children.Add(scroll);
        void Save()
        {
            AppSettings.Save();
            status.Text = AppSettings.SaveFailed ? "Kaydedilemedi. Klasörün yazma iznini kontrol et." : "Değişiklikler kaydedildi";
        }
        void Section(string name)
        {
            var label = Text(name, 15, true);
            label.Margin = new Thickness(0,21,0,6);
            body.Children.Add(label);
        }
        void Row(string caption, string detail, FrameworkElement control, StackPanel? group = null)
        {
            var row = new DockPanel { MinHeight = 28 };
            var box = new Border { Child = row, Padding = new Thickness(0,13,2,13),
                BorderThickness = new Thickness(0,0,0,1) };
            box.SetResourceReference(Border.BorderBrushProperty, "PreferencesRule");
            control.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(control, Dock.Right);
            row.Children.Add(control);
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0,0,14,0) };
            words.Children.Add(Text(caption, 14, true));
            if (detail.Length > 0)
            {
                var hint = Text(detail, 13, false, "LeftMutedBrush");
                hint.Margin = new Thickness(0,3,0,0);
                words.Children.Add(hint);
            }
            row.Children.Add(words);
            (group ?? body).Children.Add(box);
        }
        void Toggle(string name, string detail, bool initial, Action<bool> set)
        {
            var b = ToggleSwitch.Create(initial);
            System.Windows.Automation.AutomationProperties.SetName(b, name);
            b.Click += (_, _) => { set(b.IsChecked == true); Save(); };
            Row(name, detail, b);
        }
        void Choices(string[] names, int selected, Action<int> set)
        {
            var choices = new UniformGrid { Columns = names.Length };
            for (int i = 0; i < names.Length; i++)
            {
                int index = i;
                var option = ButtonFor(names[i], () =>
                {
                    set(index);
                    Save();
                    for (int j = 0; j < choices.Children.Count; j++) Select((Button)choices.Children[j], j == index);
                });
                option.Margin = new Thickness(2);
                Select(option, i == selected);
                choices.Children.Add(option);
            }
            body.Children.Add(choices);
        }
        var tabs = new List<Button>();
        void Page(int id)
        {
            for (int i=0; i<tabs.Count; i++)
            {
                Select(tabs[i], id == i);
                if (id != i) tabs[i].Background = Brushes.Transparent;
                if (tabs[i].Content is StackPanel items && items.Children[0] is Border marker)
                    marker.Visibility = id == i ? Visibility.Visible : Visibility.Hidden;
            }
            title.Text = (string)tabs[id].Tag;
            body.Children.Clear();
            scroll.ScrollToTop();
            if (!st.ReduceMotion && SystemParameters.ClientAreaAnimation)
                body.BeginAnimation(OpacityProperty, new DoubleAnimation(.72, 1, TimeSpan.FromMilliseconds(150)));
            switch (id)
            {
                case 0:
                    body.Children.Add(BuildAvatarEditor(null, text => status.Text = text));
                    Toggle("Hazır avatarımı göster", "Seçtiğin hazır simge sohbette ve kişi listelerinde görünür.", st.SharePresetAvatar,
                        v => { st.SharePresetAvatar = v; _ = AnnouncePresenceAsync(); });
                    Toggle("Profil fotoğrafımı paylaş", "Kendi yüklediğin fotoğrafın küçük bir kopyasını yerel ağda paylaşır.", st.ShareAvatar,
                        v => { st.ShareAvatar = v; _ = AnnouncePresenceAsync(); });
                    break;
                case 1:
                    Toggle("Koyu mod", "Sol üstteki anahtarla da değiştirebilirsin.", ChatTheme.IsDark, dark =>
                    {
                        st.Dark = dark;
                        ThemeLibrary.Apply(st.ThemeId, dark, st.CustomAccent, st.CustomBackground);
                        Page(1);
                    });
                    Section("Renk teması");
                    var grid = new UniformGrid { Columns = 4 };
                    body.Children.Add(grid);
                    foreach (var preset in ThemeLibrary.Presets)
                    {
                        bool active = preset.Id == st.ThemeId;
                        var tile = ButtonFor(preset.Name, () =>
                        {
                            st.ThemeId = preset.Id;
                            st.CustomAccent = st.CustomBackground = null;
                            ThemeLibrary.Apply(st.ThemeId, ChatTheme.IsDark);
                            Save();
                            Page(1);
                        });
                        tile.Margin = new Thickness(3);
                        tile.Padding = new Thickness(6);
                        tile.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                        tile.BorderThickness = new Thickness(active ? 2 : 1);
                        tile.SetResourceReference(Control.BorderBrushProperty, active ? "AccentBrushRes" : "SurfaceBorderBrush");
                        tile.SetResourceReference(Control.BackgroundProperty, active ? "LeftItemSelectedBrush" : "ChatToolsSurface");
                        var palette = ThemeLibrary.Themes.First(t => t.Id == preset.Id);
                        Brush accent = BrushFromHex(ChatTheme.IsDark ? palette.Accent : palette.SecondaryAccent);
                        Brush bg = BrushFromHex(ChatTheme.IsDark ? preset.DarkBackgroundHex : preset.LightBackgroundHex);
                        var sample = new Grid { Height = 58, IsHitTestVisible = false };
                        sample.Children.Add(new Border { Background = bg, CornerRadius = new CornerRadius(6) });
                        sample.Children.Add(new Border { Background = accent, Opacity = .18, Width = 26, HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = new CornerRadius(6,0,0,6) });
                        sample.Children.Add(new Border { Background = accent, Width = 12, Height = 12, CornerRadius = new CornerRadius(6),
                            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(7,8,0,0) });
                        sample.Children.Add(new Border { Background = ChatTheme.MixBrush(bg,accent,.37), Height = 10, Width = 48, CornerRadius = new CornerRadius(5),
                            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(34,9,0,0) });
                        sample.Children.Add(new Border { Background = accent, Width = 58, Height = 11, CornerRadius = new CornerRadius(5),
                            HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0,1,9,0) });
                        sample.Children.Add(new Border { Background = accent, Opacity = .22, Height = 6, VerticalAlignment = VerticalAlignment.Bottom, CornerRadius = new CornerRadius(3), Margin = new Thickness(34,0,8,6) });
                        var stack = new StackPanel();
                        stack.Children.Add(sample);
                        var caption = Text((active ? "✓  " : "") + preset.Name, 12, active);
                        caption.HorizontalAlignment = HorizontalAlignment.Center;
                        caption.Margin = new Thickness(0,4,0,0);
                        stack.Children.Add(caption);
                        tile.Content = stack;
                        grid.Children.Add(tile);
                    }
                    Section("Efektler");
                    Toggle("Yarı saydam paneller", "Profil, menüler ve görsel görüntüleyici", st.TranslucentPanels, v => { st.TranslucentPanels = v; ApplyConversationPreferences(Resources); });
                    Toggle("Ambiyans efekti", "Sohbetin arkasında banner renklerinde hafif ışık ve küçük parıltılar göster.", st.BannerAmbience,
                        v => { st.BannerAmbience = v; RefreshAmbience(); });
                    Toggle("Hareketi azalt", "Bannerları durdur ve tema geçişlerini sadeleştir.", st.ReduceMotion, v => { st.ReduceMotion = v; SyncCoverClock(); });
                    break;
                case 2:
                    var sizes = new StackPanel { Orientation = Orientation.Horizontal };
                    var value = Text(st.ChatFontSize.ToString(), 14, true);
                    value.Margin = new Thickness(12,0,12,0);
                    void Resize(int delta)
                    {
                        st.ChatFontSize = Math.Clamp(st.ChatFontSize + delta, 12, 19);
                        value.Text = st.ChatFontSize.ToString();
                        ApplyConversationPreferences(Resources);
                        Save();
                    }
                    sizes.Children.Add(ButtonFor("−", () => Resize(-1)));
                    sizes.Children.Add(value);
                    sizes.Children.Add(ButtonFor("+", () => Resize(1)));
                    Row("Yazı boyutu", "12 – 19", sizes);
                    var example = Text("Merhaba! Dosyaları birazdan paylaşacağım.");
                    example.SetResourceReference(TextBlock.FontSizeProperty, "ChatBodySize");
                    example.Margin = new Thickness(12);
                    body.Children.Add(example);
                    Section("Mesaj aralığı");
                    Choices(new[] { "Sıkı", "Normal", "Ferah" }, st.ChatSpacing, i => { st.ChatSpacing = i; ApplyConversationPreferences(Resources); });
                    Toggle("Enter ile gönder", "Ctrl+Enter gönderir. Shift+Enter yeni satır açar.", st.EnterSends, v => st.EnterSends = v);
                    Toggle("Yazıyor bilgisini paylaş", "", st.ShareTyping, v => st.ShareTyping = v);
                    Toggle("Hızlı mesaj işlemleri", "Mesaj üzerine geldiğinde işlem menüsünü göster.", st.QuickMessageActions, v => st.QuickMessageActions = v);
                    Toggle("Konuşma önizlemeleri", "Özel mesaj listesinde son mesajı göster.", st.ShowPreviews, v => { st.ShowPreviews = v; RefreshRoomsList(); });
                Toggle("Metin taslaklarını sakla", "Normal çıkışta yazdıklarını bu Windows hesabına kaydet. Ekler saklanmaz.", st.KeepDrafts, v =>
                {
                    st.KeepDrafts = v;
                    if (!v) st.Drafts?.Clear();
                });
                    body.Children.Add(ButtonFor("Sohbet ayarlarını sıfırla", () =>
                    {
                        st.ChatSpacing = 1; st.ChatFontSize = 14;
                        st.QuickMessageActions = st.EnterSends = st.ShareTyping = st.ShowPreviews = true;
                        ApplyConversationPreferences(Resources); RefreshRoomsList(); Save(); Page(2);
                    }));
                    break;
                case 3:
                {
                    var dependents = new StackPanel();
                    Toggle("Bildirimlere izin ver", "Yeni mesajlar için ses ve masaüstü uyarılarını aç.", notificationsEnabled, v =>
                    {
                        notificationsEnabled = st.NotificationsEnabled = v;
                        SoundBtn.Content = v ? "🔔" : "🔕";
                        dependents.IsEnabled = v;
                        dependents.Opacity = v ? 1 : .55;
                    });

                    void AlertRow(string label, string description, bool initial, Action<bool> update, Action test)
                    {
                        var controls = new StackPanel { Orientation = Orientation.Horizontal };
                        var preview = ButtonFor("Dene", test);
                        preview.ToolTip = label + " için deneme";
                        System.Windows.Automation.AutomationProperties.SetName(preview, label + " dene");
                        preview.Margin = new Thickness(0,0,14,0);
                        var toggle = ToggleSwitch.Create(initial);
                        System.Windows.Automation.AutomationProperties.SetName(toggle, label);
                        preview.IsEnabled = initial;
                        toggle.Click += (_, _) =>
                        {
                            preview.IsEnabled = toggle.IsChecked == true;
                            update(preview.IsEnabled);
                            Save();
                        };
                        controls.Children.Add(preview);
                        controls.Children.Add(toggle);
                        Row(label, description, controls, dependents);
                    }
                    AlertRow("Masaüstü bildirimleri", "Pencere küçültüldüğünde veya tepsideyken göster.", st.NotificationBalloon, v =>
                    {
                        st.NotificationBalloon = v;
                        if (trayBalloonItem != null) trayBalloonItem.Checked = v;
                    }, async () =>
                    {
                        if (trayIcon is not { } icon) { status.Text = "Tepsi simgesi hazır değil."; return; }
                        const string waiting = "Deneme gönderildi. Windows’tan gösterim onayı bekleniyor…";
                        status.Text = waiting;
                        void Shown(object? sender, EventArgs args)
                        {
                            if (status.Text == waiting) status.Text = "Windows bildirimin gösterildiğini doğruladı.";
                        }
                        icon.BalloonTipShown += Shown;
                        try
                        {
                            if (!ShowTrayBalloon("CHAT", "Deneme bildirimi", 4000))
                            {
                                status.Text = "Gönderilemedi. Tepsi simgesini ve bildirim ayarını kontrol et.";
                                return;
                            }
                            await Task.Delay(5000);
                            if (status.Text == waiting)
                                status.Text = "Gösterim doğrulanamadı. Windows bildirimlerini ve Rahatsız Etmeyin ayarını kontrol et.";
                        }
                        finally { icon.BalloonTipShown -= Shown; }
                    });
                    AlertRow("Bildirim sesi", "Pencere etkin değilken ses çal.", st.NotificationSound, v => st.NotificationSound = v,
                        () => { try { System.Media.SystemSounds.Asterisk.Play(); } catch { status.Text = "Ses çalınamadı."; } });

                    dependents.IsEnabled = notificationsEnabled;
                    dependents.Opacity = notificationsEnabled ? 1 : .55;
                    body.Children.Add(dependents);
                }
                    Section("Konuşmaları sessize al");
                    foreach (var chat in sessions.Values.Where(c => c.SessionId != NotesId))
                        Toggle(chat.Title, "", st.MutedChats.Contains(chat.SessionId), muted =>
                        {
                            st.MutedChats.Remove(chat.SessionId);
                            if (muted) st.MutedChats.Add(chat.SessionId);
                        });
                    break;
                case 4:
                    Row("İndirme klasörü", DownloadDirectory, ButtonFor("Klasör seç", () =>
                    {
                        var pick = new OpenFolderDialog { Title = "İndirmeler için klasör seç" };
                        if (pick.ShowDialog(this) == true) { st.DownloadFolder = pick.FolderName; Save(); Page(4); }
                    }));
                    body.Children.Add(ButtonFor("Varsayılan klasöre dön", () => { st.DownloadFolder = ""; Save(); Page(4); }));
                    Section("Kendime notlar");
                    Toggle("Dosyanın kopyasını sakla", "Yeni ekleri Notlar klasörüne kopyalar. Orijinali taşısan bile kopya kalır.", st.CopyNotes, v => st.CopyNotes = v);
                    Section("Yerel depolama");
                    var history = new FileInfo(HistoryFilePath);
                    Row("Mesaj geçmişi", "Her konuşmada en son 1.000 kayıt saklanır.", Text(history.Exists ? $"{history.Length / 1048576d:0.##} MB" : "0 MB"));
                    var protect = ToggleSwitch.Create(st.ProtectHistory);
                    System.Windows.Automation.AutomationProperties.SetName(protect, "Geçmişi Windows hesabımla koru");
                    protect.IsEnabled = !historyWriteBlocked;
                    protect.Click += (_, _) =>
                    {
                        bool old = st.ProtectHistory;
                        st.ProtectHistory = protect.IsChecked == true;
                        try
                        {
                            lock (historyLock) WriteChatHistory();
                            Save();
                        }
                        catch
                        {
                            st.ProtectHistory = old;
                            protect.IsChecked = old;
                            status.Text = "Koruma değiştirilemedi. Önceki dosya korundu.";
                        }
                    };
                    Row("Geçmişi Windows hesabımla koru", "Açıkken bu bilgisayardaki Windows hesabın gerekir. İndirilen dosyaları kapsamaz.", protect);
                    var includeNotes = ToggleSwitch.Create(false);
                    System.Windows.Automation.AutomationProperties.SetName(includeNotes, "Kendime Notlar’ı da sil");
                    var confirm = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(0,12,0,0) };
                    var clear = ButtonFor("Önbelleği temizle", () =>
                    {
                        confirm.Visibility = Visibility.Visible;
                        scroll.UpdateLayout();
                        scroll.ScrollToEnd();
                    });
                    clear.IsEnabled = !historyWriteBlocked;
                    clear.Foreground = ChatTheme.ReadableText(ChatTheme.Danger, ChatTheme.CardBg);
                    Row("Sohbet geçmişi", "Bu cihazdaki genel sohbeti, oda ve özel mesajları, ek önizlemelerini siler.", clear);
                    confirm.Children.Add(Text("Geçmiş kalıcı olarak silinsin mi?", 15, true));
                    confirm.Children.Add(Text("Diğer kişilerin geçmişi, taslakların ve dosyaların korunur. Eski paylaşımlar bu cihazdan tekrar indirilemez.", 13, false, "LeftMutedBrush"));
                    Row("Kendime Notlar’ı da sil", "", includeNotes, confirm);
                    var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0,12,0,0) };
                    var cancel = ButtonFor("Vazgeç", () => { includeNotes.IsChecked = false; confirm.Visibility = Visibility.Collapsed; clear.Focus(); });
                    actions.Children.Add(cancel);
                    var erase = ButtonFor("Kalıcı olarak sil", () =>
                    {
                        string result = ClearLocalHistory(includeNotes.IsChecked == true);
                        Page(4);
                        status.Text = result;
                    });
                    erase.Margin = new Thickness(10,0,0,0);
                    erase.Background = ChatTheme.Danger;
                    erase.Foreground = ChatTheme.ContrastForeground(erase.Background);
                    actions.Children.Add(erase);
                    confirm.Children.Add(actions);
                    body.Children.Add(confirm);
                    break;
                case 5:
                    Section("Varsayılan yayın kalitesi");
                    Choices(new[] { "Veri tasarrufu", "Dengeli", "Kaliteli" }, st.Quality, i => st.Quality = i);
                    body.Children.Add(Text("Bir sonraki yayında kullanılır. Başlatmadan önce değiştirebilirsin.", 12, false, "LeftMutedBrush"));
                    Section("İzinler");
                    Toggle("Özel yayın davetleri", "Gelen davetleri göster.", st.AllowInvites, v => st.AllowInvites = v);
                    Toggle("Uzaktan yardım istekleri", "Her oturum için ayrıca onay gerekir. Devam eden oturumu etkilemez.", st.AllowHelp, v => st.AllowHelp = v);
                    break;
                case 6:
                    Toggle("Kapatınca tepsiye küçült", "Kapalıyken çarpı uygulamadan çıkar.", st.CloseToTray, v => st.CloseToTray = v);
                    Section("Klavye kısayolları");
                    Row("Ayarlar", "", Text("Ctrl + ,"));
                    Row("Sohbette ara", "", Text("Ctrl + F"));
                    Row("Yayını tam ekran izle", "", Text("F11"));
                    Row("Paneli kapat", "", Text("Esc"));
                    break;
                case 7:
                    Section("Yerel ağda sohbet");
                    Row("CHAT", "Aynı ağdaki kişilerle sohbet et, dosya gönder ve ekranını paylaş.",
                        Text($"v{typeof(MainWindow).Assembly.GetName().Version?.ToString(3)}"));
                    Section("Uygulamayı keşfet");
                    Row("Etkileşimli tur", "CHAT’i 10 adımda örneklerle keşfet.",
                        ButtonFor("Eğitimi başlat", () =>
                        {
                            try { ShowChatTour(false); }
                            catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); status.Text = "Eğitim açılamadı."; }
                        }));
                    Section("Bağlantı");
                    Row("Yerel ağ", NetworkStatusText.Text, Text(""));
                    break;
            }
        }
        void AddPage(string name, string geometry)
        {
            int id = tabs.Count;
            var tab = ButtonFor(name, () => { status.Text = ""; Page(id); });
            tab.Tag = name;
            tab.Height = 40;
            tab.Margin = new Thickness(0,2,0,2);
            tab.HorizontalContentAlignment = HorizontalAlignment.Left;
            var line = new StackPanel { Orientation = Orientation.Horizontal };
            var mark = new Border { Width = 3, Height = 18, CornerRadius = new CornerRadius(1.5), Margin = new Thickness(-8,0,5,0) };
            mark.SetResourceReference(Border.BackgroundProperty, "AccentBrushRes");
            line.Children.Add(mark);
            line.Children.Add(RoomIcon(geometry, 16, "LeftTextBrush"));
            var caption = new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(11,0,0,0) };
            line.Children.Add(caption);
            tab.Content = line;
            tabs.Add(tab);
            rail.Children.Add(tab);
        }
        AddPage("Profilim", "M4,21 C4,12 20,12 20,21 M8,7 A4,4 0 1 0 16,7 A4,4 0 1 0 8,7");
        AddPage("Görünüm", "M12,2 A10,10 0 1 0 22,12 Q11,14 12,2 Z");
        AddPage("Sohbet", "M3,3 H21 V16 H11 L6,21 V16 H3 Z M7,9 H17");
        AddPage("Bildirimler", "M3,17 Q6,15 6,9 A6,6 0 1 1 18,9 Q18,15 21,17 Z M10,21 H14");
        AddPage("Dosyalar", "M2,5 H9 L12,8 H22 V20 H2 Z");
        AddPage("Ekran paylaşımı", RoomShareGeometry);
        AddPage("Genel", "M3,5 H21 M3,12 H21 M3,19 H21 M8,2 V8 M16,9 V15 M9,16 V22");
        AddPage("Hakkında", "M22,12 A10,10 0 1 1 2,12 A10,10 0 1 1 22,12 M12,11 V17 M12,7 V8");
        Page(1);
        tabs[1].Focus();
    }

    // The sandbox only owns local controls and sample data. No ChatSession or live handlers.
    private void ShowChatTour(bool welcome)
    {
        if (myScreenShareTimers.Count > 0 || shareLifetime.Count > 0 || privateStreams.Count > 0 ||
            assistance != null || pendingShareDialog != null || pendingPrivateOffer != null)
        {
            MessageBox.Show(this, "Eğitimi açmadan önce ekran paylaşımını veya yardım oturumunu bitir.",
                "CHAT", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var steps = new (string Title, string Hint, string Action)[]
        {
            ("Alanını keşfet", "Solda odalar, ortada mesajlar var. Sol üstteki CHAT logosu özel mesajları açar. Tekrar tıklayınca odalara dönersin.", "CHAT logosuna tıkla."),
            ("İlk mesajın", "Genel Sohbet’te herkes yazdıklarını görebilir. Burada ise yalnızca örnek kullanıcı Deniz var.", "Bir mesaj yaz ve Gönder’e bas."),
            ("Yanıt ve tepki", "Bir mesajın üzerine gelince işlem menüsü açılır. Yanıtla ile alıntı ekleyebilir veya emojiyle tepki verebilirsin.", "Deniz’e yanıt ver veya tepki ekle."),
            ("Ek paylaş", "Mesaj kutusundaki + ile dosya ekleyebilir, görselleri yapıştırabilirsin. Burada hazır bir örnek kullanacağız.", "Örneği ekle ve gönder."),
            ("Odalarda buluş", "Odalar başlığındaki + ile oda oluşturabilirsin. Bir odaya katılmak için listeden adını seç.", "Örnek odayı oluştur ve adına tıkla."),
            ("Özel mesajlar", "CHAT logosuyla özel mesajlara geç. Çevrimiçi kişilerden birini seçerek bire bir sohbet açabilirsin.", "Soldaki Deniz’i seç."),
            ("Kendime notlar", "Metin ve dosyalarını kendine gönderebilirsin. Gerçek notların yalnızca bu cihazda saklanır.", "Bir deneme notu yaz ve kaydet."),
            ("Paylaşım ve izin", "Ekranını paylaşmak kontrol izni vermez. Kontrol isteğini ayrıca değerlendir. Burada yalnızca bir çizim var.", "Önizlemeyi aç ve örnek isteği yanıtla."),
            ("Kendi tarzın", "Sol alttaki avatar profilini, Ayarlar’daki Görünüm ise renklerini değiştirir. Buradaki seçimler geçicidir.", "Bir renk veya avatar seç."),
            ("Mesajları bul", "Ctrl + F ile açık sohbette arama yapabilirsin. Bildirimleri ve diğer tercihleri Ayarlar’da bulabilirsin.", "Örnek mesajlarda “plan” ara.")
        };
        var dialog = new Window
        {
            Owner = this, Title = "CHAT • Eğitim", WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Width = Math.Max(1, ActualWidth - 16), Height = Math.Max(1, ActualHeight - 38),
            WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent,
            ShowInTaskbar = false, ResizeMode = ResizeMode.NoResize, UseLayoutRounding = true,
            FontFamily = FontFamily, AllowDrop = false
        };
        Brush glass = ChatTheme.PanelBg.Clone();
        if (AppSettings.Current.TranslucentPanels && !SystemParameters.HighContrast) glass.Opacity = .96;
        var accent = ChatTheme.Accent;
        var soft = ChatTheme.MixBrush(ChatTheme.PanelBg, accent, .18);
        var ink = ChatTheme.ReadableText(accent, ChatTheme.PanelBg);
        var veil = new Grid { Background = OverlayTint() };
        var view = new Viewbox { Margin = new Thickness(14), StretchDirection = StretchDirection.DownOnly };
        veil.Children.Add(view);
        dialog.Content = veil;
        dialog.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; dialog.Close(); } };
        int page = welcome ? -1 : 0;
        var done = new bool[steps.Length];
        string message = "", note = "";
        bool direct = false, reacted = false, replied = false, attached = false, room = false, preview = false;
        string permission = "", avatar = "S";
        Brush chosen = accent;

        TextBlock Label(string value, double size = 14, Brush? color = null, bool bold = false) =>
            new() { Text = value, FontSize = size, Foreground = color ?? ChatTheme.Text, TextWrapping = TextWrapping.Wrap,
                FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center };
        Border PanelBox(UIElement child, Brush background, double pad = 14, double radius = 12) =>
            new() { Child = child, Background = background, Padding = new Thickness(pad), CornerRadius = new CornerRadius(radius) };
        Button Act(string label, Action click, bool primary = false)
        {
            var b = new Button { Content = label, Cursor = Cursors.Hand, MinHeight = 35,
                Padding = new Thickness(13,6,13,6), Margin = new Thickness(0,4,0,4), FontSize = 13,
                Background = primary ? accent : ChatTheme.CardBg, Foreground = primary ? ChatTheme.AccentForeground : ChatTheme.Text,
                BorderThickness = new Thickness(0), Style = ControlStyles.RoundedButtonStyle(9) };
            System.Windows.Automation.AutomationProperties.SetName(b, label);
            b.Click += (_, e) => { e.Handled = true; click(); };
            return b;
        }
        void Add(Panel parent, FrameworkElement element, double gap = 10)
        {
            element.Margin = new Thickness(0,gap,0,0);
            parent.Children.Add(element);
        }
        void Go(int index)
        {
            page = index;
            Draw();
        }
        void Complete()
        {
            done[page] = true;
            Draw();
        }
        void Draw()
        {
            bool small = page < 0 || page == steps.Length;
            var shell = new DockPanel { Width = small ? 426 : 900, LastChildFill = true };
            var frame = PanelBox(shell, glass, 22, 19);
            frame.BorderThickness = new Thickness(1);
            frame.BorderBrush = ChatTheme.BorderStrong;
            view.Child = frame;
            var header = new DockPanel();
            DockPanel.SetDock(header, Dock.Top);
            shell.Children.Add(header);
            var exit = Act("×", dialog.Close);
            exit.Background = Brushes.Transparent;
            exit.FontSize = 21;
            exit.ToolTip = "Eğitimi kapat (Esc)";
            System.Windows.Automation.AutomationProperties.SetName(exit, "Eğitimi kapat");
            DockPanel.SetDock(exit, Dock.Right);
            header.Children.Add(exit);
            header.Children.Add(Label("CHAT    /    EĞİTİM MODU", 12, ink, true));
            if (small)
            {
                bool start = page < 0;
                var intro = new StackPanel();
                shell.Children.Add(intro);
                var emblem = PanelBox(Label(start ? "CHAT" : "✓", 19, ChatTheme.AccentForeground, true), accent, 15, 17);
                emblem.HorizontalAlignment = HorizontalAlignment.Left;
                Add(intro, emblem, 16);
                Add(intro, Label(start ? "CHAT’e hoş geldin!" : "Hazırsın!", 26, null, true), 18);
                Add(intro, Label(start ? "Sohbeti, dosya paylaşımını ve ekran izinlerini adım adım keşfet."
                    : "İstediğin zaman Ayarlar → Hakkında bölümünden bu turu yeniden açabilirsin.", 15, ChatTheme.TextMuted));
                Add(intro, Label("Örnekler kimseye gönderilmez ve kaydedilmez.", 13, ink), 16);
                if (start)
                {
                    Add(intro, Act("Turu başlat", () => Go(0), true), 23);
                    Add(intro, Act("Şimdilik atla", dialog.Close), 7);
                }
                else
                {
                    Add(intro, Act("Sohbete dön", dialog.Close, true), 23);
                    Add(intro, Act("Geri", () => Go(steps.Length - 1)), 7);
                }
                return;
            }

            var progress = new UniformGrid { Rows = 1, Columns = steps.Length, Margin = new Thickness(0,8,0,18) };
            for (int i = 0; i < steps.Length; i++)
                progress.Children.Add(new Border { Background = i <= page ? accent : ChatTheme.BorderStrong,
                    Height = 4, CornerRadius = new CornerRadius(2), Margin = new Thickness(0,0,4,0) });
            DockPanel.SetDock(progress, Dock.Top);
            shell.Children.Add(progress);
            var footer = new DockPanel { Margin = new Thickness(0,16,0,0) };
            DockPanel.SetDock(footer, Dock.Bottom);
            shell.Children.Add(footer);
            var next = Act(page == steps.Length - 1 ? "Bitir" : "İleri  →", () => Go(page + 1), true);
            next.MinWidth = 94;
            DockPanel.SetDock(next, Dock.Right);
            footer.Children.Add(next);
            var back = Act("Geri", () => Go(page - 1));
            back.IsEnabled = page > 0;
            back.Margin = new Thickness(0,4,10,4);
            DockPanel.SetDock(back, Dock.Right);
            footer.Children.Add(back);
            footer.Children.Add(Label("Simülasyon  •  Gerçek mesaj, dosya veya ekran paylaşılmaz.", 13, ChatTheme.TextMuted));
            var area = new DockPanel { Height = 348 };
            shell.Children.Add(area);
            var guide = new StackPanel { Width = 235, Margin = new Thickness(24,16,0,0) };
            DockPanel.SetDock(guide, Dock.Right);
            area.Children.Add(guide);
            var step = steps[page];
            guide.Children.Add(Label($"ADIM  {page+1} / {steps.Length}", 12, ink, true));
            Add(guide, Label(step.Title, 23, null, true), 12);
            Add(guide, Label(step.Hint, 15, ChatTheme.TextMuted), 13);
            var tip = PanelBox(Label(done[page] ? "✓  Tamamlandı" : step.Action, 14, ChatTheme.Text, true), soft);
            tip.BorderBrush = accent;
            tip.BorderThickness = new Thickness(2,0,0,0);
            var callout = new DockPanel();
            callout.Children.Add(new Polygon { Points = new PointCollection { new Point(9,0), new Point(0,8), new Point(9,16) },
                Fill = accent, VerticalAlignment = VerticalAlignment.Center });
            callout.Children.Add(tip);
            Add(guide, callout, 20);
            var stage = new DockPanel();
            area.Children.Add(PanelBox(stage, ChatTheme.WindowBg, 12, 14));
            bool dm = page is 5 or 6 || (page == 0 && direct);
            var sidebar = new StackPanel { Width = 145 };
            var left = PanelBox(sidebar, ChatTheme.PanelBg, 10);
            DockPanel.SetDock(left, Dock.Left);
            stage.Children.Add(left);
            if (page == 0) sidebar.Children.Add(Act("CHAT", () => { direct = !direct; Complete(); }, true));
            else sidebar.Children.Add(Label("CHAT", 18, null, true));
            Add(sidebar, Label(dm ? "ÖZEL MESAJLAR" : "ODALAR", 11, ChatTheme.TextMuted, true), 18);
            if (dm)
            {
                Add(sidebar, Label("Kendime notlar", 13, page == 6 ? ink : null));
                if (page == 5) Add(sidebar, Act("Deniz", Complete, !done[5]));
                else Add(sidebar, Label("●  Deniz", 13));
            }
            else
            {
                Add(sidebar, Label("#  Genel Sohbet", 13, ink, true));
                if (page == 4)
                {
                    Add(sidebar, Act("+  Oda oluştur", () => { room = true; Draw(); }, !room));
                    if (room) Add(sidebar, Act("#  Atölye", Complete, true));
                }
            }
            Add(sidebar, Label("ÖRNEK PROFİL", 11, ChatTheme.TextMuted, true), 56);
            var badge = Label(avatar, 16, ChatTheme.ContrastForeground(chosen), true);
            badge.HorizontalAlignment = HorizontalAlignment.Center;
            var chip = PanelBox(badge, chosen, 7, 22);
            chip.Width = chip.Height = 40;
            chip.HorizontalAlignment = HorizontalAlignment.Left;
            Add(sidebar, chip);
            var content = new StackPanel { Margin = new Thickness(15,6,6,6) };
            stage.Children.Add(new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
            content.Children.Add(Label(page switch { 5 => done[5] ? "Deniz" : "Özel mesajlar", 6 => "Kendime notlar",
                7 => "Ekran paylaşımı", 8 => "Profil ve görünüm", 9 => "Sohbette ara",
                4 when done[4] => "#  Atölye", 0 when direct => "Özel mesajlar", _ => "#  Genel Sohbet" }, 17, null, true));
            void Say(string text, bool mine = false)
            {
                var line = Label(text, 14);
                line.MaxWidth = 276;
                var bubble = PanelBox(line, mine ? soft : ChatTheme.CardBg, 11);
                bubble.HorizontalAlignment = mine ? HorizontalAlignment.Right : HorizontalAlignment.Left;
                Add(content, bubble, 12);
            }
            TextBox Input(string hint)
            {
                var box = new TextBox { Background = ChatTheme.InputBg, Foreground = ChatTheme.Text, CaretBrush = ChatTheme.Text,
                    BorderBrush = accent, Padding = new Thickness(9), MaxLength = 80, MinHeight = 38,
                    VerticalContentAlignment = VerticalAlignment.Center, ToolTip = hint, AllowDrop = false };
                System.Windows.Automation.AutomationProperties.SetName(box, hint);
                Add(content, box, 14);
                return box;
            }
            switch (page)
            {
                case 0:
                    Say(direct ? "Deniz ile özel sohbet açabilirsin." : "Deniz   •   Hoş geldin! Burası genel sohbet.");
                    Say("Burada rahatça pratik yapabilirsin.");
                    break;
                case 1:
                case 6:
                    bool writingNote = page == 6;
                    if (!writingNote) Say("Deniz   •   Merhaba! Nasılsın?");
                    if (done[page])
                    {
                        Say(writingNote ? note : message, true);
                        if (!writingNote) Say("Deniz   •   Mesajını aldım, teşekkürler!");
                        break;
                    }
                    var input = Input(writingNote ? "Not yaz" : "Mesaj yaz");
                    void Send()
                    {
                        if (string.IsNullOrWhiteSpace(input.Text)) return;
                        if (writingNote) note = input.Text.Trim(); else message = input.Text.Trim();
                        Complete();
                    }
                    var send = Act(writingNote ? "Kaydet" : "Gönder", Send, true);
                    send.IsEnabled = false;
                    input.TextChanged += (_, _) => send.IsEnabled = !string.IsNullOrWhiteSpace(input.Text);
                    input.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Send(); } };
                    Add(content, send);
                    break;
                case 2:
                    Say("Deniz   •   Planı birlikte inceleyelim mi?");
                    var actions = new StackPanel { Orientation = Orientation.Horizontal };
                    actions.Children.Add(Act("↩  Yanıtla", () => { replied = true; Complete(); }, true));
                    var reaction = Act(reacted ? "👍  2" : "👍  1", () => { reacted = !reacted; Complete(); });
                    reaction.Margin = new Thickness(8,4,0,4);
                    actions.Children.Add(reaction);
                    Add(content, actions);
                    if (replied) Say("↳ Deniz  •  Planı birlikte inceleyelim mi?\nEvet, hazırım!", true);
                    break;
                case 3:
                    if (attached) Say("Plan.pdf   •   120 KB", done[3]);
                    if (!done[3]) Add(content, attached ? Act("Gönder", Complete, true) :
                        Act("+  Örnek dosya ekle", () => { attached = true; Draw(); }, true), 18);
                    break;
                case 4:
                    Say(done[4] ? "Atölye odasına katıldın." : room ? "Oda hazır. Soldan Atölye’yi seç." : "Yeni odanın adı: Atölye");
                    break;
                case 5:
                    Say(done[5] ? "Deniz   •   Merhaba! Bu konuşma ikimize özel." : "Özel sohbet için bir kişi seç.");
                    break;
                case 7:
                    if (!preview) Add(content, Act("Önizlemeyi aç", () => { preview = true; Draw(); }, true), 18);
                    else
                    {
                        var mock = new StackPanel();
                        mock.Children.Add(Label("Örnek ekran   /   Proje planı", 13, ink, true));
                        foreach (var width in new[] { 185, 98, 148 })
                            Add(mock, new Border { Background = accent, Height = 6, Width = width, HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = new CornerRadius(3) });
                        Add(content, PanelBox(mock, soft));
                        if (done[7]) Say(permission);
                        else
                        {
                            Say("Deniz kontrol istiyor. İzin verilsin mi?");
                            Add(content, Act("Reddet", () => { permission = "Kontrol sende kaldı."; Complete(); }));
                            Add(content, Act("Örnek izin ver", () => { permission = "İzin adımını denedin. Gerçek erişim verilmedi."; Complete(); }));
                        }
                    }
                    break;
                case 8:
                    Add(content, Label("Örnek profil", 13, ChatTheme.TextMuted), 18);
                    Add(content, Act("Avatarı değiştir", () => { avatar = avatar == "S" ? "★" : "S"; Complete(); }));
                    Add(content, Label("Profil rengi", 13, ChatTheme.TextMuted));
                    var palette = new UniformGrid { Columns = 4 };
                    foreach (var preset in ThemeLibrary.Presets)
                    {
                        var color = ChatTheme.Make(preset.AccentHex);
                        var pick = Act("●", () => { chosen = color; Complete(); });
                        pick.Background = color;
                        pick.Foreground = ChatTheme.ContrastForeground(color);
                        pick.ToolTip = preset.Name;
                        System.Windows.Automation.AutomationProperties.SetName(pick, preset.Name);
                        pick.Margin = new Thickness(3);
                        palette.Children.Add(pick);
                    }
                    Add(content, palette);
                    break;
                case 9:
                    var query = Input("Sohbette ara");
                    string[] examples = { "Deniz   •   Yeni plan hazır.", "Ece   •   Görseli ekledim." };
                    var results = new StackPanel();
                    Add(content, results);
                    void Search()
                    {
                        results.Children.Clear();
                        foreach (string sample in examples.Where(t => t.Contains(query.Text.Trim(), StringComparison.CurrentCultureIgnoreCase)))
                            Add(results, PanelBox(Label(sample), ChatTheme.CardBg, 10));
                        if (results.Children.Count == 0) Add(results, Label("Sonuç bulunamadı."));
                        if (query.Text.Contains("plan", StringComparison.OrdinalIgnoreCase))
                        {
                            done[9] = true;
                            tip.Child = Label("✓  Planı buldun!", 14, ChatTheme.Text, true);
                        }
                    }
                    query.TextChanged += (_, _) => Search();
                    Search();
                    break;
            }
            if (!AppSettings.Current.ReduceMotion && SystemParameters.ClientAreaAnimation)
                area.BeginAnimation(OpacityProperty, new DoubleAnimation(.68, 1, TimeSpan.FromMilliseconds(150)));
        }
        Draw();
        ShowOverBlurredContent(dialog, SettingsLayer.IsVisible ? SettingsLayer : WindowLayer);
    }

    private void AttachQuickMessageActions(ChatSession session, Grid host, ListBox list)
    {
        // One floating strip per chat, outside the recycled message templates.
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        var strip = new Border
        {
            Child = buttons, Padding = new Thickness(3), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(11), VerticalAlignment = VerticalAlignment.Top,
            HorizontalAlignment = HorizontalAlignment.Left, Visibility = Visibility.Collapsed
        };
        strip.SetResourceReference(Border.BackgroundProperty, "ChatToolsSurface");
        strip.SetResourceReference(Border.BorderBrushProperty, "FileCardBorderBrush");
        Grid.SetRow(strip, 1);
        Panel.SetZIndex(strip, 2);
        host.Children.Add(strip);
        Border? target = null;
        ChatMessage? message = null;
        var leave = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
        void Hide()
        {
            leave.Stop();
            target = null;
            message = null;
            strip.Visibility = Visibility.Collapsed;
        }
        void Defer()
        {
            if (target != null && !leave.IsEnabled) leave.Start();
        }
        leave.Tick += (_, _) => { leave.Stop(); if (!strip.IsMouseOver && target?.IsMouseOver != true) Hide(); };
        Button Add(string name, string geometry, Action<Border, ChatMessage> action)
        {
            var b = new Button { Content = RoomIcon(geometry, 16, "LeftTextBrush"), ToolTip = name,
                Width = 32, Height = 30, Style = ControlStyles.RoundedButtonStyle(7), BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand, Padding = new Thickness(0), Background = Brushes.Transparent };
            System.Windows.Automation.AutomationProperties.SetName(b, name);
            b.MouseEnter += (_, _) => b.SetResourceReference(Control.BackgroundProperty, "LeftItemSelectedBrush");
            b.MouseLeave += (_, _) => b.Background = Brushes.Transparent;
            b.Click += (_, e) =>
            {
                e.Handled = true;
                var row = target;
                var m = message;
                Hide();
                if (row != null && m != null && row.DataContext == m && session.Messages.Contains(m)) action(row, m);
            };
            buttons.Children.Add(b);
            return b;
        }
        Add("Yanıtla", "M10,4 L2,11 L10,18 V14 C16,14 19,15 22,20 C22,12 19,8 10,8 Z",
            (_, m) => SetReplyTarget(session, CreateReplyReference(m)));
        Add("Tepki ekle", "M21,11 A10,10 0 1 1 1,11 A10,10 0 1 1 21,11 M7,8 V9 M15,8 V9 M6,13 Q11,20 16,13",
            (row, m) => OpenEmojiPopup(row, emoji => _ = ToggleReactionAsync(session, m, emoji)));
        var copy = Add("Kopyala", "M8,8 H21 V21 H8 Z M3,15 H1 V1 H15 V3",
            (_, m) => TrySetClipboard(m.IsFileCard ? m.FileName ?? "" : m.IsCode ? m.CodeText : m.Text));
        strip.MouseEnter += (_, _) => leave.Stop();
        strip.MouseLeave += (_, _) => Defer();
        list.MouseLeave += (_, _) => Defer();
        list.Unloaded += (_, _) => Hide();
        list.PreviewMouseDown += (_, _) => Hide();
        list.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, _) => Hide()));
        session.Messages.CollectionChanged += (_, _) => Hide();
        list.PreviewMouseMove += (_, e) =>
        {
            if (!AppSettings.Current.QuickMessageActions || e.LeftButton != MouseButtonState.Released ||
                e.RightButton != MouseButtonState.Released) { Hide(); return; }
            DependencyObject? item = e.OriginalSource as DependencyObject;
            while (item != null && item != list && item is not Border { Tag: "chat-action-target" or "chat-bubble" })
                item = item is Visual ? VisualTreeHelper.GetParent(item) : LogicalTreeHelper.GetParent(item);
            if (item is not Border row || row.DataContext is not ChatMessage { IsSystem: false } m)
            {
                Defer();
                return;
            }
            // Crossing the outer padding must not retarget the menu to the first attachment.
            if (row.Tag is "chat-bubble" && m.HasGroupedParts)
            {
                if (target != null && message != null && m.BatchParts.Contains(message) && row.IsAncestorOf(target))
                    leave.Stop();
                else
                    Defer();
                return;
            }
            leave.Stop();
            if (target == row && message == m) return;
            target = row;
            message = m;
            var point = row.TranslatePoint(new Point(), host);
            double y = point.Y - host.RowDefinitions[0].ActualHeight;
            bool imageCard = m.IsFileCard && (IsPreviewImageFile(m.FileName) || m.HasImageGallery);
            copy.Visibility = imageCard ? Visibility.Collapsed : Visibility.Visible;
            double width = imageCard ? 72 : 104;
            const double height = 38;
            double x = m.IsMine ? point.X - width - 3 : point.X + row.ActualWidth + 3;
            if (x < 0 || x + width > host.ActualWidth)
            {
                x = m.IsMine ? point.X : point.X + row.ActualWidth - width;
                y = y >= height ? y - height : y + row.ActualHeight;
            }
            double bottom = host.RowDefinitions[1].ActualHeight - height;
            if (bottom < 0 || host.ActualWidth < width) { Hide(); return; }
            strip.Margin = new Thickness(Math.Clamp(x, 0, host.ActualWidth - width), Math.Clamp(y, 0, bottom), 0, 0);
            copy.ToolTip = m.IsFileCard ? "Dosya adını kopyala" : m.IsCode ? "Kodu kopyala" : "Mesajı kopyala";
            strip.Visibility = Visibility.Visible;
        };
    }

    private static IEnumerable<ChatMessage> SearchChat(ChatSession session, string query, int filter)
    {
        var comparison = CultureInfo.GetCultureInfo("tr-TR").CompareInfo;
        bool Match(string? part) => !string.IsNullOrEmpty(part) &&
            (part.Contains(query, StringComparison.OrdinalIgnoreCase) ||
             comparison.IndexOf(part, query, CompareOptions.IgnoreCase) >= 0);
        for (int i = session.Messages.Count - 1; i >= 0; i--)
        {
            var m = session.Messages[i];
            if (m.IsSystem) continue;
            bool include = filter switch
            {
                1 => m.IsFileCard && IsPreviewImageFile(m.FileName),
                2 => m.IsFileCard,
                3 => m.IsCode,
                _ => true
            };
            if (include && (query.Length == 0 || Match(m.Name) || Match(m.Text) || Match(m.FileName) || Match(m.CodeText)))
                yield return m;
        }
    }

    private void AttachChatSearch(ChatSession session, Grid host, Border header)
    {
        Button Icon(string geometry, string name)
        {
            var button = new Button
            {
                Content = RoomIcon(geometry, 16, "LeftTextBrush"), ToolTip = name, Width = 34, Height = 34,
                Style = ControlStyles.RoundedButtonStyle(9), BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand, Padding = new Thickness(0), Margin = new Thickness(6, 0, 0, 0)
            };
            button.SetResourceReference(Control.BackgroundProperty, "LeftItemHoverBrush");
            System.Windows.Automation.AutomationProperties.SetName(button, name);
            return button;
        }
        var open = Icon("M15,15 L21,21 M17,9.5 A7.5,7.5 0 1 1 2,9.5 A7.5,7.5 0 1 1 17,9.5", "Sohbette ara (Ctrl+F)");
        var oldHeader = header.Child;
        header.Child = null;
        var dock = new DockPanel();
        DockPanel.SetDock(open, Dock.Right);
        dock.Children.Add(open);
        if (session.TargetPeerId != null && session.TargetPeerId != myId)
        {
            var share = Icon(RoomShareGeometry, "Ekran paylaş");
            share.Width = double.NaN;
            share.Padding = new Thickness(10, 0, 10, 0);
            session.PrivateShareButton = share;
            RefreshPrivateAction(session);
            share.Click += async (_, _) => await InvitePrivateAsync(session);
            DockPanel.SetDock(share, Dock.Right);
            dock.Children.Add(share);
        }
        dock.Children.Add(oldHeader);
        header.Child = dock;

        var panel = new Border
        {
            Width = 422, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Stretch,
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14), Padding = new Thickness(14),
            Margin = new Thickness(10), Visibility = Visibility.Collapsed
        };
        panel.SetResourceReference(Border.BackgroundProperty, "ChatFloatingSurface");
        panel.SetResourceReference(Border.BorderBrushProperty, "FileCardBorderBrush");
        Grid.SetRow(panel, 1);
        Grid.SetColumnSpan(panel, 2);
        Panel.SetZIndex(panel, 10);
        host.Children.Add(panel);
        var body = new DockPanel();
        panel.Child = body;
        void Top(FrameworkElement element) { DockPanel.SetDock(element, Dock.Top); body.Children.Add(element); }
        var close = Icon("M2,2 L16,16 M16,2 L2,16", "Aramayı kapat (Esc)");
        var line = new DockPanel();
        DockPanel.SetDock(close, Dock.Right);
        line.Children.Add(close);
        var input = new TextBox
        {
            Style = ControlStyles.TextBoxStyle(), FontSize = 14, Height = 36,
            Padding = new Thickness(9, 4, 9, 4), VerticalContentAlignment = VerticalAlignment.Center
        };
        input.SetResourceReference(Control.BackgroundProperty, "ComposerBackgroundBrush");
        input.SetResourceReference(Control.ForegroundProperty, "LeftTextBrush");
        input.SetResourceReference(TextBox.CaretBrushProperty, "LeftTextBrush");
        input.SetResourceReference(Control.BorderBrushProperty, "FileCardBorderBrush");
        System.Windows.Automation.AutomationProperties.SetName(input, "Mesaj, kişi veya dosya ara");
        var field = new Grid();
        field.Children.Add(input);
        var placeholder = new TextBlock { Text = "Mesaj, kişi veya dosya ara", Margin = new Thickness(12, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        placeholder.SetResourceReference(TextBlock.ForegroundProperty, "LeftMutedBrush");
        field.Children.Add(placeholder);
        line.Children.Add(field);
        Top(line);
        var tabs = new WrapPanel { Margin = new Thickness(0, 10, 0, 8) };
        Top(tabs);
        var count = new TextBlock { FontSize = 12, Margin = new Thickness(3, 0, 0, 8) };
        count.SetResourceReference(TextBlock.ForegroundProperty, "LeftMutedBrush");
        Top(count);
        var results = new StackPanel();
        var scroll = new ScrollViewer { Content = results, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        body.Children.Add(scroll);
        int mode = 0;
        var delay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
        void Hide()
        {
            delay.Stop();
            panel.Visibility = Visibility.Collapsed;
            results.Children.Clear();
            if (session.InputBox.IsVisible) session.InputBox.Focus();
        }
        void Go(ChatMessage message)
        {
            Hide();
            if (session.Messages.Contains(message)) JumpToReply(session, CreateReplyReference(message));
        }
        void Render()
        {
            delay.Stop();
            if (!panel.IsVisible) return;
            var matches = SearchChat(session, input.Text.Trim(), mode).ToList();
            count.Text = matches.Count == 0 ? "Sonuç bulunamadı"
                : $"{matches.Count} sonuç";
            results.Children.Clear();
            scroll.ScrollToTop();
            int index = 0;
            void More()
            {
                int stop = Math.Min(matches.Count, index + 20);
                for (; index < stop; index++)
                {
                    var m = matches[index];
                    var row = new DockPanel();
                    if (m.ImagePreview is { } source)
                    {
                        var preview = new Image { Source = source, Width = 60, Height = 46, Stretch = Stretch.Uniform,
                            Margin = new Thickness(0, 0, 10, 0), DataContext = m, ToolTip = "Görseli büyüt" };
                        preview.PreviewMouseLeftButtonDown += (_, e) => e.Handled = true;
                        preview.MouseLeftButtonUp += OpenChatImagePreview;
                        row.Children.Add(preview);
                    }
                    var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                    var author = new TextBlock { Text = $"{m.Name}   ·   {m.Time}", FontWeight = FontWeights.SemiBold,
                        FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis };
                    author.SetResourceReference(TextBlock.ForegroundProperty, "AccentTextBrush");
                    text.Children.Add(author);
                    string value = m.IsFileCard ? m.FileName ?? "" : m.IsCode ? m.CodeText : m.Text;
                    int hit = value.IndexOf(input.Text.Trim(), StringComparison.OrdinalIgnoreCase);
                    int start = Math.Max(0, hit - 22);
                    if (start > 0 && char.IsLowSurrogate(value[start])) start--;
                    var snippet = new TextBlock { Text = (start > 0 ? "…" : "") + LimitPreview(value.Substring(start, Math.Min(140, value.Length - start)), 141),
                        TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 13, Margin = new Thickness(0, 4, 0, 0) };
                    snippet.SetResourceReference(TextBlock.ForegroundProperty, "LeftTextBrush");
                    text.Children.Add(snippet);
                    row.Children.Add(text);
                    var item = new Button { Content = row, Style = ControlStyles.RoundedButtonStyle(9), Cursor = Cursors.Hand,
                        HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(10, 9, 10, 9),
                        BorderThickness = new Thickness(0), Margin = new Thickness(0, 0, 4, 6), ToolTip = "Mesaja git" };
                    item.SetResourceReference(Control.BackgroundProperty, "FileCardBackgroundBrush");
                    item.Click += (_, _) => Go(m);
                    results.Children.Add(item);
                }
                if (index < matches.Count)
                {
                    var more = AccessoryButton("Daha fazla göster", "Sonraki sonuçlar");
                    more.Click += (_, _) => { results.Children.Remove(more); More(); };
                    results.Children.Add(more);
                }
            }
            More();
        }
        void Schedule()
        {
            if (!panel.IsVisible) return;
            delay.Stop();
            delay.Start();
        }
        delay.Tick += (_, _) => Render();
        session.Messages.CollectionChanged += (_, change) =>
        {
            if (change.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Reset && session.Messages.Count == 0)
            {
                panel.Visibility = Visibility.Collapsed;
                delay.Stop();
                input.Clear();
                results.Children.Clear();
                return;
            }
            Schedule();
        };
        input.TextChanged += (_, _) =>
        {
            placeholder.Visibility = input.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            Schedule();
        };
        void Filter(int selected)
        {
            mode = selected;
            for (int i = 0; i < tabs.Children.Count; i++)
            {
                var tab = (Button)tabs.Children[i];
                tab.SetResourceReference(Control.BackgroundProperty, i == mode ? "AccentBrushRes" : "FileCardBackgroundBrush");
                tab.SetResourceReference(Control.ForegroundProperty, i == mode ? "AccentForegroundBrush" : "LeftTextBrush");
            }
            Render();
        }
        foreach (var title in new[] { "Tümü", "Görseller", "Dosyalar", "Kod" })
        {
            int id = tabs.Children.Count;
            var tab = new Button { Content = title, FontSize = 12, Height = 30, Padding = new Thickness(10, 0, 10, 0),
                Margin = new Thickness(0, 0, 4, 4), BorderThickness = new Thickness(0),
                Style = ControlStyles.RoundedButtonStyle(8), Cursor = Cursors.Hand };
            tab.Click += (_, _) => Filter(id);
            tabs.Children.Add(tab);
        }
        void Show(int selected)
        {
            panel.Visibility = Visibility.Visible;
            input.Clear();
            Filter(selected);
            input.Focus();
        }
        session.OpenSearch = () => Show(0);
        open.Click += (_, _) => Show(0);
        close.Click += (_, _) => Hide();
        host.Unloaded += (_, _) => { delay.Stop(); panel.Visibility = Visibility.Collapsed; results.Children.Clear(); };
        host.PreviewKeyDown += (_, e) =>
        {
            if (!panel.IsVisible) return;
            if (e.Key == Key.Escape) { e.Handled = true; Hide(); }
            else if (e.Key == Key.Enter && input.IsKeyboardFocusWithin)
            {
                e.Handled = true;
                Render();
                if (results.Children.Count > 0 && results.Children[0] is Button first)
                    first.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
        };
    }

    private static void AttachChatNavigation(ChatSession session, Grid host, ListBox list)
    {
        var overlay = new Grid
        {
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
            Visibility = Visibility.Collapsed
        };
        var jump = new Button
        {
            Content = RoomIcon("M4,8 L10,14 L16,8 M10,2 V14", 16, "LeftTextBrush"),
            Width = 36, Height = 36, Padding = new Thickness(0),
            Margin = new Thickness(0, 6, 5, 0),
            Style = ControlStyles.RoundedButtonStyle(18), BorderThickness = new Thickness(1),
            Cursor = Cursors.Hand, ToolTip = "En alta dön"
        };
        jump.SetResourceReference(Control.BackgroundProperty, "ChatFloatingSurface");
        jump.SetResourceReference(Control.BorderBrushProperty, "SurfaceBorderBrush");
        System.Windows.Automation.AutomationProperties.SetName(jump, "En alta dön");
        overlay.Children.Add(jump);
        var label = new TextBlock
        {
            FontSize = 10, FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center
        };
        label.SetResourceReference(TextBlock.ForegroundProperty, "AccentForegroundBrush");
        var badge = new Border
        {
            MinWidth = 17, Height = 17, Padding = new Thickness(3, 0, 3, 0),
            CornerRadius = new CornerRadius(9), Child = label, IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
            Visibility = Visibility.Collapsed
        };
        badge.SetResourceReference(Border.BackgroundProperty, "AccentBrushRes");
        overlay.Children.Add(badge);
        Grid.SetRow(overlay, 1);
        host.Children.Add(overlay);
        bool following = true, queued = false;
        var unseen = new List<ChatMessage>();
        ScrollViewer? scroll = null;

        void Refresh()
        {
            double pendingHeight = session.PendingFiles.Count > 0
                ? Math.Max(84, (session.PendingFilesPanel?.ActualHeight ?? 0) + 12) : 0;
            overlay.Margin = new Thickness(0, 0, 30, 18 + pendingHeight);
            overlay.Visibility = list.IsVisible && !session.IsScreenShareFullscreen && !following
                ? Visibility.Visible : Visibility.Collapsed;
            badge.Visibility = unseen.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            label.Text = unseen.Count > 99 ? "99+" : unseen.Count.ToString();
            jump.ToolTip = unseen.Count == 0 ? "En alta dön" : $"{unseen.Count} yeni mesaj · En alta dön";
        }
        void MarkRead()
        {
            if (unseen.Count > 0) unseen[0].StartsUnread = false;
            unseen.Clear();
            following = true;
            Refresh();
        }
        void Follow()
        {
            if (queued || !following || !list.IsVisible) return;
            queued = true;
            list.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                queued = false;
                if (list.IsVisible && following && list.Items.Count > 0)
                    scroll?.ScrollToBottom();
            }));
        }
        void OnScroll(object sender, ScrollChangedEventArgs e)
        {
            if (e.OriginalSource != scroll || scroll == null || !list.IsVisible || scroll.ViewportHeight <= 0) return;
            double remaining = scroll.ScrollableHeight - scroll.VerticalOffset;
            if (remaining <= 1)
            {
                MarkRead();
                return;
            }
            if (following && (e.ExtentHeightChange != 0 || e.ViewportHeightChange != 0) && e.VerticalChange >= 0)
            {
                Follow();
                return;
            }
            if (e.VerticalChange != 0) following = false;
            Refresh();
        }
        list.Loaded += (_, _) =>
        {
            if (scroll != null) scroll.ScrollChanged -= OnScroll;
            scroll = FindDescendant<ScrollViewer>(list);
            if (scroll != null) scroll.ScrollChanged += OnScroll;
            Refresh();
            Follow();
        };
        list.IsVisibleChanged += (_, _) => { Refresh(); Follow(); };
        session.PendingFiles.CollectionChanged += (_, _) => Refresh();
        if (session.PendingFilesPanel != null)
            session.PendingFilesPanel.SizeChanged += (_, _) => Refresh();
        jump.Click += (_, _) => { MarkRead(); Follow(); };
        session.Messages.CollectionChanged += (_, e) =>
        {
            if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Add || unseen.Count == 0) return;
            unseen[0].StartsUnread = false;
            unseen.RemoveAll(m => !session.DisplayMessages.Contains(m));
            if (unseen.Count > 0) unseen[0].StartsUnread = true;
            Refresh();
        };
        session.OnChatAppend = (message, live) =>
        {
            if (live && message.IsMine) MarkRead();
            if (live && !message.IsMine && !message.IsSystem && !following)
            {
                // A caption and its files share one visible bubble and one count.
                var row = session.DisplayMessages.LastOrDefault(m => m == message || m.BatchParts.Contains(message));
                if (row != null && !unseen.Contains(row))
                {
                    if (unseen.Count == 0) row.StartsUnread = true;
                    unseen.Add(row);
                    Refresh();
                }
            }
            Follow();
        };
    }

    private readonly Dictionary<string, (Border Card, DispatcherTimer Clock)> broadcastCards = new();

    private void ShowBroadcastQuality(ChatSession session, Button anchor)
    {
        var menu = CreateDarkContextMenu();
        foreach (var level in Enum.GetValues<ScreenShareQuality>())
        {
            string name = level switch { ScreenShareQuality.Dusuk => "Veri tasarrufu", ScreenShareQuality.Orta => "Dengeli", _ => "Kaliteli" };
            var option = DarkMenuItem((level == session.BroadcastQuality ? "✓  " : "    ") + name);
            option.Click += (_, _) => { session.BroadcastQuality = level; session.SlowUntil = 0; };
            menu.Items.Add(option);
        }
        menu.PlacementTarget = anchor;
        menu.Placement = PlacementMode.Top;
        menu.IsOpen = true;
    }

    private void AddBroadcastCard(ChatSession session, Button shareButton)
    {
        string id = session.PrivateStreamId ?? session.RoomId;
        bool direct = session.PrivateStreamId != null;
        var content = new StackPanel();
        var card = new Border
        {
            Child = content, CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1),
            Padding = new Thickness(10), Margin = new Thickness(0,6,0,0)
        };
        card.SetResourceReference(Border.BackgroundProperty, "ChatFloatingSurface");
        card.SetResourceReference(Border.BorderBrushProperty, "SurfaceBorderBrush");
        var header = new DockPanel();
        var live = new TextBlock { Text = direct ? "●  ÖZEL" : "●  CANLI", FontSize = 10.5, FontWeight = FontWeights.Bold,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0,0,8,0) };
        live.SetResourceReference(TextBlock.ForegroundProperty, "RoomDangerForegroundBrush");
        header.Children.Add(live);
        var room = new TextBlock { Text = direct ? session.Title : knownRooms.TryGetValue(id,out var info) ? info.Name : session.Title,
            FontSize = 13, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        room.SetResourceReference(TextBlock.ForegroundProperty, "LeftTextBrush");
        header.Children.Add(room);
        content.Children.Add(header);
        var stats = new TextBlock { FontSize = 11.5, Margin = new Thickness(0,4,0,9) };
        stats.SetResourceReference(TextBlock.ForegroundProperty, "LeftMutedBrush");
        content.Children.Add(stats);
        var tools = new UniformGrid { Rows = 1, Columns = 4 };
        content.Children.Add(tools);
        Button Tool(string shape, string name, bool danger = false)
        {
            var b = new Button
            {
                Content = RoomIcon(shape,16,danger ? "RoomDangerForegroundBrush" : "LeftTextBrush"),
                Height = 30, Padding = new Thickness(0), Margin = new Thickness(2,0,2,0),
                Style = ControlStyles.RoundedButtonStyle(8), BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand, ToolTip = name
            };
            b.SetResourceReference(Control.BackgroundProperty,danger ? "RoomDangerBackgroundBrush" : "LeftItemHoverBrush");
            System.Windows.Automation.AutomationProperties.SetName(b,name);
            tools.Children.Add(b);
            return b;
        }
        var preview = Tool("M1,12 Q12,-3 23,12 Q12,27 1,12 Z M15,12 A3,3 0 1 1 9,12 A3,3 0 1 1 15,12","Önizleme");
        var quality = Tool("M2,5 H22 M2,12 H22 M2,19 H22 M8,2 V8 M15,9 V15 M9,16 V22","Yayın kalitesi");
        var control = Tool("M4,3 L20,11 L13,13 L11,20 Z M14,14 L20,20","Kontrol ver");
        var stop = Tool(RoomStopGeometry,"Yayını durdur",true);
        long start = Environment.TickCount64;
        void Update()
        {
            var elapsed = TimeSpan.FromMilliseconds(Environment.TickCount64-start);
            string time = elapsed.TotalHours >= 1 ? elapsed.ToString(@"hh\:mm\:ss") : elapsed.ToString(@"mm\:ss");
            int viewers = screenReaders.Keys.Count(k => k.Room == id);
            string state = direct ? (viewers > 0 ? "İzleniyor" : "İzleyici bekleniyor") : $"{viewers} izleyici";
            stats.Text = (assistancePaused ? "Yayın duraklatıldı" : state) + "   ·   " + time;
            if (direct && session.TargetPeerId is { } target && peers.TryGetValue(target, out var recipient))
            {
                room.Text = recipient.Name;
                control.IsEnabled = assistance != null || viewers > 0 && !IPAddress.IsLoopback(recipient.Address);
                control.Opacity = control.IsEnabled ? 1 : .5;
                ToolTipService.SetShowOnDisabled(control, true);
                control.ToolTip = assistance != null ? "Yardımı iptal et" : IPAddress.IsLoopback(recipient.Address)
                    ? LocalHelpHint : viewers == 0 ? "İzleyici bağlandığında kontrol verebilirsin." : "Kontrol ver";
            }
            bool watching = session.WatchingPeerId == myId;
            preview.SetResourceReference(Control.BackgroundProperty,watching ? "LeftItemSelectedBrush" : "LeftItemHoverBrush");
            preview.IsEnabled = watching || session.WatchingPeerId == null;
            preview.Opacity = preview.IsEnabled ? 1 : .5;
            ToolTipService.SetShowOnDisabled(preview,true);
            preview.ToolTip = !preview.IsEnabled ? "Önizleme için önce izlediğin yayını kapat." :
                watching ? "Önizlemeyi kapat" : "Önizlemeyi aç";
            if (!direct) control.ToolTip = assistance != null ? "Yardımı iptal et" : "Kontrol ver";
            System.Windows.Automation.AutomationProperties.SetName(control,(string)control.ToolTip);
        }
        preview.Click += (_,_) =>
        {
            if (!shareLifetime.ContainsKey(id) || (session.WatchingPeerId != null && session.WatchingPeerId != myId)) return;
            ChatTabs.SelectedItem = session.Tab;
            if (session.WatchingPeerId == myId) CloseScreenShareViewer(session);
            else OpenScreenShareViewer(session,myId,username);
            Update();
        };
        quality.Click += (_,_) => ShowBroadcastQuality(session,quality);
        control.Click += (_,_) => { if (shareLifetime.ContainsKey(id)) ChooseAssistant(session,control,true); };
        stop.Click += (_,_) =>
        {
            if (!shareLifetime.ContainsKey(id)) return;
            if (direct) EndPrivateStream(session);
            else ToggleMyScreenShareInRoom(session,shareButton);
        };
        var clock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        clock.Tick += (_,_) => Update();
        broadcastCards[id] = (card,clock);
        BroadcastCards.Children.Add(card);
        Update();
        clock.Start();
    }

    private void AttachScreenShareViewer(ChatSession session, Grid tabGrid, ListBox messagesList, StackPanel bottomStack)
    {
        bool roomView = session.RoomId != GeneralRoomId || session.PrivateShareButton != null;
        tabGrid.Children.Remove(messagesList);

        var centerGrid = new Grid();
        centerGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(0, GridUnitType.Pixel) });
        centerGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var viewerBorder = new Border
        {
            Background = ChatTheme.PanelBg2,
            BorderBrush = ChatTheme.BorderStrong,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(0),
            Visibility = Visibility.Collapsed
        };
        Grid.SetRow(viewerBorder, 0);

        var stage = new Grid { Background = Brushes.Black, ClipToBounds = true };
        viewerBorder.Child = stage;
        var screenImage = new Image { Stretch = Stretch.Uniform };
        stage.Children.Add(screenImage);

        Border Surface(UIElement child, HorizontalAlignment x, VerticalAlignment y)
        {
            var surface = new Border
            {
                Child = child, CornerRadius = new CornerRadius(14), Padding = new Thickness(6),
                Margin = new Thickness(12), HorizontalAlignment = x, VerticalAlignment = y,
                BorderThickness = new Thickness(1)
            };
            surface.SetResourceReference(Border.BackgroundProperty, "ChatFloatingSurface");
            surface.SetResourceReference(Border.BorderBrushProperty, "SurfaceBorderBrush");
            stage.Children.Add(surface);
            return surface;
        }

        var connectingText = new TextBlock
        {
            Margin = new Thickness(10, 5, 10, 5), TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center, FontSize = 13
        };
        connectingText.SetResourceReference(TextBlock.ForegroundProperty, "LeftTextBrush");
        var waiting = Surface(connectingText, HorizontalAlignment.Center, VerticalAlignment.Center);
        waiting.SetBinding(VisibilityProperty, new Binding(nameof(Visibility)) { Source = connectingText });

        var head = new DockPanel();
        var live = new TextBlock { Text = "CANLI", FontSize = 10.5, FontWeight = FontWeights.Bold };
        live.SetResourceReference(TextBlock.ForegroundProperty, "RoomDangerForegroundBrush");
        var tag = new Border { Child = live, CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 4, 8, 4) };
        tag.SetResourceReference(Border.BackgroundProperty, "RoomDangerBackgroundBrush");
        head.Children.Add(tag);
        var titleText = new TextBlock
        {
            Margin = new Thickness(9, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center,
            FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 12.5
        };
        titleText.SetResourceReference(TextBlock.ForegroundProperty, "LeftTextBrush");
        head.Children.Add(titleText);
        var heading = Surface(head, HorizontalAlignment.Left, VerticalAlignment.Top);
        var stats = new TextBlock { Margin = new Thickness(7, 3, 7, 3), FontSize = 11.5 };
        stats.SetResourceReference(TextBlock.ForegroundProperty, "LeftMutedBrush");
        session.ScreenStats = stats;
        var metrics = Surface(stats, HorizontalAlignment.Left, VerticalAlignment.Bottom);
        var bar = new StackPanel { Orientation = Orientation.Horizontal };
        var controls = Surface(bar, HorizontalAlignment.Center, VerticalAlignment.Bottom);
        controls.Padding = new Thickness(5);
        controls.Margin = new Thickness(6,6,6,12);
        metrics.VerticalAlignment = VerticalAlignment.Top;
        metrics.HorizontalAlignment = HorizontalAlignment.Right;

        void Icon(Button button, string path, string hint)
        {
            button.Content = RoomIcon(path, 16, "LeftTextBrush");
            button.ToolTip = hint;
            System.Windows.Automation.AutomationProperties.SetName(button, hint);
        }
        Button ActionButton(string path, string hint)
        {
            var button = new Button
            {
                Height = 34, Width = 34, Margin = new Thickness(2, 0, 2, 0),
                Padding = new Thickness(0), Cursor = Cursors.Hand, BorderThickness = new Thickness(0),
                Style = ControlStyles.RoundedButtonStyle(10)
            };
            Icon(button, path, hint);
            button.SetResourceReference(Control.BackgroundProperty, "ChatToolsSurface");
            bar.Children.Add(button);
            return button;
        }

        const string expand = "M2,8 V2 H8 M14,2 H20 V8 M20,14 V20 H14 M8,20 H2 V14";
        const string shrink = "M2,8 H8 V2 M14,2 V8 H20 M20,14 H14 V20 M8,20 V14 H2";
        const string detach = "M11,4 H3 V21 H20 V13 M14,3 H21 V10 M21,3 L10,14";
        const string restore = "M11,4 H3 V21 H20 V13 M12,6 V13 H19 M12,13 L22,3";
        var tune = ActionButton("M2,5 H22 M2,12 H22 M2,19 H22 M8,2 V8 M15,9 V15 M9,16 V22", "Yayın kalitesi");
        tune.Click += (_, _) =>
        {
            if (session.WatchingPeerId is not string watching) return;
            if (watching != myId)
            {
                if (peers.TryGetValue(watching, out var peer)) OpenScreenShareViewer(session, watching, peer.Name);
                else ShowScreenStatus(session,"Yayıncı çevrimdışı · Yeniden bağlanılıyor…");
                return;
            }
            ShowBroadcastQuality(session,tune);
        };
        var pin = ActionButton("M9,3 H19 L17,6 V11 L20,14 H5 L8,11 V6 Z M12,14 V22", "Her zaman üstte tut");
        var assist = ActionButton("M4,3 L20,11 L13,13 L11,20 Z M14,14 L20,20", "Uzaktan yardım");
        assist.Click += (_, _) => ChooseAssistant(session, assist);
        var separate = ActionButton(detach, "Ayrı pencereye çıkar");
        var fullscreenBtn = ActionButton(expand, "Tam ekran (F11)");
        var closeBtn = ActionButton("M4,4 L20,20 M20,4 L4,20", "İzlemeyi bırak");
        pin.Visibility = Visibility.Collapsed;
        closeBtn.Click += (_, _) => CloseScreenShareViewer(session);

        var idle = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
        void Reveal()
        {
            if (!stage.IsVisible) return;
            bool owner = session.WatchingPeerId == myId;
            if (!Equals(tune.Tag, owner))
            {
                tune.Tag = owner;
                Icon(tune, owner ? "M2,5 H22 M2,12 H22 M2,19 H22 M8,2 V8 M15,9 V15 M9,16 V22" : "M20,9 A9,9 0 1 0 20,16 M20,3 V10 H13",
                owner ? "Yayın kalitesi" : "Yeniden bağlan");
            }
            string? remoteId = owner ? session.TargetPeerId : session.WatchingPeerId;
            bool sameDevice = remoteId != null && peers.TryGetValue(remoteId, out var remote) && IPAddress.IsLoopback(remote.Address);
            assist.IsEnabled = assistance != null || !sameDevice;
            assist.Opacity = assist.IsEnabled ? 1 : .52;
            ToolTipService.SetShowOnDisabled(assist, true);
            assist.ToolTip = assistance != null ? "Yardımı iptal et" : sameDevice ? LocalHelpHint : owner ? "Kontrol ver" : "Kontrol iste";
            System.Windows.Automation.AutomationProperties.SetName(assist,(string)assist.ToolTip);
            closeBtn.ToolTip = owner ? (roomView ? "Önizlemeyi kapat · Yayın devam eder" : "Yayını durdur") : "İzlemeyi bırak";
            System.Windows.Automation.AutomationProperties.SetName(closeBtn,(string)closeBtn.ToolTip);
            heading.Visibility = controls.Visibility = Visibility.Visible;
            metrics.Visibility = stage.ActualWidth > 510 && stats.Text.Length > 0
                ? Visibility.Visible : Visibility.Hidden;
            stage.Cursor = null;
            idle.Stop();
            idle.Start();
        }
        idle.Tick += (_, _) =>
        {
            if (controls.IsMouseOver || Keyboard.IsKeyDown(Key.Tab)) return;
            idle.Stop();
            heading.Visibility = controls.Visibility = metrics.Visibility = Visibility.Hidden;
            if (session.IsScreenShareFullscreen) stage.Cursor = Cursors.None;
        };
        stats.SizeChanged += (_, _) =>
        {
            if (controls.Visibility == Visibility.Visible)
                metrics.Visibility = stage.ActualWidth > 510 && stats.Text.Length > 0 ? Visibility.Visible : Visibility.Hidden;
        };
        stage.MouseMove += (_, _) => Reveal();
        stage.PreviewKeyDown += (_, _) => Reveal();
        stage.MouseEnter += (_, _) => Reveal();
        stage.IsVisibleChanged += (_, _) =>
        {
            if (stage.IsVisible)
            {
                closeBtn.ToolTip = session.WatchingPeerId == myId ? "Önizlemeyi kapat · Yayın devam eder" : "İzlemeyi bırak";
                Reveal();
            }
            else idle.Stop();
        };
        stage.SizeChanged += (_, _) => Reveal();

        Window? floating = null;
        bool fromPopup = false;
        bool restoreChat = false;
        void SyncActions()
        {
            bool full = session.IsScreenShareFullscreen;
            pin.Visibility = floating != null && !full ? Visibility.Visible : Visibility.Collapsed;
            Icon(separate, floating == null ? detach : restore, floating == null
                ? (roomView ? "Küçük pencerede izle" : "Ayrı pencereye çıkar") : "Sohbete geri yerleştir");
            Icon(fullscreenBtn, full ? shrink : expand, full ? "Tam ekrandan çık (Esc)" : "Tam ekran (F11)");
            pin.SetResourceReference(Control.BackgroundProperty, floating?.Topmost == true ? "LeftItemSelectedBrush" : "ChatToolsSurface");
            pin.ToolTip = floating?.Topmost == true ? "Üstte tutmayı kapat" : "Her zaman üstte tut";
            Reveal();
        }
        void ChangeMode(bool full)
        {
            if (floating == null) return;
            session.IsScreenShareFullscreen = full;
            var w = floating;
            w.WindowState = WindowState.Normal;
            w.WindowStyle = full ? WindowStyle.None : WindowStyle.SingleBorderWindow;
            w.ResizeMode = full ? ResizeMode.NoResize : ResizeMode.CanResize;
            if (full) w.WindowState = WindowState.Maximized;
            SyncActions();
        }
        void ToggleFull()
        {
            if (floating == null) Detach(true);
            else if (session.IsScreenShareFullscreen && !fromPopup) floating.Close();
            else ChangeMode(!session.IsScreenShareFullscreen);
        }
        void Detach(bool full)
        {
            if (floating != null || session.WatchingPeerId == null) return;
            fromPopup = !full;
            bool mini = roomView && !full;
            var origin = PointToScreen(new Point(0,0));
            var dpi = VisualTreeHelper.GetDpi(this);
            var w = new Window
            {
                Title = titleText.Text, Width = mini ? 400 : 520, Height = mini ? 258 : 325, MinWidth = 320, MinHeight = 210, Topmost = mini,
                Background = Brushes.Black, WindowStartupLocation = WindowStartupLocation.Manual,
                Left = origin.X/dpi.DpiScaleX + Math.Max(0, mini ? ActualWidth-424 : (ActualWidth - 520)/2),
                Top = origin.Y/dpi.DpiScaleY + (mini ? 92 : Math.Max(0,(ActualHeight-325)/2))
            };
            ApplyThemeResources(w.Resources);
            void DockBack(object? sender, EventArgs args)
            {
                if (floating != w) return;
                floating = null;
                fullScreenViews.Remove(session);
                session.IsScreenShareFullscreen = false;
                w.Content = null;
                viewerBorder.Child = stage;
                if (session.WatchingPeerId != null)
                {
                    viewerBorder.Visibility = Visibility.Visible;
                    if (!roomView) centerGrid.RowDefinitions[0].Height = new GridLength(1.65, GridUnitType.Star);
                }
                SyncActions();
            }
            w.Closed += DockBack;
            w.PreviewKeyDown += (_, e) =>
            {
                if (e.Key is Key.Escape or Key.F11)
                {
                    e.Handled = true;
                    if (e.IsRepeat) return;
                    if (e.Key == Key.Escape && !session.IsScreenShareFullscreen) w.Close();
                    else ToggleFull();
                }
                else Reveal();
            };
            floating = w;
            fullScreenViews[session] = w;
            viewerBorder.Child = null;
            viewerBorder.Visibility = Visibility.Collapsed;
            if (!roomView) centerGrid.RowDefinitions[0].Height = new GridLength(0);
            try
            {
                w.Content = stage;
                ChangeMode(full);
                w.Show();
            }
            catch (Exception ex)
            {
                DockBack(null, EventArgs.Empty);
                System.Diagnostics.Debug.WriteLine(ex);
            }
        }
        pin.Click += (_, _) =>
        {
            if (floating == null) return;
            floating.Topmost = !floating.Topmost;
            SyncActions();
        };
        separate.Click += (_, _) => { if (floating != null) floating.Close(); else Detach(false); };
        fullscreenBtn.Click += (_, _) => ToggleFull();
        stage.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount != 2 || controls.IsMouseOver) return;
            e.Handled = true;
            ToggleFull();
        };

        messagesList.Margin = new Thickness(20, 10, 20, 16);
        Grid.SetRow(messagesList, 1);

        if (roomView)
        {
            // The stage occupies the message and composer rows. Chat and the member
            // list share the right-hand column, so neither covers the video.
            var stageHost = new Grid();
            stageHost.RowDefinitions.Add(new RowDefinition());
            Grid.SetRow(stageHost,1);
            Grid.SetRowSpan(stageHost,2);
            Panel.SetZIndex(stageHost,4);
            stageHost.Children.Add(viewerBorder);
            tabGrid.Children.Add(stageHost);
            var members = session.RoomMembersPanel!;
            bool focused = false, showChat = false;
            Visibility previousMembers = members.Visibility;
            var chatToggle = new Button
            {
                Content = RoomIcon("M3,3 H21 V16 H11 L6,21 V16 H3 Z M7,9 H8 M11,9 H12 M15,9 H16",16,"LeftTextBrush"),
                Width = 34, Height = 34, Padding = new Thickness(0), Margin = new Thickness(8,0,0,0),
                BorderThickness = new Thickness(0), Style = ControlStyles.RoundedButtonStyle(9),
                Cursor = Cursors.Hand, Visibility = Visibility.Collapsed
            };
            DockPanel.SetDock(chatToggle,Dock.Right);
            if (session.HeaderStack?.Parent is DockPanel headerDock)
                headerDock.Children.Insert(0,chatToggle);

            void LayoutRoom()
            {
                bool docked = viewerBorder.IsVisible && floating == null && session.WatchingPeerId != null;
                bool preview = docked && session.WatchingPeerId == myId;
                bool focus = docked && !preview;
                if (focus != focused)
                {
                    focused = focus;
                    if (focus) previousMembers = members.Visibility;
                    if (!focus) restoreChat = floating != null && showChat;
                    showChat = focus && restoreChat && tabGrid.ActualWidth >= 700;
                    if (focus) restoreChat = false;
                    members.Visibility = focus ? Visibility.Collapsed : previousMembers;
                }
                chatToggle.Visibility = focus ? Visibility.Visible : Visibility.Collapsed;
                chatToggle.ToolTip = showChat ? "Sohbeti gizle" : "Sohbeti göster";
                System.Windows.Automation.AutomationProperties.SetName(chatToggle,(string)chatToggle.ToolTip);
                chatToggle.SetResourceReference(Control.BackgroundProperty,showChat ? "LeftItemSelectedBrush" : "LeftItemHoverBrush");
                int column = focus && showChat ? 1 : 0;
                Grid.SetColumn(centerGrid,column);
                Grid.SetColumn(bottomStack,column);
                Grid.SetColumnSpan(bottomStack, focus ? 1 : 2);
                double panelWidth = Math.Clamp(tabGrid.ActualWidth*.36,342,440);
                centerGrid.Width = bottomStack.Width = focus && showChat ? panelWidth : double.NaN;
                centerGrid.Visibility = bottomStack.Visibility = focus && !showChat ? Visibility.Collapsed : Visibility.Visible;
                stageHost.HorizontalAlignment = preview ? HorizontalAlignment.Right : HorizontalAlignment.Stretch;
                stageHost.VerticalAlignment = preview ? VerticalAlignment.Top : VerticalAlignment.Stretch;
                stageHost.Width = preview ? Math.Clamp(tabGrid.ActualWidth*.40,260,368) : double.NaN;
                stageHost.Height = preview ? stageHost.Width*9/16 : double.NaN;
                stageHost.Margin = preview ? new Thickness(12) : new Thickness(0);
                Grid.SetRowSpan(stageHost,preview ? 1 : 2);
                viewerBorder.BorderThickness = preview ? new Thickness(1) : new Thickness(0);
                if (docked) SyncActions();
            }
            chatToggle.Click += (_,_) =>
            {
                if (!focused) return;
                if (!showChat && tabGrid.ActualWidth < 700)
                {
                    Detach(false);
                    return;
                }
                members.Visibility = Visibility.Collapsed;
                showChat = !showChat;
                LayoutRoom();
                if (showChat) session.InputBox?.Focus();
            };
            members.IsVisibleChanged += (_,_) =>
            {
                if (focused && members.IsVisible && showChat) { showChat = false; LayoutRoom(); }
            };
            viewerBorder.IsVisibleChanged += (_,_) => LayoutRoom();
            tabGrid.SizeChanged += (_,_) =>
            {
                if (!viewerBorder.IsVisible) return;
                if (tabGrid.ActualWidth < 700) showChat = false;
                LayoutRoom();
            };
        }
        else centerGrid.Children.Add(viewerBorder);

        AttachAmbience(centerGrid);
        centerGrid.Children.Add(messagesList);
        var empty = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false, MaxWidth = 300, Margin = new Thickness(20), Visibility = Visibility.Collapsed
        };
        var emptyIcon = new Border
        {
            Width = 56, Height = 56, CornerRadius = new CornerRadius(18),
            HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 13)
        };
        emptyIcon.SetResourceReference(Border.BackgroundProperty, "FileCardBackgroundBrush");
        emptyIcon.Child = RoomIcon("M3,3 H21 V16 H11 L6,21 V16 H3 Z M7,9 H8 M11,9 H12 M15,9 H16", 28, "LeftMutedBrush");
        empty.Children.Add(emptyIcon);
        var emptyTitle = new TextBlock
        {
            Text = "Sohbeti başlat", FontSize = 19, FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center
        };
        emptyTitle.SetResourceReference(TextBlock.ForegroundProperty, "LeftTextBrush");
        empty.Children.Add(emptyTitle);
        var emptyHint = new TextBlock
        {
            Text = "İlk mesajını yaz veya bir dosya paylaş.", FontSize = 13,
            TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 6, 0, 0)
        };
        emptyHint.SetResourceReference(TextBlock.ForegroundProperty, "LeftMutedBrush");
        empty.Children.Add(emptyHint);
        var emptyStyle = new Style(typeof(StackPanel));
        emptyStyle.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Collapsed));
        var showEmpty = new MultiDataTrigger();
        showEmpty.Conditions.Add(new Condition(new Binding("Items.Count") { Source = messagesList }, 0));
        showEmpty.Conditions.Add(new Condition(new Binding(nameof(IsVisible)) { Source = messagesList }, true));
        if (!roomView) showEmpty.Conditions.Add(new Condition(new Binding(nameof(Visibility)) { Source = viewerBorder }, Visibility.Collapsed));
        showEmpty.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Visible));
        emptyStyle.Triggers.Add(showEmpty);
        empty.ClearValue(UIElement.VisibilityProperty);
        empty.Style = emptyStyle;
        Grid.SetRow(empty, 1);
        centerGrid.Children.Add(empty);
        AttachChatNavigation(session, centerGrid, messagesList);
        AttachQuickMessageActions(session, centerGrid, messagesList);

        Grid.SetRow(centerGrid, 1);
        Grid.SetColumn(centerGrid, 0);
        tabGrid.Children.Add(centerGrid);

        session.ScreenSharePanel = viewerBorder;
        session.ScreenShareImage = screenImage;
        session.ScreenShareTitleText = titleText;
        session.ScreenShareFullscreenBtn = fullscreenBtn;
        session.ScreenShareConnectingText = connectingText;

        // Ilk olarak placeholder gizli; sadece uzaktan izlenen ekran icin acilir.
        session.ScreenShareConnectingText.Visibility = Visibility.Collapsed;
    }

    private void OpenScreenShareViewer(ChatSession session, string peerId, string peerName)
    {
        if (session.ScreenSharePanel == null || session.ScreenSharePanel.Parent is not Grid centerGrid)
            return;

        if (session.WatchingPeerId != peerId) session.ScreenSharePanel.Visibility = Visibility.Collapsed;
        if (screenViews.Remove(session, out var oldView)) oldView.Cancel();
        session.WatchingPeerId = peerId;
        if (session.ScreenShareImage != null) session.ScreenShareImage.Source = null;
        if (session.ScreenShareTitleText != null)
            session.ScreenShareTitleText.Text = peerId == myId ? "Ekranını paylaşıyorsun" : $"{peerName} · Ekran paylaşımı";

        if (session.ScreenStats != null) session.ScreenStats.Text = "";

        if (fullScreenViews.TryGetValue(session, out var detached))
            detached.Title = session.ScreenShareTitleText?.Text ?? "Ekran paylaşımı";
        else
        {
            centerGrid.RowDefinitions[0].Height = new GridLength(1.65, GridUnitType.Star);
            session.ScreenSharePanel.Visibility = Visibility.Visible;
        }
        if (session.ScreenShareConnectingText != null)
        {
            session.ScreenShareConnectingText.Text = peerId == myId ? "Ekran hazırlanıyor…" : "Yayına bağlanılıyor…";
            session.ScreenShareConnectingText.Visibility = Visibility.Visible;
        }
        if (peerId != myId)
        {
            var view = new CancellationTokenSource();
            screenViews[session] = view;
            _ = WatchScreenAsync(session, peerId, view);
        }
    }

    private void CloseScreenShareViewer(ChatSession session)
    {
        if (session.ScreenSharePanel == null || session.ScreenSharePanel.Parent is not Grid centerGrid)
            return;

        if (fullScreenViews.TryGetValue(session, out var detached)) detached.Close();

        if (screenViews.Remove(session, out var view)) view.Cancel();
        session.WatchingPeerId = null;
        if (session.ScreenShareImage != null)
            session.ScreenShareImage.Source = null;

        session.ScreenSharePanel.Visibility = Visibility.Collapsed;
        centerGrid.RowDefinitions[0].Height = new GridLength(0, GridUnitType.Pixel);
        RefreshPrivateAction(session);
    }

    private readonly Dictionary<ChatSession, Window> fullScreenViews = new();

    private void SendTypingNotification(ChatSession session)
    {
        if (session == null)
            return;

        var targets = GetTargetPeers(session);
        if (targets.Count == 0)
            return;

        var packet = new NetworkPacket
        {
            Type = "typing",
            Id = myId,
            Name = username,
            RoomId = session.RoomId,
            TargetId = session.TargetPeerId
        };

        foreach (var peer in targets)
            _ = SendTcpPacketAsync(peer, packet);
    }

    private void ShowTypingIndicator(ChatSession? session, string peerId, string peerName)
    {
        if (session == null || session.TypingPanel == null || session.TypingIndicatorText == null)
            return;

        session.TypingPeerId = peerId;
        session.TypingPeerName = peerName;
        session.TypingIndicatorText.Text = $"{peerName} yazıyor...";
        session.TypingPanel.Visibility = Visibility.Visible;

        session.TypingTimer?.Stop();
        session.TypingTimer?.Start();
    }

    private void HideTypingIndicator(ChatSession? session, string peerId)
    {
        if (session == null || session.TypingPanel == null || session.TypingIndicatorText == null)
            return;

        if (!string.Equals(session.TypingPeerId, peerId, StringComparison.OrdinalIgnoreCase))
            return;

        session.TypingTimer?.Stop();
        session.TypingPanel.Visibility = Visibility.Collapsed;
        session.TypingIndicatorText.Text = "";
        session.TypingPeerId = "";
        session.TypingPeerName = "";
    }

    private static Border? FindAncestorWithChatMessage(DependencyObject? element, DependencyObject stopAt)
    {
        while (element != null && !ReferenceEquals(element, stopAt))
        {
            if (element is Border b && b.DataContext is ChatMessage)
                return b;

            element = element is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(element)
                : LogicalTreeHelper.GetParent(element);
        }
        return null;
    }

    private static void TrySetClipboard(string text)
    {
        try { Clipboard.SetText(text); }
        catch { }
    }

    private void SetTransferProgress(ChatSession? session, bool visible, string statusText, double percent)
    {
        if (session == null)
            return;

        double clamped = Math.Clamp(percent, 0, 100);
        Dispatcher.Invoke(() =>
        {
            session.TransferPanel.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            session.TransferLabel.Text = statusText;
            if (session.TransferPercentText != null)
                session.TransferPercentText.Text = $"%{clamped:0}";
            session.TransferBar.Value = clamped;
        });
    }

    // WPF's text renderer ignores the color layers in Segoe UI Emoji. Read the
    // installed font's COLR/CPAL compatibility layers and keep Unicode as the
    // actual message text. No shipped image assets or network access are needed.
    private static GlyphTypeface? colorEmojiFont;
    private static bool colorEmojiFontLoaded;
    private static readonly Dictionary<ushort, (int First, int Count)> colorEmojiBases = new();
    private static readonly Dictionary<int, ushort> colorEmojiVariants = new();
    private static (ushort Glyph, ushort Palette)[] colorEmojiLayers = [];
    private static Color[] colorEmojiPalette = [];
    private static readonly Dictionary<string, DrawingImage?> colorEmojiCache = new();

    private static void LoadColorEmojiFont()
    {
        if (colorEmojiFontLoaded) return;
        colorEmojiFontLoaded = true;
        try
        {
            string path = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "seguiemj.ttf");
            byte[] font = File.ReadAllBytes(path);
            int U16(int p) => BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan(p, 2));
            int U24(int p) => (font[p] << 16) | (font[p + 1] << 8) | font[p + 2];
            int U32(int p) => checked((int)BinaryPrimitives.ReadUInt32BigEndian(font.AsSpan(p, 4)));
            int Table(string tag)
            {
                for (int i = 0; i < U16(4); i++)
                {
                    int p = 12 + i * 16;
                    if (Encoding.ASCII.GetString(font, p, 4) == tag) return U32(p + 8);
                }
                return -1;
            }

            int colr = Table("COLR"), cpal = Table("CPAL");
            if (colr < 0 || cpal < 0 || U16(colr) > 1 || U16(cpal + 4) == 0) return;

            int paletteStart = cpal + U32(cpal + 8) + U16(cpal + 12) * 4;
            colorEmojiPalette = new Color[U16(cpal + 2)];
            for (int i = 0; i < colorEmojiPalette.Length; i++)
            {
                int p = paletteStart + i * 4;
                colorEmojiPalette[i] = Color.FromArgb(font[p + 3], font[p + 2], font[p + 1], font[p]);
            }

            int layersStart = colr + U32(colr + 8);
            colorEmojiLayers = new (ushort, ushort)[U16(colr + 12)];
            for (int i = 0; i < colorEmojiLayers.Length; i++)
            {
                int p = layersStart + i * 4;
                colorEmojiLayers[i] = ((ushort)U16(p), (ushort)U16(p + 2));
            }

            int baseStart = colr + U32(colr + 4);
            for (int i = 0; i < U16(colr + 2); i++)
            {
                int p = baseStart + i * 6;
                int first = U16(p + 2), count = U16(p + 4);
                if (count > 0 && first + count <= colorEmojiLayers.Length)
                    colorEmojiBases[(ushort)U16(p)] = (first, count);
            }

            // cmap format 14 maps text symbols with VS16 to their emoji glyph.
            int cmap = Table("cmap");
            if (cmap >= 0)
            {
                for (int i = 0; i < U16(cmap + 2); i++)
                {
                    int sub = cmap + U32(cmap + 4 + i * 8 + 4);
                    if (U16(sub) != 14) continue;
                    for (int j = 0; j < U32(sub + 6); j++)
                    {
                        int record = sub + 10 + j * 11;
                        if (U24(record) != 0xFE0F) continue;
                        int offset = U32(record + 7);
                        if (offset == 0) continue;
                        int list = sub + offset;
                        for (int k = 0; k < U32(list); k++)
                        {
                            int p = list + 4 + k * 5;
                            colorEmojiVariants[U24(p)] = (ushort)U16(p + 3);
                        }
                    }
                    break;
                }
            }
            colorEmojiFont = new GlyphTypeface(new Uri(path));
        }
        catch
        {
            // Older Windows fonts or unavailable color tables keep the normal text.
            colorEmojiFont = null;
        }
    }

    private static DrawingImage? GetColorEmojiDrawing(string emoji)
    {
        if (colorEmojiCache.TryGetValue(emoji, out var cached)) return cached;
        // Only single emoji text elements (optionally with emoji presentation).
        // Unsupported sequences keep their native Unicode rendering, not fragments.
        if (!Rune.TryGetRuneAt(emoji, 0, out var rune) || rune.Value < 0x2300 ||
            (emoji.Length != rune.Utf16SequenceLength &&
             !(emoji.Length == rune.Utf16SequenceLength + 1 && emoji[^1] == '\uFE0F')))
            return null;

        LoadColorEmojiFont();
        var face = colorEmojiFont;
        DrawingImage? result = null;
        try
        {
            if (face != null && face.CharacterToGlyphMap.TryGetValue(rune.Value, out ushort glyph))
            {
                if (emoji.EndsWith('\uFE0F') && colorEmojiVariants.TryGetValue(rune.Value, out ushort variant))
                    glyph = variant;
                if (colorEmojiBases.TryGetValue(glyph, out var layers))
                {
                    // Draw at a fixed design size (not at 1 DIP, which can quantize outlines).
                    const double size = 64;
                    double width = face.AdvanceWidths[glyph] * size;
                    double height = face.Height * size;
                    if (width > 0 && height > 0)
                    {
                        var drawing = new DrawingGroup();
                        using (var dc = drawing.Open())
                        {
                            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, width, height));
                            dc.PushTransform(new TranslateTransform(0, face.Baseline * size));
                            for (int i = layers.First; i < layers.First + layers.Count; i++)
                            {
                                var layer = colorEmojiLayers[i];
                                var geometry = face.GetGlyphOutline(layer.Glyph, size, size);
                                // 0xFFFF uses the font's foreground; other colors come from CPAL.
                                Brush brush = layer.Palette < colorEmojiPalette.Length
                                    ? new SolidColorBrush(colorEmojiPalette[layer.Palette]) : Brushes.Black;
                                dc.DrawGeometry(brush, null, geometry);
                            }
                            dc.Pop();
                        }
                        drawing.ClipGeometry = new RectangleGeometry(new Rect(0, 0, width, height));
                        drawing.Freeze();
                        result = new DrawingImage(drawing);
                        result.Freeze();
                    }
                }
            }
        }
        catch { /* Keep the original text if the system font cannot draw this glyph. */ }

        if (colorEmojiCache.Count >= 512) colorEmojiCache.Clear();
        colorEmojiCache[emoji] = result;
        return result;
    }

    private static FrameworkElement CreateColorEmojiView(string emoji, double size)
    {
        var drawing = GetColorEmojiDrawing(emoji);
        if (drawing == null)
            return new TextBlock { Text = emoji, FontFamily = new FontFamily("Segoe UI Emoji, Segoe UI"), FontSize = size };
        return new Image { Source = drawing, Width = size, Height = size, Stretch = Stretch.Uniform };
    }

    // A non-interactive overlay leaves TextBox selection, caret, clipboard, IME,
    // undo, wrapping and Unicode storage unchanged. Selection temporarily shows
    // the native glyph so that highlight and copy operations always stay visible.
    private static void AttachColorEmojiOverlay(object sender, RoutedEventArgs e)
    {
        if (sender is not TextBox box || box.Parent is not Grid parent) return;
        if (parent.Children.OfType<Canvas>().Any(c => ReferenceEquals(c.Tag, box))) return;

        var overlay = new Canvas { IsHitTestVisible = false, ClipToBounds = true, Tag = box };
        Grid.SetColumn(overlay, Grid.GetColumn(box));
        Grid.SetRow(overlay, Grid.GetRow(box));
        Grid.SetColumnSpan(overlay, Grid.GetColumnSpan(box));
        Grid.SetRowSpan(overlay, Grid.GetRowSpan(box));
        parent.Children.Add(overlay);
        bool pending = false;

        void Refresh()
        {
            pending = false;
            overlay.Children.Clear();
            if (!box.IsLoaded || !box.IsVisible || box.SelectionLength != 0 || string.IsNullOrEmpty(box.Text))
                return;
            if (!box.Text.Any(c => c >= 0x2300)) return;

            // Match the existing solid bubble/composer surface instead of adding
            // a fixed background, so color mode changes do not leave stale patches.
            Border? surface = null;
            for (DependencyObject? node = parent; node != null; node = VisualTreeHelper.GetParent(node))
            {
                if (node is Border border && border.Background is SolidColorBrush solid && solid.Color.A == 255 && solid.Opacity == 1)
                {
                    surface = border;
                    break;
                }
            }
            if (surface == null) return;

            var origin = box.TranslatePoint(new Point(0, 0), overlay);
            var viewport = FindDescendant<ScrollContentPresenter>(box);
            if (viewport != null)
            {
                var viewportOrigin = viewport.TranslatePoint(new Point(), overlay);
                overlay.Clip = new RectangleGeometry(new Rect(viewportOrigin, viewport.RenderSize));
            }
            else overlay.Clip = new RectangleGeometry(new Rect(origin, box.RenderSize));

            var elements = StringInfo.GetTextElementEnumerator(box.Text);
            while (elements.MoveNext())
            {
                string element = elements.GetTextElement();
                var drawing = GetColorEmojiDrawing(element);
                if (drawing == null) continue;
                int index = elements.ElementIndex;
                Rect leading = box.GetRectFromCharacterIndex(index);
                Rect trailing = box.GetRectFromCharacterIndex(index + element.Length - 1, true);
                if (leading.IsEmpty || trailing.IsEmpty || Math.Abs(leading.Y - trailing.Y) > 1) continue;
                double width = Math.Abs(trailing.X - leading.X);
                if (width < 2 || leading.Height < 2) continue;
                double left = origin.X + Math.Min(leading.X, trailing.X), top = origin.Y + leading.Y;
                if (left + width < 0 || left > overlay.ActualWidth || top + leading.Height < 0 || top > overlay.ActualHeight)
                    continue;

                var image = new Image { Source = drawing, Stretch = Stretch.Uniform };
                var cell = new Border { Width = width, Height = leading.Height, Child = image };
                cell.SetBinding(Border.BackgroundProperty, new Binding(nameof(Border.Background)) { Source = surface });
                Canvas.SetLeft(cell, left);
                Canvas.SetTop(cell, top);
                overlay.Children.Add(cell);
            }
        }

        void QueueRefresh()
        {
            if (pending) return;
            pending = true;
            box.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                try { Refresh(); }
                catch { pending = false; overlay.Children.Clear(); }
            }));
        }
        box.TextChanged += (_, _) => QueueRefresh();
        box.SelectionChanged += (_, _) => QueueRefresh();
        box.SizeChanged += (_, _) => QueueRefresh();
        box.IsVisibleChanged += (_, _) => QueueRefresh();
        box.Loaded += (_, _) => QueueRefresh();
        box.Unloaded += (_, _) => overlay.Children.Clear();
        box.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, _) => QueueRefresh()));
        QueueRefresh();
    }

    private static string LimitPreview(string? text, int max)
    {
        string value = (text ?? "").Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (value.Length <= max) return value;
        int end = max - 1;
        if (char.IsHighSurrogate(value[end - 1])) end--;
        return value[..end] + "…";
    }

    private static ReplyReference CreateReplyReference(ChatMessage message) =>
        new(message.MessageId, LimitPreview(message.Name, 80),
            LimitPreview(message.IsFileCard ? "Dosya: " + message.FileName : message.Text, 180));

    private void SetReplyTarget(ChatSession session, ReplyReference? reply)
    {
        session.PendingReply = reply;
        if (session.ReplyPanel == null) return;
        session.ReplyPanel.Visibility = reply == null ? Visibility.Collapsed : Visibility.Visible;
        if (session.ReplyNameText != null) session.ReplyNameText.Text = reply == null ? "" : reply.Name + " • Yanıtlanıyor";
        if (session.ReplyPreviewText != null) session.ReplyPreviewText.Text = reply?.Preview ?? "";
        if (reply != null) session.InputBox.Focus();
    }

    private static Button AccessoryButton(string label, string tooltip)
    {
        var button = new Button
        {
            Content = label, ToolTip = tooltip, Cursor = Cursors.Hand,
            Style = ControlStyles.RoundedButtonStyle(7), Padding = new Thickness(7, 4, 7, 4),
            BorderThickness = new Thickness(1), FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center
        };
        button.SetResourceReference(Control.BackgroundProperty, "RoomPanelBackgroundBrush");
        button.SetResourceReference(Control.BorderBrushProperty, "SurfaceBorderBrush");
        button.SetResourceReference(Control.ForegroundProperty, "LeftTextBrush");
        return button;
    }

    private static Border ReplySurface()
    {
        var border = new Border
        {
            CornerRadius = new CornerRadius(7), Padding = new Thickness(9, 6, 9, 6),
            BorderThickness = new Thickness(3, 0, 0, 0)
        };
        border.SetResourceReference(Border.BackgroundProperty, "RoomPanelBackgroundBrush");
        border.SetResourceReference(Border.BorderBrushProperty, "AccentBrushRes");
        return border;
    }

    private static TextBlock ReplyLabel(bool title)
    {
        var label = new TextBlock
        {
            FontSize = title ? 11.5 : 11, FontWeight = title ? FontWeights.SemiBold : FontWeights.Normal,
            TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap
        };
        label.SetResourceReference(TextBlock.ForegroundProperty, title ? "AccentTextBrush" : "LeftMutedBrush");
        return label;
    }

    private Border BuildReplyComposer(ChatSession session)
    {
        var border = ReplySurface();
        border.Margin = new Thickness(20, 0, 20, 5);
        border.Visibility = Visibility.Collapsed;
        var panel = new DockPanel();
        var close = AccessoryButton("×", "Yanıtı iptal et");
        close.FontSize = 15;
        close.BorderThickness = new Thickness(0);
        close.Margin = new Thickness(6, 0, 0, 0);
        DockPanel.SetDock(close, Dock.Right);
        close.Click += (_, _) => { SetReplyTarget(session, null); session.InputBox.Focus(); };
        panel.Children.Add(close);
        var labels = new StackPanel();
        session.ReplyNameText = ReplyLabel(true);
        session.ReplyPreviewText = ReplyLabel(false);
        labels.Children.Add(session.ReplyNameText);
        labels.Children.Add(session.ReplyPreviewText);
        panel.Children.Add(labels);
        border.Child = panel;
        session.ReplyPanel = border;
        return border;
    }

    private void JumpToReply(ChatSession session, ReplyReference reply)
    {
        var target = session.Messages.FirstOrDefault(m => m.MessageId == reply.MessageId);
        if (target == null)
        {
            MessageBox.Show("Alıntılanan mesaj artık bu sohbetin geçmişinde bulunmuyor.", "CHAT");
            return;
        }
        var root = session.DisplayMessages.FirstOrDefault(m => ReferenceEquals(m, target) ||
            m.BatchParts.Any(part => ReferenceEquals(part, target)));
        if (root != null)
        {
            session.MessagesList.ScrollIntoView(root);
            session.MessagesList.UpdateLayout();
            if (session.MessagesList.ItemContainerGenerator.ContainerFromItem(root) is ListBoxItem row)
            {
                row.BringIntoView();
                row.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0.45, 1, TimeSpan.FromMilliseconds(450))
                    { FillBehavior = FillBehavior.Stop });
            }
        }
    }

    private FrameworkElement CreateQuotedMessageView(ChatSession session, ReplyReference reply)
    {
        var border = ReplySurface();
        var labels = new StackPanel();
        var title = ReplyLabel(true); title.Text = reply.Name;
        var preview = ReplyLabel(false); preview.Text = reply.Preview;
        labels.Children.Add(title); labels.Children.Add(preview);
        border.Child = labels;
        var button = new Button
        {
            Content = border, Background = Brushes.Transparent, Padding = new Thickness(0),
            BorderThickness = new Thickness(0), Cursor = Cursors.Hand, MaxWidth = 550,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Margin = new Thickness(0, 3, 0, 4), Style = ControlStyles.RoundedButtonStyle(7),
            ToolTip = "Alıntılanan mesaja git"
        };
        button.Click += (_, _) => JumpToReply(session, reply);
        return button;
    }

    private FrameworkElement? CreateReactionRow(ChatSession session, ChatMessage message, bool grouped = false)
    {
        var groups = message.Reactions.Where(r => r.Added).GroupBy(r => r.Emoji).ToArray();
        if (groups.Length == 0) return null;
        string localKey = GetLocalReactionKey();
        var wrap = new WrapPanel
        {
            Margin = new Thickness(2, 2, 2, 0),
            HorizontalAlignment = message.BubbleAlignment
        };
        foreach (var group in groups)
        {
            var chip = AccessoryButton("", string.Join(", ", group.Select(r => r.Name)));
            chip.Margin = new Thickness(0, 0, 4, 3);
            chip.Padding = new Thickness(5, 2, 6, 2);
            var contents = new StackPanel { Orientation = Orientation.Horizontal };
            contents.Children.Add(CreateColorEmojiView(group.Key, 17));
            var count = new TextBlock
            {
                Text = group.Count().ToString(), FontSize = 11.5, Margin = new Thickness(4, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            count.SetResourceReference(TextBlock.ForegroundProperty, "LeftTextBrush");
            contents.Children.Add(count);
            chip.Content = contents;
            if (group.Any(r => r.UserId == localKey))
            {
                chip.SetResourceReference(Control.BackgroundProperty, "LeftItemSelectedBrush");
                chip.SetResourceReference(Control.BorderBrushProperty, "AccentBrushRes");
            }
            string emoji = group.Key;
            chip.Click += async (_, _) => await ToggleReactionAsync(session, message, emoji);
            wrap.Children.Add(chip);
        }
        var add = AccessoryButton("+", "Emoji tepkisi ekle");
        add.Height = 24; add.Width = 26; add.Padding = new Thickness(0);
        add.Click += (_, _) => OpenEmojiPopup(add, emoji => _ = ToggleReactionAsync(session, message, emoji));
        wrap.Children.Add(add);
        if (!grouped) return wrap;

        var part = new StackPanel { HorizontalAlignment = message.BubbleAlignment };
        var label = ReplyLabel(false);
        label.Text = LimitPreview(message.IsFileCard ? "Dosya: " + message.FileName : message.Text, 36);
        label.Margin = new Thickness(3, 2, 3, 0);
        label.HorizontalAlignment = message.BubbleAlignment;
        part.Children.Add(label);
        part.Children.Add(wrap);
        return part;
    }

    // Optional panels are generated for realized message containers only. Recycled
    // list items unsubscribe from the old model, and ordinary messages stay compact.
    private async Task EditOwnMessageAsync(ChatSession session, ChatMessage message)
    {
        if (!message.IsMine || message.IsSystem || message.IsFileCard || message.CanRetryDelivery || message.Delivery == "…")
        {
            AddSystemMessage(session, "Düzenlemeden önce gönderimi tamamla.");
            return;
        }
        var dialog = DialogKit.CreateWindow("Mesajı düzenle", Math.Min(540, ActualWidth - 36), this);
        var card = DialogKit.CreateCard(18);
        var content = new StackPanel();
        var input = new TextBox { Text = message.Text, FontSize = AppSettings.Current.ChatFontSize,
            TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, Height = 156, Padding = new Thickness(10),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Background = ChatTheme.InputBg,
            Foreground = ChatTheme.Text, BorderBrush = ChatTheme.Border, CaretBrush = ChatTheme.Text };
        content.Children.Add(input);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0,14,0,0) };
        var cancel = DialogKit.Ghost("Vazgeç");
        cancel.IsCancel = true;
        var save = DialogKit.Primary("Kaydet");
        save.Margin = new Thickness(8,0,0,0);
        void Validate() => save.IsEnabled = !string.IsNullOrWhiteSpace(input.Text) && input.Text != message.Text;
        input.TextChanged += (_, _) => Validate();
        Validate();
        save.Click += (_, _) => dialog.DialogResult = true;
        input.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control && save.IsEnabled)
            { e.Handled = true; dialog.DialogResult = true; }
        };
        buttons.Children.Add(cancel);
        buttons.Children.Add(save);
        content.Children.Add(buttons);
        card.Child = content;
        dialog.Content = card;
        dialog.Loaded += (_, _) => { input.Focus(); input.CaretIndex = input.Text.Length; };
        if (dialog.ShowDialog() != true || !session.Messages.Contains(message)) return;
        await PublishEditAsync(session, message, input.Text);
    }

    private FrameworkElementFactory BuildMessageAccessory(ChatSession session, string kind, bool singleOnly)
    {
        var factory = new FrameworkElementFactory(typeof(ContentControl));
        factory.SetValue(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch);
        factory.SetValue(Control.PaddingProperty, new Thickness(0));
        factory.SetValue(UIElement.VisibilityProperty, Visibility.Collapsed);
        factory.AddHandler(FrameworkElement.LoadedEvent, new RoutedEventHandler((sender, _) =>
        {
            if (sender is not ContentControl host || host.Tag != null) return;
            host.Tag = kind;
            ChatMessage? current = null;
            ChatMessage? rendered = null;
            IReadOnlyList<MessageReaction>? renderedReactions = null;
            bool lastEligible = false;
            bool hasRendered = false;
            bool isReaction = kind == "reaction" || kind == "groupReaction";
            void Refresh()
            {
                bool eligible = current is { IsSystem: false } && (!singleOnly || !current.HasGroupedParts);
                // Containers can unload/reload, or receive repeated grouping notifications.
                // Do not rebuild an unchanged accessory (or reset a code scroll position).
                if (hasRendered && ReferenceEquals(rendered, current) && eligible == lastEligible &&
                    (!isReaction || ReferenceEquals(renderedReactions, current?.Reactions))) return;
                hasRendered = true;
                rendered = current;
                lastEligible = eligible;
                renderedReactions = isReaction ? current?.Reactions : null;
                FrameworkElement? view = null;
                if (eligible && current is ChatMessage message)
                {
                    view = kind switch
                    {
                        "reply" when message.Reply != null => CreateQuotedMessageView(session, message.Reply),
                        "reaction" => CreateReactionRow(session, message),
                        "groupReaction" => CreateReactionRow(session, message, grouped: true),
                        "code" when message.IsCode => CreateCodeBlock(message),
                        _ => null
                    };
                }
                host.Content = view;
                host.Visibility = view == null ? Visibility.Collapsed : Visibility.Visible;
            }
            void Changed(object? obj, PropertyChangedEventArgs args)
            {
                if (args.PropertyName == nameof(ChatMessage.Revision))
                {
                    hasRendered = false;
                    Refresh();
                    return;
                }
                if ((singleOnly && args.PropertyName == nameof(ChatMessage.HasGroupedParts)) ||
                    (isReaction && args.PropertyName == nameof(ChatMessage.Reactions)))
                    Refresh();
            }
            void Bind()
            {
                if (current != null) current.PropertyChanged -= Changed;
                current = host.DataContext as ChatMessage;
                if (current != null) current.PropertyChanged += Changed;
                Refresh();
            }
            host.DataContextChanged += (_, _) => { if (host.IsLoaded) Bind(); };
            host.Unloaded += (_, _) =>
            {
                if (current != null) current.PropertyChanged -= Changed;
                current = null;
                // Retain the view only in this recycled container; it will be replaced
                // when a different message is bound. No off-screen model owns UI objects.
            };
            host.Loaded += (_, _) => Bind();
            Bind();
        }));
        return factory;
    }

    private static (string? Language, string Text) DetectCode(string text)
    {
        string normalized = (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n');
        string trimmed = normalized.Trim();
        if (trimmed.StartsWith("```", StringComparison.Ordinal) && trimmed.EndsWith("```", StringComparison.Ordinal))
        {
            int newline = trimmed.IndexOf('\n');
            int end = trimmed.LastIndexOf("```", StringComparison.Ordinal);
            if (newline >= 3 && end > newline)
            {
                string label = trimmed[3..newline].Trim();
                string code = trimmed[(newline + 1)..end].TrimEnd('\n');
                if (code.Length > 0) return (string.IsNullOrWhiteSpace(label) ? (code.TrimStart().StartsWith("```", StringComparison.Ordinal) ? "Kod" : DetectCode(code).Language ?? "Kod") : DisplayLanguage(LimitPreview(label, 22)), code);
            }
        }
        if (trimmed.Length == 0) return (null, "");
        // Inspect a bounded sample; scoring requires actual programming syntax,
        // not simply punctuation or many lines of normal Turkish text.
        string sample = trimmed.Length > 12000 ? trimmed[..12000] : trimmed;
        bool Match(string pattern)
        {
            try { return Regex.IsMatch(sample, pattern, RegexOptions.Multiline | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100)); }
            catch (RegexMatchTimeoutException) { return false; }
        }
        if (Match(@"^\s*<\?php")) return ("PHP", normalized);
        if (Match(@"^\s*(?:package\s+[\w.]+;|import\s+java\.[\w.*]+;|public\s+static\s+void\s+main\s*\()")) return ("Java", normalized);
        if (Match(@"^\s*#include\s*[<""]|\bint\s+main\s*\(")) return ("C / C++", normalized);
        if (Match(@"^\s*(?:Get|Set|New|Remove|Write|Start|Stop|Invoke|Test|Add|Out)-[A-Za-z]+\b|^\s*\$\w+\s*=\s*[^\r\n]+")) return ("PowerShell", normalized);
        if (Match(@"^\s*#!\s*/(?:usr/)?bin/(?:ba)?sh\b|^\s*(?:echo\s+[""']|export\s+\w+=|sudo\s+\w+)")) return ("Shell", normalized);
        if (Match(@"(?:^|\n)\s*[.#]?[\w-]+(?:[:\s.#>][\w-]+)*\s*\{\s*[\w-]+\s*:[^{}]+;")) return ("CSS", normalized);
        if (Match(@"^\s*(using\s+[\w.]+\s*;|namespace\s+[\w.]+|(?:public|private|internal)\s+(?:static\s+)?(?:class|void|int|string|bool|async|Task)\b|Console\.\w+\s*\(|(?:int|string|bool|double|decimal|float|long)\s+\w+\s*=[^\r\n]+;\s*$)"))
            return ("C#", normalized);
        if (Match(@"^\s*(def\s+\w+\([^\n]*\)\s*:|from\s+\w+(?:\.\w+)*\s+import\s+\w+|import\s+\w+(?:\.\w+)*\s*$|print\s*\(.+\)\s*$|if\s+__name__\s*==)"))
            return ("Python", normalized);
        if (Match(@"^\s*(const|let|var)\s+[$\w]+\s*=.*;?\s*$|\b(?:console\.log|document\.\w+)\s*\(|^\s*(?:async\s+)?function\s+\w+\s*\("))
            return ("JavaScript", normalized);
        if (Match(@"^\s*(?:<!DOCTYPE\s+html|<html\b|<\?xml\b|<[A-Za-z][\w:-]*(?:\s+[^<>]*)?>[\s\S]*?</[A-Za-z][\w:-]*\s*>)"))
            return (sample.Contains("xmlns=", StringComparison.Ordinal) ? "XML / XAML" : "HTML", normalized);
        if (Match(@"(?i)^\s*(?:select\s+[\s\S]+?\s+from\s+\w+|insert\s+into\s+\w+|update\s+\w+\s+set\s+\w+|create\s+table\s+\w+)"))
            return ("SQL", normalized);

        if ((trimmed.StartsWith("{") && trimmed.EndsWith("}")) || (trimmed.StartsWith("[") && trimmed.EndsWith("]")))
        {
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(trimmed);
                if (doc.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object ||
                    (doc.RootElement.ValueKind == System.Text.Json.JsonValueKind.Array && Match(@"\n|\{"))) return ("JSON", normalized);
            }
            catch (System.Text.Json.JsonException) { }
        }
        if (sample.Contains('\n') && Match(@"^\s*(?:[\w.]+\s+)?\w+\s*\([^\n]*\)\s*\{") &&
            Match(@"[;{}]\s*$")) return ("Kod", normalized);
        return (null, "");
    }

    private static string DisplayLanguage(string label) => label.ToLowerInvariant() switch
    {
        "cs" or "csharp" or "c#" => "C#", "py" or "python" => "Python",
        "js" or "javascript" => "JavaScript", "ts" or "typescript" => "TypeScript",
        "html" => "HTML", "xml" => "XML", "xaml" => "XAML", "json" => "JSON",
        "sql" => "SQL", "cpp" or "c++" => "C++", "php" => "PHP", "java" => "Java",
        "ps1" or "powershell" => "PowerShell", "css" => "CSS", "bash" or "sh" => "Shell",
        _ => label
    };

    private static readonly Regex CodeTokens = new(
        @"(?<comment>//[^\n]*|/\*[\s\S]*?\*/|\#[^\n]*|--[^\n]*)|(?<string>""(?:\\.|[^""\\\n])*""|'(?:\\.|[^'\\\n])*')|(?<keyword>\b(?:public|private|protected|internal|static|class|namespace|using|void|int|string|bool|double|var|new|return|if|else|for|foreach|while|break|continue|try|catch|finally|async|await|true|false|null|def|import|from|print|None|True|False|const|let|function|export|extends|SELECT|FROM|WHERE|INSERT|UPDATE|DELETE|CREATE|TABLE)\b)|(?<number>\b\d+(?:\.\d+)?\b)",
        RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(250));

    // Cache only immutable line text and syntax ranges, not WPF controls. Limit
    // the retained data so scrolling through an old history cannot grow it forever.
    private static readonly Dictionary<string, (Tuple<int, string, (int Start, int Length, string BrushKey)[]>[] Rows, int Columns)> codeLineCache = new();
    private static int codeLineCacheChars;

    private static (Tuple<int, string, (int Start, int Length, string BrushKey)[]>[] Rows, int Columns) GetCodeLines(string code)
    {
        if (codeLineCache.TryGetValue(code, out var cached)) return cached;

        var tokens = new List<(int Start, int End, string BrushKey)>();
        if (code.Length <= 100000)
        {
            try
            {
                foreach (Match token in CodeTokens.Matches(code))
                {
                    string key = token.Groups["comment"].Success ? "CodeCommentBrush" :
                        token.Groups["string"].Success ? "CodeStringBrush" :
                        token.Groups["number"].Success ? "CodeNumberBrush" : "AccentTextBrush";
                    tokens.Add((token.Index, token.Index + token.Length, key));
                }
            }
            catch (RegexMatchTimeoutException) { tokens.Clear(); }
        }

        string[] lines = code.Split('\n');
        var rows = new Tuple<int, string, (int Start, int Length, string BrushKey)[]>[lines.Length];
        int offset = 0, tokenIndex = 0, maxColumns = 0;
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];
            int end = offset + line.Length;
            while (tokenIndex < tokens.Count && tokens[tokenIndex].End <= offset) tokenIndex++;
            var spans = new List<(int Start, int Length, string BrushKey)>();
            for (int j = tokenIndex; j < tokens.Count && tokens[j].Start < end; j++)
            {
                var token = tokens[j];
                int begin = Math.Max(offset, token.Start), finish = Math.Min(end, token.End);
                if (finish > begin) spans.Add((begin - offset, finish - begin, token.BrushKey));
            }
            rows[i] = Tuple.Create(i + 1, line, spans.ToArray());
            int columns = 0;
            foreach (char c in line)
            {
                // Account for tabs and wide characters when estimating a stable
                // horizontal extent for the virtualized rows.
                columns += c == '\t' ? 8 - columns % 8 : c >= 0x2E80 ? 2 : 1;
            }
            maxColumns = Math.Max(maxColumns, columns);
            offset = end + 1;
        }
        var result = (Rows: rows, Columns: maxColumns);
        if (code.Length <= 100000 && rows.Length <= 4000)
        {
            while (codeLineCache.Count > 0 && (codeLineCache.Count >= 64 || codeLineCacheChars + code.Length > 750000))
            {
                string oldest = codeLineCache.Keys.First();
                codeLineCacheChars -= oldest.Length;
                codeLineCache.Remove(oldest);
            }
            codeLineCache[code] = result;
            codeLineCacheChars += code.Length;
        }
        return result;
    }

    private static void AttachCodeLineRendering(object sender, RoutedEventArgs e)
    {
        if (sender is not TextBlock body || body.Tag != null) return;
        body.Tag = true;
        object? renderedRow = null;
        void Render()
        {
            if (ReferenceEquals(renderedRow, body.DataContext)) return;
            renderedRow = body.DataContext;
            body.Inlines.Clear();
            if (body.DataContext is not Tuple<int, string, (int Start, int Length, string BrushKey)[]> row) return;
            string line = row.Item2;
            if (row.Item3.Length == 0)
            {
                body.Text = line;
                return;
            }
            int at = 0;
            foreach (var span in row.Item3)
            {
                if (span.Start > at) body.Inlines.Add(new System.Windows.Documents.Run(line[at..span.Start]));
                var run = new System.Windows.Documents.Run(line.Substring(span.Start, span.Length));
                run.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, span.BrushKey);
                body.Inlines.Add(run);
                at = span.Start + span.Length;
            }
            if (at < line.Length) body.Inlines.Add(new System.Windows.Documents.Run(line[at..]));
        }
        body.DataContextChanged += (_, _) => { if (body.IsLoaded) Render(); };
        body.Loaded += (_, _) => Render();
        Render();
    }

    private static void RouteCodeWheel(object sender, MouseWheelEventArgs e, bool codeScrollActive)
    {
        if (sender is not ScrollViewer scroller || e.Delta == 0) return;
        bool canScrollInside = e.Delta > 0 ? scroller.VerticalOffset > 0.5 :
            scroller.VerticalOffset < scroller.ScrollableHeight - 0.5;
        if (codeScrollActive && canScrollInside) return;

        // Hovering alone never captures the chat wheel; click to scroll inside.
        e.Handled = true;
        for (DependencyObject? parent = VisualTreeHelper.GetParent(scroller); parent != null;
             parent = VisualTreeHelper.GetParent(parent))
        {
            if (parent is not ScrollViewer outer) continue;
            e.Handled = true;
            outer.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta)
                { RoutedEvent = UIElement.MouseWheelEvent });
            break;
        }
    }

    private static FrameworkElement CreateCodeBlock(ChatMessage message)
    {
        string code = message.CodeText;
        var data = GetCodeLines(code);
        const double lineHeight = 19;
        const double tenLineHeight = 10 * lineHeight + 14;
        var card = new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Margin = new Thickness(0, 4, 0, 1), MinWidth = 230, MaxWidth = 570, ClipToBounds = true };
        card.SetResourceReference(Border.BackgroundProperty, "RoomPanelBackgroundBrush");
        card.SetResourceReference(Border.BorderBrushProperty, "SurfaceBorderBrush");
        bool codeScrollActive = false;
        card.PreviewMouseLeftButtonDown += (_, _) => codeScrollActive = true;
        card.MouseLeave += (_, _) => codeScrollActive = false;
        card.Unloaded += (_, _) => codeScrollActive = false;
        var root = new StackPanel();
        var header = new DockPanel { Margin = new Thickness(9, 5, 6, 5) };
        var copy = AccessoryButton("Kopyala", "Kodun tamamını kopyala");
        copy.Click += (_, _) => TrySetClipboard(code);
        DockPanel.SetDock(copy, Dock.Right); header.Children.Add(copy);
        var title = ReplyLabel(true); title.Text = message.CodeLanguage; title.VerticalAlignment = VerticalAlignment.Center;
        header.Children.Add(title); root.Children.Add(header);
        var divider = new Border { Height = 1 }; divider.SetResourceReference(Border.BackgroundProperty, "SurfaceBorderBrush"); root.Children.Add(divider);

        // A code message is a virtualized list, so a 1000-line paste creates only
        // the visible rows and a small nearby buffer instead of thousands of Runs.
        var rows = new ItemsControl
        {
            ItemsSource = data.Rows, MaxHeight = tenLineHeight, Focusable = false,
            HorizontalContentAlignment = HorizontalAlignment.Stretch
        };
        VirtualizingPanel.SetIsVirtualizing(rows, true);
        VirtualizingPanel.SetVirtualizationMode(rows, VirtualizationMode.Recycling);
        VirtualizingPanel.SetScrollUnit(rows, ScrollUnit.Pixel);
        VirtualizingPanel.SetCacheLength(rows, new VirtualizationCacheLength(5));
        VirtualizingPanel.SetCacheLengthUnit(rows, VirtualizationCacheLengthUnit.Item);
        rows.ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(VirtualizingStackPanel)));

        var scroll = new FrameworkElementFactory(typeof(ScrollViewer));
        scroll.SetValue(ScrollViewer.CanContentScrollProperty, true);
        scroll.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Auto);
        scroll.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Auto);
        scroll.SetValue(Control.PaddingProperty, new Thickness(8, 7, 10, 7));
        scroll.AddHandler(UIElement.PreviewMouseWheelEvent,
            new MouseWheelEventHandler((sender, e) => RouteCodeWheel(sender, e, codeScrollActive)));
        scroll.AppendChild(new FrameworkElementFactory(typeof(ItemsPresenter)));
        rows.Template = new ControlTemplate(typeof(ItemsControl)) { VisualTree = scroll };

        var font = new FontFamily("Consolas");
        var measure = new FormattedText("0", CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface(font, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), 12.5, Brushes.Black, 1);
        double digitWidth = measure.WidthIncludingTrailingWhitespace;
        double numberWidth = Math.Ceiling(digitWidth * data.Rows.Length.ToString(CultureInfo.InvariantCulture).Length);
        var line = new FrameworkElementFactory(typeof(DockPanel));
        line.SetValue(FrameworkElement.HeightProperty, lineHeight);
        line.SetValue(FrameworkElement.MinWidthProperty, Math.Min(1000000, numberWidth + 11 + data.Columns * digitWidth));
        line.SetValue(DockPanel.LastChildFillProperty, true);

        var numbers = new FrameworkElementFactory(typeof(TextBlock));
        numbers.SetBinding(TextBlock.TextProperty, new Binding("Item1"));
        numbers.SetValue(TextBlock.FontFamilyProperty, font);
        numbers.SetValue(TextBlock.FontSizeProperty, 12.5);
        numbers.SetValue(TextBlock.LineHeightProperty, lineHeight);
        numbers.SetValue(TextBlock.LineStackingStrategyProperty, LineStackingStrategy.BlockLineHeight);
        numbers.SetValue(TextBlock.TextAlignmentProperty, TextAlignment.Right);
        numbers.SetValue(FrameworkElement.WidthProperty, numberWidth);
        numbers.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 11, 0));
        numbers.SetResourceReference(TextBlock.ForegroundProperty, "LeftMutedBrush");
        numbers.SetValue(DockPanel.DockProperty, Dock.Left);
        line.AppendChild(numbers);

        var body = new FrameworkElementFactory(typeof(TextBlock));
        body.SetValue(TextBlock.FontFamilyProperty, font);
        body.SetValue(TextBlock.FontSizeProperty, 12.5);
        body.SetValue(TextBlock.LineHeightProperty, lineHeight);
        body.SetValue(TextBlock.LineStackingStrategyProperty, LineStackingStrategy.BlockLineHeight);
        body.SetValue(TextBlock.TextWrappingProperty, TextWrapping.NoWrap);
        body.SetResourceReference(TextBlock.ForegroundProperty, "LeftTextBrush");
        body.AddHandler(FrameworkElement.LoadedEvent, new RoutedEventHandler(AttachCodeLineRendering));
        line.AppendChild(body);
        rows.ItemTemplate = new DataTemplate { VisualTree = line };

        root.Children.Add(rows);
        card.Child = root;
        return card;
    }

    private void OpenEmojiPopup(Button anchor, TextBox targetBox) =>
        OpenEmojiPopup(anchor, emoji =>
        {
            int caret = targetBox.SelectionStart;
            targetBox.SelectedText = emoji;
            targetBox.CaretIndex = caret + emoji.Length;
            targetBox.Focus();
        });

    private void OpenEmojiPopup(FrameworkElement anchor, Action<string> onSelected)
    {
        var popup = new Popup
        {
            PlacementTarget = anchor,
            Placement = PlacementMode.Top,
            StaysOpen = false,
            AllowsTransparency = true
        };

        var border = new Border
        {
            Background = ChatTheme.PanelBg,
            BorderBrush = ChatTheme.BorderStrong,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(10)
        };

        var wrap = new UniformGrid
        {
            Columns = 7,
            Width = 294,
            SnapsToDevicePixels = true,
            UseLayoutRounding = true
        };
        var emojiStyle = new Style(typeof(Button), ControlStyles.RoundedButtonStyle(7));
        emojiStyle.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
        var emojiHover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        emojiHover.Setters.Add(new Setter(Control.BackgroundProperty, ChatTheme.MenuBgHover));
        emojiStyle.Triggers.Add(emojiHover);

        foreach (var emoji in QuickEmojis)
        {
            var btn = new Button
            {
                Content = CreateColorEmojiView(emoji, 28),
                FontSize = 18,
                FontFamily = new FontFamily("Segoe UI Emoji, Segoe UI"),
                Width = 38,
                Height = 38,
                Margin = new Thickness(2),
                // RoundedButtonStyle defaults to 8 DIP horizontal padding,
                // which clipped 22 DIP emoji images inside the old 32 DIP cell.
                Padding = new Thickness(0),
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                Foreground = ChatTheme.Text,
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand,
                ToolTip = emoji,
                Style = emojiStyle
            };

            btn.Click += (_, _) =>
            {
                popup.IsOpen = false;
                onSelected(emoji);
            };

            wrap.Children.Add(btn);
        }

        border.Child = wrap;
        popup.Child = border;
        popup.IsOpen = true;
    }

    // =====================================================================
    //  KULLANICI / ODA SEÇİMİ
    // =====================================================================

    private void GeneralChatCard_Click(object sender, MouseButtonEventArgs e)
    {
        if (generalSession != null)
            ChatTabs.SelectedItem = generalSession.Tab;
        UsersList.SelectedItem = null;
    }

    private void UsersList_OpenChat(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject source ||
            ItemsControl.ContainerFromElement(UsersList, source) is not ListBoxItem { Content: PeerListItem item } row) return;
        e.Handled = true;
        row.Focus();
        UsersList.SelectedItem = item;
        OpenPeerChat(item);
    }

    private void OpenPeerChat(PeerListItem item)
    {
        if (item.PeerId == myId) OpenNotes();
        else OpenDirectMessage(item.PeerId);
    }

    private void AddDirectMessageRows(StackPanel panel)
    {
        var direct = sessions.Values.Where(s => s.TargetPeerId != null && !AppSettings.Current.HiddenChats.Contains(s.SessionId)
                && (s.SessionId == NotesId || s.Messages.Count > 0 || s.PrivateStreamId != null ||
                    s.PendingFiles.Count > 0 || s.InputBox.Text.Length > 0 || s.Tab == ChatTabs.SelectedItem))
            .OrderByDescending(s => s.SessionId == NotesId).ThenByDescending(s => s.LastActivity).ToArray();
        if (direct.Length == 0)
        {
            var empty = new TextBlock { Text = "Henüz özel konuşman yok.", Margin = new Thickness(8,6,0,0), FontSize = 12 };
            empty.SetResourceReference(TextBlock.ForegroundProperty, "LeftMutedBrush");
            panel.Children.Add(empty);
            return;
        }
        foreach (var dm in direct)
        {
            bool online = peers.TryGetValue(dm.TargetPeerId!, out var peer) || dm.TargetPeerId == myId;
            var row = new DockPanel();
            var count = new TextBlock { FontSize = 11, FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            count.SetResourceReference(TextBlock.ForegroundProperty, "DirectUnreadForeground");
            count.SetBinding(TextBlock.TextProperty, new Binding(nameof(ChatSession.UnreadBadgeText)) { Source = dm });
            var badge = new Border { Child = count, MinWidth = 19, Height = 19, CornerRadius = new CornerRadius(10),
                Padding = new Thickness(5,0,5,0), VerticalAlignment = VerticalAlignment.Center };
            badge.SetResourceReference(Border.BackgroundProperty, "DirectUnreadBackground");
            badge.SetBinding(VisibilityProperty, new Binding(nameof(ChatSession.HasUnread))
                { Source = dm, Converter = new BooleanToVisibilityConverter() });
            DockPanel.SetDock(badge, Dock.Right);
            row.Children.Add(badge);
            row.Children.Add(new Ellipse { Width = 7, Height = 7, Fill = online ? ChatTheme.PositiveBrush : ChatTheme.TextMuted,
                Margin = new Thickness(0,0,9,0) });
            if (dm.PrivateStreamId is { } liveId && privateStreams.TryGetValue(liveId, out var stream))
            {
                var live = new TextBlock { Text = stream.Mine ? "YAYINDA" : "CANLI", FontSize = 10.5,
                    FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6,0,0,0) };
                live.SetResourceReference(TextBlock.ForegroundProperty, "RoomDangerForegroundBrush");
                DockPanel.SetDock(live,Dock.Right);
                row.Children.Add(live);
            }
            var label = new TextBlock { Text = peer?.Name ?? dm.Title, TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center };
            label.SetResourceReference(TextBlock.ForegroundProperty, "LeftTextBrush");
            var lines = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            lines.Children.Add(label);
            var last = dm.Messages.LastOrDefault(m => !m.IsSystem);
            bool preview = last != null && AppSettings.Current.ShowPreviews;
            if (preview)
            {
                string summary = last!.IsFileCard ? last.FileName ?? "Dosya" : last.IsCode ? "Kod bloğu" : last.Text;
                var snippet = new TextBlock { Text = last.Time + " · " + summary.ReplaceLineEndings(" "), FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis };
                snippet.SetResourceReference(TextBlock.ForegroundProperty, "LeftMutedBrush");
                lines.Children.Add(snippet);
            }
            row.Children.Add(lines);
            var button = new Button { Content = row, Height = preview ? 48 : 34, Style = ControlStyles.RoundedButtonStyle(8),
                HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(10,0,10,0),
                Cursor = Cursors.Hand, BorderThickness = new Thickness(0), Margin = new Thickness(3,1,3,1),
                ToolTip = online ? (peer?.Name ?? dm.Title) : "Çevrimdışı" };
            button.SetResourceReference(Control.BackgroundProperty, dm.Tab == ChatTabs.SelectedItem ? "LeftItemSelectedBrush" : "ChatToolsSurface");
            button.Click += (_, _) => ChatTabs.SelectedItem = dm.Tab;
            if (dm.SessionId != NotesId)
            {
                var menu = CreateDarkContextMenu();
                var hide = DarkMenuItem("Konuşmayı gizle");
                hide.Click += (_, _) =>
                {
                    if (dm.PrivateStreamId != null) { AddSystemMessage(dm, "Önce yayını kapat."); return; }
                    if (dm.Tab == ChatTabs.SelectedItem)
                    {
                        ChatTabs.SelectedItem = generalSession?.Tab;
                        OpenDirectMessages(DirectMessagesButton, new RoutedEventArgs());
                    }
                    dm.UnreadCount = 0;
                    AppSettings.Current.HiddenChats.Add(dm.SessionId);
                    AppSettings.Save();
                    RefreshRoomsList();
                };
                menu.Items.Add(hide);
                AddGrantActions(menu, () => dm.TargetPeerId);
                button.ContextMenu = menu;
            }
            panel.Children.Add(button);
        }
    }

    private const string NotesId = "local_notes";
    private ChatSession OpenNotes(bool select = true) =>
        CreateSessionTab(NotesId, GeneralRoomId, "Kendime notlar", "Yalnızca bu cihazda", myId, true, select);

    private void OpenDirectMessage(string peerId)
    {
        if (string.IsNullOrWhiteSpace(peerId) || peerId == myId)
            return;

        if (!peers.TryGetValue(peerId, out var peer))
        {
            MessageBox.Show("Bu kullanıcı şu an çevrimdışı görünüyor.", "CHAT");
            return;
        }

        CreateSessionTab(
            sessionId: $"dm_{peer.Id}",
            roomId: GeneralRoomId,
            title: $"💬 {peer.Name}",
            subtitle: $"Özel sohbet • {peer.Address}",
            targetPeerId: peer.Id,
            closable: true);
    }

    // =====================================================================
    //  ODALAR VE MODERASYON
    // =====================================================================

    private bool CanModerateRoom(RoomInfo room) =>
        room != null &&
        (room.OwnerId == myId || isAdminAuthenticated || CanDo(AdminPerms.Kick) || CanDo(AdminPerms.Mute));

    private bool CanModerateRoom(ChatSession session)
    {
        if (session == null)
            return false;

        if (string.IsNullOrWhiteSpace(session.TargetPeerId) &&
            knownRooms.TryGetValue(session.RoomId, out var room))
        {
            return CanModerateRoom(room);
        }

        return isAdminAuthenticated || CanDo(AdminPerms.Kick) || CanDo(AdminPerms.Mute);
    }

    private bool CanCloseRoom(RoomInfo? room)
    {
        if (room == null || string.IsNullOrWhiteSpace(room.RoomId) || room.RoomId == GeneralRoomId)
            return false;

        return isAdminAuthenticated
               || string.Equals(room.OwnerId, myId, StringComparison.OrdinalIgnoreCase)
               || CanDo(AdminPerms.Room);
    }

    private ContextMenu BuildRoomContextMenu(RoomInfo room)
    {
        var menu = CreateDarkContextMenu();

        var joinItem = DarkMenuItem("🚪  Odaya Katıl");
        joinItem.Click += (_, _) => EnterRoom(room);
        menu.Items.Add(joinItem);

        if (CanCloseRoom(room))
        {
            menu.Items.Add(DarkSeparator());

            var deleteItem = DarkMenuItem("🗑️  Odayı Sil / Kapat", ChatTheme.Danger);
            deleteItem.Click += async (_, _) =>
            {
                var confirm = MessageBox.Show(
                    $"'{room.Name}' odasını kalıcı olarak kapatıp silmek istiyor musun?",
                    "Odayı Sil / Kapat",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning);

                if (confirm == MessageBoxResult.Yes)
                    await DeleteRoomDirectlyAsync(room);
            };
            menu.Items.Add(deleteItem);
        }

        return menu;
    }

    private async Task DeleteRoomDirectlyAsync(RoomInfo room)
    {
        if (room == null || string.IsNullOrWhiteSpace(room.RoomId) || room.RoomId == GeneralRoomId)
            return;

        if (!CanCloseRoom(room))
        {
            MessageBox.Show("Bu odayı silmek veya kapatmak için yetkin yok.", "CHAT");
            return;
        }

        string roomId = room.RoomId;
        string roomName = string.IsNullOrWhiteSpace(room.Name) ? "Oda" : room.Name;

        StopScreenShareCapture(roomId);
        roomScreenSharers.Remove(roomId);

        knownRooms.Remove(roomId);
        joinedRoomIds.Remove(roomId);
        expandedRoomIds.Remove(roomId);
        roomMemberIds.Remove(roomId);

        if (sessions.TryGetValue(roomId, out var roomSession))
        {
            CloseScreenShareViewer(roomSession);
            sessions.Remove(roomId);
            ChatTabs.Items.Remove(roomSession.Tab);
        }

        RefreshRoomsList();
        RefreshAllRoomMemberLists();
        if (generalSession != null)
        {
            ChatTabs.SelectedItem = generalSession.Tab;
            AddSystemMessage(generalSession, $"'{roomName}' odası kapatıldı ve silindi.");
        }

        var closePacket = new NetworkPacket
        {
            Type = "room_close",
            Id = myId,
            Name = username,
            IsAdmin = isAdminAuthenticated,
            AdminColorHex = MySpecialColorHex,
            RoomId = roomId,
            Text = roomName
        };

        foreach (var peer in peers.Values.ToList())
            await SendTcpPacketAsync(peer, closePacket);

        if (udp != null)
        {
            try
            {
                byte[] data = Encoding.UTF8.GetBytes(JsonUtil.Serialize(closePacket));
                await udp.SendAsync(data, new IPEndPoint(IPAddress.Broadcast, DiscoveryPort));
            }
            catch
            {
            }
        }
    }

    private async Task CloseRoomAsync(string roomId)
    {
        if (string.IsNullOrWhiteSpace(roomId) || roomId == GeneralRoomId || !knownRooms.TryGetValue(roomId, out var room))
            return;

        if (!CanCloseRoom(room))
        {
            MessageBox.Show("Bu odayı kapatma yetkin yok.", "CHAT");
            return;
        }

        var res = MessageBox.Show(
            $"'{room.Name}' odasını tamamen kapatmak istiyor musun? Odadaki herkes odadan çıkarılacak.",
            "Odayı Kapat", MessageBoxButton.YesNo, MessageBoxImage.Warning);

        if (res != MessageBoxResult.Yes)
            return;

        await DeleteRoomDirectlyAsync(room);
    }

    private List<string> GetRoomMemberNames(RoomInfo room)
    {
        var entries = GetRoomMemberEntries(room.RoomId);
        var names = new List<string>();

        foreach (var entry in entries)
        {
            if (entry.UserId == myId)
                names.Add($"{username} (Sen)");
            else if (peers.TryGetValue(entry.UserId, out var p))
                names.Add(p.Name);
        }

        return names;
    }

    private readonly Dictionary<string, HashSet<string>> roomScreenSharers = new();

    private bool IsUserSharingScreenInRoom(string roomId, string userId) =>
        roomScreenSharers.TryGetValue(roomId, out var set) && set.Contains(userId);

    // =====================================================================
    //  EKRAN PAYLAŞIMI YAKALAMA VE AKIŞ
    // =====================================================================

    private readonly Dictionary<string, System.Windows.Threading.DispatcherTimer> myScreenShareTimers = new();
    // Owned by the WPF dispatcher. Each stream only retains its latest encoded frame.
    private readonly Dictionary<string, byte[]> latestScreens = new();
    private readonly Dictionary<string, CancellationTokenSource> shareLifetime = new();
    private readonly Dictionary<ChatSession, CancellationTokenSource> screenViews = new();
    private readonly Dictionary<(string Room, string Peer), CancellationTokenSource> screenReaders = new();
    private const int MaxScreenBytes = 8 * 1024 * 1024;
    private ScreenShareQuality _screenShareQuality = ScreenShareQuality.Orta;

    // An assistance request is valid only for the lifetime of this exact viewer connection.
    private readonly Dictionary<(string Room, string Peer, bool Owner), (string Nonce, CancellationToken Token)> liveLinks = new();
    private readonly Dictionary<string, long> lastHelpRequest = new();
    private CancellationTokenSource? assistance;
    private bool assistancePaused;
    private System.Diagnostics.Process? assistanceProcess;
    private Window? assistanceBar;
    private const string LocalHelpHint = "Aynı bilgisayarda yalnızca ekran izlenebilir. Kontrol için iki ayrı bilgisayar gerekir.";

    private static bool IsLocalPeer(PeerInfo peer)
    {
        if (IPAddress.IsLoopback(peer.Address)) return true;
        if (!Guid.TryParse(peer.Id, out var id)) return false;
        using var marker = EventWaitHandle.TryOpenExisting($@"Local\AtolyeChat.Profile.{id}", out var handle) ? handle : null;
        return marker != null;
    }

    private static string AssistanceExe => System.IO.Path.Combine(Environment.SystemDirectory, "msra.exe");

    private void StopAssistance()
    {
        assistance?.Cancel();
        if (assistanceProcess is { } child)
        {
            try { if (!child.HasExited) child.Kill(); }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
        }
    }

    private void ChooseAssistant(ChatSession session, Button anchor, bool broadcast = false)
    {
        if (assistance != null) { StopAssistance(); return; }
        var room = session.PrivateStreamId ?? session.RoomId;
        var mine = broadcast || session.WatchingPeerId == myId;
        if (!mine)
        {
            if (session.WatchingPeerId is { } target)
                _ = RunAssistanceAsync(room, target, false);
            return;
        }
        var menu = CreateDarkContextMenu();
        menu.PlacementTarget = anchor;
        menu.Placement = PlacementMode.Top;
        foreach (var link in liveLinks.Keys.Where(k => k.Room == room && k.Owner).ToArray())
        {
            if (!peers.TryGetValue(link.Peer, out var peer) || liveLinks[link].Token.IsCancellationRequested) continue;
            if (IsLocalPeer(peer))
            {
                var local = DarkMenuItem($"{peer.Name} · Aynı bilgisayar", ChatTheme.TextMuted);
                local.IsEnabled = false;
                local.ToolTip = LocalHelpHint;
                ToolTipService.SetShowOnDisabled(local, true);
                menu.Items.Add(local);
                continue;
            }
            var choice = DarkMenuItem($"Kontrol ver · {peer.Name} ({peer.Address})");
            choice.Click += async (_, _) => await RunAssistanceAsync(room, link.Peer, true);
            menu.Items.Add(choice);
        }
        if (menu.Items.Count == 0)
        {
            var none = DarkMenuItem("Uygun izleyici yok",ChatTheme.TextMuted);
            none.IsEnabled = false;
            menu.Items.Add(none);
        }
        menu.IsOpen = true;
    }

    private void ShowAssistanceBar(string name, bool owner)
    {
        var bar = new Window { Title = "CHAT · Uzaktan yardım", WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize, SizeToContent = SizeToContent.Height, Width = 460,
            Topmost = true, ShowInTaskbar = true, Background = ChatTheme.PanelBg,
            WindowStartupLocation = WindowStartupLocation.Manual, Top = SystemParameters.WorkArea.Top + 8,
            Left = SystemParameters.WorkArea.Left + Math.Max(0, (SystemParameters.WorkArea.Width - 460) / 2) };
        assistanceBar = bar;
        var body = new DockPanel { Margin = new Thickness(12, 9, 12, 9) };
        var stop = new Button { Content = owner ? "Kontrolü geri al" : "Yardımı bitir",
            Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(10, 0, 0, 0),
            Style = ControlStyles.RoundedButtonStyle(9), Background = ChatTheme.Accent,
            Foreground = ChatTheme.ReadableText(ChatTheme.Text, ChatTheme.Accent), Cursor = Cursors.Hand };
        stop.Click += (_, _) => StopAssistance();
        DockPanel.SetDock(stop, Dock.Right);
        body.Children.Add(stop);
        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        info.Children.Add(new TextBlock { Text = $"Uzaktan yardım · {name}", FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis, Foreground = ChatTheme.Text });
        var shortcut = new TextBlock { FontSize = 11, Foreground = ChatTheme.TextMuted };
        info.Children.Add(shortcut);
        body.Children.Add(info);
        bar.Content = body;
        var hwnd = new System.Windows.Interop.WindowInteropHelper(bar).EnsureHandle();
        var registered = NativeScreenMethods.RegisterHotKey(hwnd, 0x541, 0x4003, 0x51);
        if (registered) shortcut.Text = "CHAT yayını duraklatıldı · Ctrl + Alt + Q";
        else if (NativeScreenMethods.RegisterHotKey(hwnd, 0x541, 0x4003, 0x79))
        {
            registered = true;
            shortcut.Text = "CHAT yayını duraklatıldı · Ctrl + Alt + F10";
        }
        else
        {
            shortcut.Text = "Genel kısayol kapalı · Bu çubukta Esc";
            bar.PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape) { e.Handled = true; StopAssistance(); }
            };
        }
        IntPtr Hook(IntPtr handle, int msg, IntPtr key, IntPtr data, ref bool handled)
        {
            if (msg == 0x0312 && key.ToInt32() == 0x541) { handled = true; StopAssistance(); }
            return IntPtr.Zero;
        }
        var source = System.Windows.Interop.HwndSource.FromHwnd(hwnd)!;
        source.AddHook(Hook);
        bar.Closing += (_, _) =>
        {
            source.RemoveHook(Hook);
            if (registered) NativeScreenMethods.UnregisterHotKey(hwnd, 0x541);
            StopAssistance();
        };
        bar.IsVisibleChanged += (_, _) => { if (!bar.IsVisible) StopAssistance(); };
        bar.StateChanged += (_, _) => { if (bar.WindowState == WindowState.Minimized) StopAssistance(); };
        bar.Show();
    }

    private static bool ValidAssistanceTicket(byte[] data)
    {
        if (data.Length is < 100 or > 65536) return false;
        try
        {
            using var input = new MemoryStream(data, writable: false);
            using var xml = System.Xml.XmlReader.Create(input, new System.Xml.XmlReaderSettings
                { DtdProcessing = System.Xml.DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 65536 });
            var root = System.Xml.Linq.XDocument.Load(xml).Root;
            var entry = root?.Element("UPLOADDATA");
            return root?.Name == "UPLOADINFO" && root.Elements().Count() == 1 &&
                (string?)entry?.Attribute("RCTICKETENCRYPTED") == "1" &&
                !string.IsNullOrWhiteSpace((string?)entry?.Attribute("RCTICKET"));
        }
        catch (System.Xml.XmlException) { return false; }
    }

    private async Task RunAssistanceAsync(string room, string peerId, bool owner, NetworkStream? incoming = null, string? nonce = null)
    {
        bool inbound = incoming != null;
        // 1 onaydır. Eski istemciler diğer tüm yanıtları güvenli biçimde reddeder.
        static string Reason(byte code) => code switch
        {
            0 => "Karşı taraf kontrol isteğini reddetti.",
            2 => "Karşı taraf uzaktan yardım isteklerini ayarlarından kapatmış.",
            3 => "Başka bir istek açık. Biraz sonra tekrar dene.",
            4 => "Yayın bağlantısı yenilendi. Görüntü geldikten sonra tekrar dene.",
            5 => LocalHelpHint,
            6 => "Karşı bilgisayarda Windows Uzaktan Yardım kullanılamıyor.",
            7 => "Ekran sahibinin Windows ayarlarında Uzaktan Yardım kapalı.",
            8 => "Kontrol için ekran sahibinin tek bir etkin ekranı olmalı.",
            9 => "Onay süresi doldu. Yeniden istek gönderebilirsin.",
            _ => "Kontrol isteği kabul edilmedi."
        };
        async Task Decline(byte code)
        {
            if (incoming == null)
            {
                await ShowHelpNoticeAsync(Reason(code));
                return;
            }
            try { await incoming.WriteAsync(new byte[] { code }); }
            catch (IOException) { }
            catch (ObjectDisposedException) { }
        }
        if (inbound && !AppSettings.Current.AllowHelp) { await Decline(2); return; }
        var key = (room, peerId, owner);
        if (assistance != null || pendingShareDialog != null ||
            (inbound && lastHelpRequest.TryGetValue(peerId, out var last) && Environment.TickCount64 - last < 20000))
        {
            await Decline(3);
            return;
        }
        if (!peers.TryGetValue(peerId, out var peer) || !liveLinks.TryGetValue(key, out var link) ||
            link.Token.IsCancellationRequested || (inbound && link.Nonce != nonce))
        {
            await Decline(4);
            return;
        }
        if (IsLocalPeer(peer)) { await Decline(5); return; }
        if (inbound) lastHelpRequest[peerId] = Environment.TickCount64;
        using var lease = CancellationTokenSource.CreateLinkedTokenSource(link.Token);
        assistance = lease;
        var token = lease.Token;
        string? ticket = null;
        string? error = null;
        try
        {
            byte issue = 0;
            if (!File.Exists(AssistanceExe)) issue = 6;
            else if (owner && System.Windows.Forms.Screen.AllScreens.Length != 1) issue = 8;
            else if (owner && (
                Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows NT\Terminal Services", "fAllowToGetHelp", null) is 0 ||
                Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Remote Assistance", "fAllowToGetHelp", null) is 0))
                issue = 7;
            if (issue != 0)
            {
                if (inbound) { await Decline(issue); return; }
                throw new InvalidOperationException(issue switch
                {
                    6 => "Bu bilgisayarda Windows Uzaktan Yardım bulunamadı.",
                    7 => "Bu bilgisayarda Windows Uzaktan Yardım kapalı.",
                    _ => Reason(issue)
                });
            }
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(30000);
            var detail = owner
                ? $"{peer.Name} ({peer.Address}) Windows üzerinden ekranını görebilir, fare ve klavyeni kullanabilir. Parolayı yalnızca bu kişiye ayrı bir yoldan ilet. Windows ayrıca onay isteyecek."
                : $"{peer.Name} ({peer.Address}) ile Windows Uzaktan Yardım açılsın mı? Ekran sahibi onay verirse fare ve klavyeyi kullanabilirsin.";
            if (!await AskSharePermissionAsync(owner ? "Kontrol izni" : "Uzaktan yardım", detail, owner ? "İzin ver" : "Devam et", deadline.Token))
            {
                if (inbound) await Decline(deadline.IsCancellationRequested ? (byte)9 : (byte)0);
                return;
            }
            token.ThrowIfCancellationRequested();
            if (!liveLinks.TryGetValue(key, out var current) || current.Nonce != link.Nonce) return;
            using var client = inbound ? null : new TcpClient();
            NetworkStream stream;
            if (client != null)
            {
                deadline.CancelAfter(35000);
                await client.ConnectAsync(peer.Address, peer.ListenPort, deadline.Token);
                stream = client.GetStream();
                var request = new NetworkPacket { Type = owner ? "assist_offer" : "assist_request",
                    Id = myId, TargetId = peerId, RoomId = room, SequenceId = link.Nonce };
                await stream.WriteAsync(Encoding.UTF8.GetBytes(JsonUtil.Serialize(request) + "\n"), deadline.Token);
                var ready = new byte[1];
                await stream.ReadExactlyAsync(ready, deadline.Token);
                if (ready[0] != 1) throw new InvalidOperationException(Reason(ready[0]));
            }
            else
            {
                stream = incoming!;
                await stream.WriteAsync(new byte[] { 1 }, deadline.Token);
            }
            deadline.CancelAfter(30000);
            token.ThrowIfCancellationRequested();
            assistancePaused = true;
            latestScreens.Clear();
            var activeSession = privateStreams.TryGetValue(room, out var dmLink)
                ? dmLink.Session : sessions.GetValueOrDefault(room);
            if (activeSession != null && fullScreenViews.TryGetValue(activeSession, out var floating)) floating.Close();
            ShowAssistanceBar(peer.Name, owner);
            ticket = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"chat-{Guid.NewGuid():N}.msrcIncident");
            var size = new byte[4];
            void StartWindows()
            {
                token.ThrowIfCancellationRequested();
                var start = new System.Diagnostics.ProcessStartInfo(AssistanceExe) { UseShellExecute = false };
                start.ArgumentList.Add(owner ? "/saveasfile" : "/openfile");
                start.ArgumentList.Add(ticket);
                assistanceProcess = System.Diagnostics.Process.Start(start) ?? throw new InvalidOperationException("Windows Uzaktan Yardım açılamadı.");
            }
            if (owner)
            {
                StartWindows();
                byte[] bytes;
                while (true)
                {
                    await Task.Delay(200, deadline.Token);
                    if (assistanceProcess!.HasExited) throw new InvalidOperationException("Windows davet oluşturamadı veya pencere kapatıldı.");
                    if (!File.Exists(ticket)) continue;
                    try { bytes = await File.ReadAllBytesAsync(ticket, deadline.Token); }
                    catch (IOException) { continue; }
                    if (ValidAssistanceTicket(bytes)) break;
                }
                BinaryPrimitives.WriteInt32BigEndian(size, bytes.Length);
                await stream.WriteAsync(size, deadline.Token);
                await stream.WriteAsync(bytes, deadline.Token);
            }
            else
            {
                await stream.ReadExactlyAsync(size, deadline.Token);
                int count = BinaryPrimitives.ReadInt32BigEndian(size);
                if (count is < 100 or > 65536) throw new InvalidDataException();
                var bytes = new byte[count];
                await stream.ReadExactlyAsync(bytes, deadline.Token);
                if (!ValidAssistanceTicket(bytes)) throw new InvalidDataException();
                await File.WriteAllBytesAsync(ticket, bytes, deadline.Token);
                StartWindows();
            }
            var pulse = new byte[] { 1 };
            while (!assistanceProcess!.HasExited)
            {
                deadline.CancelAfter(4500);
                await stream.WriteAsync(pulse, deadline.Token);
                await stream.ReadExactlyAsync(pulse, deadline.Token);
                if (pulse[0] != 1) break;
                await Task.Delay(1000, token);
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            if (!token.IsCancellationRequested)
                error = ex switch
                {
                    InvalidOperationException => ex.Message,
                    OperationCanceledException => "Uzaktan yardım bağlantısı zaman aşımına uğradı.",
                    InvalidDataException => "Windows yardım daveti doğrulanamadı. Kontrol başlatılmadı.",
                    SocketException => "Karşı bilgisayara bağlanılamadı. Yayının hâlâ açık olduğunu kontrol et.",
                    EndOfStreamException => "Karşı taraf yardım bağlantısını kapattı.",
                    _ => "Windows Uzaktan Yardım oturumu başlatılamadı."
                };
        }
        finally
        {
            StopAssistance();
            assistanceBar?.Close();
            assistanceBar = null;
            assistanceProcess?.Dispose();
            assistanceProcess = null;
            if (ticket != null) try { File.Delete(ticket); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            assistancePaused = false;
            assistance = null;
        }
        if (error != null) await ShowHelpNoticeAsync(error);
    }

    private readonly Dictionary<string, (ChatSession Session, string Peer, bool Mine)> privateStreams = new();
    private readonly Dictionary<string, long> lastShareInvite = new();
    private Window? pendingShareDialog;
    private (string Id, string Peer, CancellationTokenSource Deadline)? pendingPrivateOffer;

    private void RefreshPrivateAction(ChatSession session)
    {
        if (session.PrivateShareButton is not { } button) return;
        var id = session.PrivateStreamId;
        bool active = id != null;
        bool viewer = id != null && privateStreams.TryGetValue(id, out var link) && !link.Mine;
        bool rejoin = viewer && session.WatchingPeerId == null;
        string label = !active ? "Ekran paylaş" : rejoin ? "Yayına dön" : viewer ? "İzlemeyi bırak"
            : shareLifetime.ContainsKey(id!) ? "Yayını durdur" : "Daveti iptal et";
        string icon = rejoin ? "M6,3 L21,12 L6,21 Z" : active ? RoomStopGeometry : RoomShareGeometry;
        button.Content = BuildRoomActionContent(label, icon, rejoin ? "RoomAccentForegroundBrush" : "LeftTextBrush");
        button.ToolTip = rejoin ? "Özel yayın devam ediyor · Tekrar izle" : label;
        System.Windows.Automation.AutomationProperties.SetName(button, label);
        button.SetResourceReference(Control.BackgroundProperty, rejoin ? "AccentBrushRes" :
            active && !viewer ? "RoomDangerBackgroundBrush" : "LeftItemHoverBrush");
    }

    private void EndPrivateStream(ChatSession session, bool notify = true)
    {
        if (session.PrivateStreamId is not { } id || !privateStreams.Remove(id, out var link)) return;
        session.PrivateStreamId = null;
        if (link.Mine) StopScreenShareCapture(id);
        if (session.WatchingPeerId != null) CloseScreenShareViewer(session);
        RefreshPrivateAction(session);
        if (!isExiting) RefreshRoomsList();
        if (notify && peers.TryGetValue(link.Peer, out var peer))
            _ = SendTcpPacketAsync(peer, new NetworkPacket
            {
                Type = "private_end", TargetId = link.Peer, Id = myId, RoomId = id
            });
    }

    private async Task InvitePrivateAsync(ChatSession session)
    {
        if (session.PrivateStreamId is { } existing)
        {
            if (!privateStreams.TryGetValue(existing, out var link)) return;
            if (link.Mine) { EndPrivateStream(session); return; }
            if (session.WatchingPeerId != null) CloseScreenShareViewer(session);
            else if (peers.TryGetValue(link.Peer, out var publisher) &&
                CanReceiveSharedFile(GeneralRoomId, link.Peer, link.Peer))
                OpenScreenShareViewer(session, publisher.Id, publisher.Name);
            else EndPrivateStream(session);
            RefreshPrivateAction(session);
            return;
        }
        if (session.TargetPeerId is not { } target || !peers.TryGetValue(target, out var peer) ||
            !CanReceiveSharedFile(GeneralRoomId, target, target) || AmIGloballyKicked)
        {
            AddSystemMessage(session, "Bu kişiye şu an ulaşılamıyor.");
            return;
        }
        var selection = ShowScreenShareQualityDialog(peer.Name);
        if (selection == null || session.PrivateStreamId != null ||
            sessions.GetValueOrDefault(session.SessionId) != session ||
            !peers.TryGetValue(target, out var current) || !current.Address.Equals(peer.Address)) return;
        var id = "private:" + Guid.NewGuid().ToString("N");
        privateStreams[id] = (session, target, true);
        session.PrivateStreamId = id;
        RefreshPrivateAction(session);
        try
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(33));
            using var client = new TcpClient();
            await client.ConnectAsync(peer.Address, peer.ListenPort, deadline.Token);
            if (session.PrivateStreamId != id) return;
            var stream = client.GetStream();
            var offer = new NetworkPacket { Type = "private_offer", TargetId = target, Id = myId, RoomId = id };
            await stream.WriteAsync(Encoding.UTF8.GetBytes(JsonUtil.Serialize(offer) + "\n"), deadline.Token);
            var response = new byte[1];
            await stream.ReadExactlyAsync(response, deadline.Token);
            if (session.PrivateStreamId != id) return;
            if (response[0] != 1 || !CanReceiveSharedFile(GeneralRoomId, target, target) ||
                !peers[target].Address.Equals(peer.Address))
            {
                EndPrivateStream(session, false);
                AddSystemMessage(session, "Özel yayın daveti kabul edilmedi.");
                return;
            }
            _screenShareQuality = selection.Value.Quality;
            StartScreenShareCapture(session, selection.Value.Device);
            AddBroadcastCard(session, session.PrivateShareButton!);
            RefreshRoomsList();
            RefreshPrivateAction(session);
            await stream.WriteAsync(new byte[] { 1 }, deadline.Token);
            // İzleyici ayrılınca yalnızca görüntü bağlantısı kapanır. Yakalama
            // izleyici veya önizleme yokken zaten beklemededir.
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            if (session.PrivateStreamId != id) return;
            EndPrivateStream(session);
            AddSystemMessage(session, "Davet süresi doldu veya bağlantı kurulamadı. İki cihazda da güncel CHAT sürümünü kullanın.");
        }
    }

    private async Task ShowHelpNoticeAsync(string text)
    {
        if (!isExiting && IsVisible)
            await AskSharePermissionAsync("Uzaktan yardım", text, "Tamam", CancellationToken.None, notice: true);
    }

    private async Task<bool> AskSharePermissionAsync(string title, string detail, string accept, CancellationToken token, bool notice = false)
    {
        if (pendingShareDialog != null || token.IsCancellationRequested) return false;
        var result = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var dialog = new Window { Title = title, Width = 380, SizeToContent = SizeToContent.Height,
            Owner = fullScreenViews.Values.FirstOrDefault(w => w.IsActive) ?? this, WindowStartupLocation = WindowStartupLocation.CenterOwner, ResizeMode = ResizeMode.NoResize,
            Background = ChatTheme.PanelBg, ShowInTaskbar = false };
        var stack = new StackPanel { Margin = new Thickness(20) };
        dialog.Content = stack;
        stack.Children.Add(new TextBlock { Text = title, FontSize = 17, FontWeight = FontWeights.SemiBold, Foreground = ChatTheme.Text });
        stack.Children.Add(new TextBlock { Text = detail, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,10,0,18),
            Foreground = ChatTheme.Text });
        var row = new UniformGrid { Columns = notice ? 1 : 2 };
        stack.Children.Add(row);
        bool allowed = false;
        foreach (bool yes in new[] { false, true })
        {
            if (notice && !yes) continue;
            var b = new Button { Content = yes ? accept : "Reddet", Height = 36, Margin = new Thickness(3),
                Style = ControlStyles.RoundedButtonStyle(9), Background = yes ? ChatTheme.Accent : ChatTheme.InputBg,
                Foreground = yes ? ChatTheme.ReadableText(ChatTheme.Text, ChatTheme.Accent) : ChatTheme.Text, Cursor = Cursors.Hand };
            b.Click += (_, _) => { allowed = yes; dialog.Close(); };
            row.Children.Add(b);
        }
        dialog.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) dialog.Close(); };
        dialog.Closed += (_, _) => { pendingShareDialog = null; result.TrySetResult(allowed); };
        DialogKit.ApplyWindowStyle(dialog);
        pendingShareDialog = dialog;
        try
        {
            using var cancel = token.Register(() => Dispatcher.InvokeAsync(() => { if (dialog.IsVisible) dialog.Close(); }));
            dialog.Show();
            return await result.Task && !token.IsCancellationRequested;
        }
        finally { if (pendingShareDialog == dialog) pendingShareDialog = null; }
    }

    private async Task ReceivePrivateOfferAsync(NetworkStream stream, string id, PeerInfo peer)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        bool Available() => AppSettings.Current.AllowInvites && !AmIGloballyKicked && CanReceiveSharedFile(GeneralRoomId, peer.Id, peer.Id)
            && peers[peer.Id].Address.Equals(peer.Address) && sessions.GetValueOrDefault($"dm_{peer.Id}")?.PrivateStreamId == null;
        bool accept = false;
        if (Available() && (!lastShareInvite.TryGetValue(peer.Id, out var last) || Environment.TickCount64 - last > 15000))
        {
            lastShareInvite[peer.Id] = Environment.TickCount64;
            if (pendingShareDialog != null || assistance != null) return;
            pendingPrivateOffer = (id, peer.Id, deadline);
            try
            {
                accept = await AskSharePermissionAsync("Özel ekran paylaşımı",
                    $"{peer.Name} ({peer.Address}) kendi ekranını göstermek istiyor. Bu davet 30 saniye geçerli.",
                    "İzlemeye başla", deadline.Token);
            }
            finally { pendingPrivateOffer = null; }
        }
        accept &= Available();
        await stream.WriteAsync(new byte[] { accept ? (byte)1 : (byte)0 }, deadline.Token);
        if (!accept) return;
        var ready = new byte[1];
        await stream.ReadExactlyAsync(ready, deadline.Token);
        if (ready[0] != 1 || !Available() || privateStreams.ContainsKey(id)) return;
        var session = GetOrCreatePeerSession(peer.Id, peer.Name);
        privateStreams[id] = (session, peer.Id, false);
        session.PrivateStreamId = id;
        ChatTabs.SelectedItem = session.Tab;
        OpenScreenShareViewer(session, peer.Id, peer.Name);
        RefreshPrivateAction(session);
        RefreshRoomsList();
    }

    private void ToggleMyScreenShareInRoom(ChatSession session, Button shareButton)
    {
        if (string.IsNullOrWhiteSpace(session.RoomId) || session.RoomId == GeneralRoomId)
            return;

        if (!roomScreenSharers.TryGetValue(session.RoomId, out var set))
        {
            set = new HashSet<string>();
            roomScreenSharers[session.RoomId] = set;
        }

        bool isNowSharing;
        if (set.Contains(myId))
        {
            set.Remove(myId);
            isNowSharing = false;
            StopScreenShareCapture(session.RoomId);

            // Kendi ekran paylaşımını durduranın önizleme/izleme alanını da kapat.
            if (string.Equals(session.WatchingPeerId, myId, StringComparison.OrdinalIgnoreCase))
            {
                CloseScreenShareViewer(session);
                session.WatchingPeerId = null;
            }
        }
        else
        {
            var selectedQuality = ShowScreenShareQualityDialog();
            if (selectedQuality == null)
            {
                // Kullanıcı iptal etti veya pencereyi kapattı — paylaşımı başlatma.
                return;
            }

            if (!joinedRoomIds.Contains(session.RoomId) || sessions.GetValueOrDefault(session.RoomId) != session) return;
            _screenShareQuality = selectedQuality.Value.Quality;
            set.Add(myId);
            isNowSharing = true;

            StartScreenShareCapture(session, selectedQuality.Value.Device);
            AddBroadcastCard(session,shareButton);
        }

        shareButton.Content = BuildRoomActionContent(isNowSharing ? "Yayını Durdur" : "Ekran Paylaş",
            isNowSharing ? RoomStopGeometry : RoomShareGeometry, "RoomAccentForegroundBrush");
        RefreshRoomMemberList(session);
        _ = BroadcastScreenShareStateAsync(session.RoomId, isNowSharing);
    }

    private (ScreenShareQuality Quality, string Device)? ShowScreenShareQualityDialog(string? recipient = null)
    {
        var dialog = new Window
        {
            Title = "CHAT · Ekran paylaşımı",
            Width = Math.Min(500, SystemParameters.WorkArea.Width - 24),
            MaxHeight = Math.Max(280, SystemParameters.WorkArea.Height - 26),
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.NoResize,
            Background = ChatTheme.WindowBg,
            WindowStyle = WindowStyle.ToolWindow,
            Owner = this
        };

        var root = new Border { Background = ChatTheme.PanelBg, Padding = new Thickness(20) };
        var stack = new StackPanel();

        stack.Children.Add(new TextBlock
        {
            Text = "Paylaşılacak ekran",
            Foreground = ChatTheme.Text,
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 14)
        });

        var displays = System.Windows.Forms.Screen.AllScreens.OrderByDescending(x => x.Primary).ToArray();
        if (displays.Length == 0) return null;
        int selected = 0;
        var selector = new UniformGrid { Columns = displays.Length == 1 ? 1 : 2, Margin = new Thickness(0,0,0,8) };
        stack.Children.Add(selector);
        var previews = new List<Image>();
        var labels = new List<TextBlock>();
        void MarkScreen(int index)
        {
            selected = index;
            for (int j = 0; j < displays.Length; j++)
            {
                var screen = displays[j];
                var button = (Button)selector.Children[j];
                button.BorderBrush = j == selected ? ChatTheme.Accent : ChatTheme.Border;
                button.Background = j == selected ? ChatTheme.BgActiveRoomBrush : ChatTheme.CardBg;
                labels[j].Text = $"{(j == selected ? "✓  " : "")}Ekran {j+1}{(screen.Primary ? " · Ana" : "")}   {screen.Bounds.Width} × {screen.Bounds.Height}";
            }
        }
        for (int i = 0; i < displays.Length; i++)
        {
            int index = i;
            var content = new StackPanel();
            var preview = new Image { Height = 108, Stretch = Stretch.Uniform };
            var label = new TextBlock { Foreground = ChatTheme.Text, TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0,6,0,0), FontSize = 12, TextWrapping = TextWrapping.Wrap };
            labels.Add(label);
            previews.Add(preview);
            content.Children.Add(preview);
            content.Children.Add(label);
            var button = new Button { Content = content, Style = ControlStyles.RoundedButtonStyle(11),
                BorderThickness = new Thickness(2), Padding = new Thickness(6), Cursor = Cursors.Hand, Margin = new Thickness(3),
                HorizontalContentAlignment = HorizontalAlignment.Stretch, Foreground = ChatTheme.Text };
            button.Click += (_, _) => MarkScreen(index);
            selector.Children.Add(button);
        }
        MarkScreen(0);
        var warning = new TextBlock { Foreground = ChatTheme.TextMuted, FontSize = 12, TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(3,0,3,10), Text = "Önizlemeler yalnızca bu cihazda görünür." };
        stack.Children.Add(warning);
        bool reading = false;
        var refresh = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        async void UpdatePreviews(object? sender, EventArgs args)
        {
            if (reading || !dialog.IsVisible || assistancePaused) return;
            reading = true;
            try
            {
                bool bad = false;
                for (int i=0; i<displays.Length && dialog.IsVisible; i++)
                {
                    string device = displays[i].DeviceName;
                    var source = await Task.Run(() =>
                    {
                        var bytes = CaptureScreenJpeg(device, 320, 65);
                        return bytes == null ? null : DecodeScreen(bytes);
                    });
                    if (!dialog.IsVisible) break;
                    previews[i].Source = source;
                    if (i == selected) bad = source == null || IsBlackScreen(source);
                }
                warning.Text = bad ? "Seçilen ekran boş görünüyor. Paylaşmadan önce kontrol et." : "Önizlemeler yalnızca bu cihazda görünür.";
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); warning.Text = "Önizleme alınamadı."; }
            finally { reading = false; }
        }
        refresh.Tick += UpdatePreviews;
        dialog.Loaded += (_, _) => { refresh.Start(); UpdatePreviews(null, EventArgs.Empty); };
        dialog.Closed += (_, _) => refresh.Stop();
        var selectedQuality = (ScreenShareQuality)Math.Clamp(AppSettings.Current.Quality, 0, 2);

        static Button QualityCard(ScreenShareQuality value, Brush color, string label, string info, bool isSelected)
        {
            var card = new Button
            {
                Content = BuildQualityCardContent(value, color, label, info),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Height = 62,
                Margin = new Thickness(0, 0, 0, 10),
                Background = isSelected ? ChatTheme.BgActiveRoomBrush : ChatTheme.InputBg,
                BorderBrush = isSelected ? ChatTheme.Accent : ChatTheme.InputBorder,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(12, 8, 12, 8),
                Cursor = Cursors.Hand,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                VerticalContentAlignment = VerticalAlignment.Center,
                Style = ControlStyles.RoundedButtonStyle(8),
                Tag = value
            };
            return card;
        }

        var cardKaliteli = QualityCard(ScreenShareQuality.Kaliteli, ChatTheme.PositiveBrush, "Kaliteli", "En fazla 1920 px · 30 FPS", selectedQuality == ScreenShareQuality.Kaliteli);
        var cardOrta = QualityCard(ScreenShareQuality.Orta, ChatTheme.Accent, "Dengeli", "En fazla 1440 px · 25 FPS", selectedQuality == ScreenShareQuality.Orta);
        var cardDusuk = QualityCard(ScreenShareQuality.Dusuk, ChatTheme.GoldTextBrush, "Veri tasarrufu", "En fazla 960 px · 18 FPS", selectedQuality == ScreenShareQuality.Dusuk);

        void ApplyCardSelection(Button chosen)
        {
            foreach (var c in new[] { cardKaliteli, cardOrta, cardDusuk })
            {
                bool sel = ReferenceEquals(c, chosen);
                c.Background = sel ? ChatTheme.BgActiveRoomBrush : ChatTheme.InputBg;
                c.BorderBrush = sel ? ChatTheme.Accent : ChatTheme.InputBorder;

                selectedQuality = sel ? (ScreenShareQuality)c.Tag! : selectedQuality;
            }
        }

        cardKaliteli.Click += (_, _) => ApplyCardSelection(cardKaliteli);
        cardOrta.Click += (_, _) => ApplyCardSelection(cardOrta);
        cardDusuk.Click += (_, _) => ApplyCardSelection(cardDusuk);

        stack.Children.Add(new TextBlock { Text = recipient == null ? "Odadaki izleyiciler ekranının tamamını görecek." : $"Seçilen ekran yalnızca {recipient} kabul ederse paylaşılacak.",
            TextWrapping = TextWrapping.Wrap, Foreground = ChatTheme.TextMuted, Margin = new Thickness(0, 0, 0, 14) });
        stack.Children.Add(cardKaliteli);
        stack.Children.Add(cardOrta);
        stack.Children.Add(cardDusuk);

        var buttonRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 10, 0, 0)
        };

        var cancelBtn = new Button
        {
            Content = "Vazgeç",
            Width = 96,
            Height = 32,
            Margin = new Thickness(0, 0, 8, 0),
            Background = ChatTheme.CardBg,
            Foreground = ChatTheme.Text,
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand,
            Style = ControlStyles.RoundedButtonStyle()
        };
        cancelBtn.Click += (_, _) => dialog.DialogResult = false;

        var okBtn = new Button
        {
            Content = recipient == null ? "Başlat" : "Davet et",
            Width = 100,
            Height = 32,
            Background = ChatTheme.Accent,
            Foreground = ChatTheme.AccentForeground,
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand,
            Style = ControlStyles.RoundedButtonStyle()
        };
        okBtn.Click += (_, _) =>
        {
            if (!System.Windows.Forms.Screen.AllScreens.Any(d => d.DeviceName == displays[selected].DeviceName))
            {
                warning.Text = "Seçilen ekran çıkarıldı. Pencereyi kapatıp tekrar aç.";
                return;
            }
            dialog.DialogResult = true;
        };

        buttonRow.Children.Add(cancelBtn);
        buttonRow.Children.Add(okBtn);

        stack.Children.Add(buttonRow);
        root.Child = new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        dialog.Content = root;
        dialog.Loaded += (_, _) => ((Button)selector.Children[0]).Focus();

        DialogKit.ApplyWindowStyle(dialog);
        if (dialog.ShowDialog() == true)
        {
            return (selectedQuality, displays[selected].DeviceName);
        }

        return null;
    }

    private static object BuildQualityCardContent(ScreenShareQuality value, Brush color, string label, string info)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var dot = new Ellipse
        {
            Width = 14,
            Height = 14,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 12, 0),
            Fill = color
        };
        Grid.SetColumn(dot, 0);

        var textStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var labelText = new TextBlock
        {
            Text = label,
            FontSize = 14,
            FontWeight = FontWeights.Bold,
            Foreground = ChatTheme.Text,
            VerticalAlignment = VerticalAlignment.Center
        };
        var infoText = new TextBlock
        {
            Text = info,
            FontSize = 11,
            Foreground = ChatTheme.TextMuted,
            VerticalAlignment = VerticalAlignment.Center
        };
        textStack.Children.Add(labelText);
        textStack.Children.Add(infoText);
        Grid.SetColumn(textStack, 1);

        grid.Children.Add(dot);
        grid.Children.Add(textStack);
        return grid;
    }

    private static BitmapImage DecodeScreen(byte[] bytes)
    {
        using var ms = new MemoryStream(bytes, writable: false);
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = ms;
        image.EndInit();
        image.Freeze();
        return image;
    }

    // Inspect actual pixels on the decode worker. A dark UI or a small bright detail
    // must not be mistaken for a blank frame. Stop at the first non-black pixel.
    private static bool IsBlackScreen(BitmapSource frame)
    {
        var pixels = frame.Format == PixelFormats.Bgr24 || frame.Format == PixelFormats.Gray8
            ? frame : new FormatConvertedBitmap(frame, PixelFormats.Bgr24, null, 0);
        int stride = checked(pixels.PixelWidth * (pixels.Format.BitsPerPixel / 8));
        const int rows = 16;
        var buffer = System.Buffers.ArrayPool<byte>.Shared.Rent(checked(stride * rows));
        try
        {
            for (int y = 0; y < pixels.PixelHeight; y += rows)
            {
                int count = Math.Min(rows, pixels.PixelHeight - y);
                pixels.CopyPixels(new Int32Rect(0, y, pixels.PixelWidth, count), buffer, stride, 0);
                if (buffer.AsSpan(0, stride * count).IndexOfAnyExcept((byte)0) >= 0) return false;
            }
            return true;
        }
        finally { System.Buffers.ArrayPool<byte>.Shared.Return(buffer); }
    }

    private static void ShowScreenStatus(ChatSession session, string text)
    {
        if (text.Length != 0 && session.ScreenStats != null) session.ScreenStats.Text = "";
        if (session.ScreenShareConnectingText is not { } label) return;
        label.Text = text;
        label.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void StartScreenShareCapture(ChatSession session, string device)
    {
        string roomId = session.PrivateStreamId ?? session.RoomId;
        StopScreenShareCapture(roomId);
        var lifetime = new CancellationTokenSource();
        shareLifetime[roomId] = lifetime;
        var token = lifetime.Token;
        session.BroadcastQuality = _screenShareQuality;
        session.SlowUntil = 0;
        bool busy = false;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
        timer.Tick += async (_, _) =>
        {
            if (busy || token.IsCancellationRequested) return;
            busy = true;
            try
            {
                bool previewVisible = session.WatchingPeerId == myId && session.ScreenShareImage?.IsVisible == true;
                if (!previewVisible && !screenReaders.Keys.Any(k => k.Room == roomId))
                {
                    latestScreens.Remove(roomId);
                    return;
                }
                if (assistancePaused)
                {
                    if (previewVisible)
                    {
                        session.ScreenShareImage!.Source = null;
                        ShowScreenStatus(session, "Uzaktan yardım sırasında yayın duraklatıldı.");
                    }
                    return;
                }
                bool slow = session.SlowUntil > Environment.TickCount64;
                var (width, quality, interval) = session.BroadcastQuality switch
                {
                    ScreenShareQuality.Kaliteli when !slow => (1920, 80, 34),
                    ScreenShareQuality.Dusuk => (960, 40, slow ? 95 : 55),
                    _ when slow => (960, 48, 65),
                    _ => (1440, 60, 40)
                };
                if (timer.Interval.TotalMilliseconds != interval) timer.Interval = TimeSpan.FromMilliseconds(interval);
                var bytes = await Task.Run(() => CaptureScreenJpeg(device, width, quality));
                if (token.IsCancellationRequested || assistancePaused) return;
                if (bytes == null || bytes.Length == 0 || bytes.Length > MaxScreenBytes)
                {
                    latestScreens.Remove(roomId);
                    timer.Interval = TimeSpan.FromMilliseconds(650);
                    if (session.WatchingPeerId == myId)
                    {
                        if (session.ScreenShareImage != null) session.ScreenShareImage.Source = null;
                        ShowScreenStatus(session, System.Windows.Forms.Screen.AllScreens.Any(d => d.DeviceName == device)
                            ? "Görüntü alınamadı · Yeniden deneniyor…"
                            : "Paylaşılan ekran çıkarıldı · Yayını durdurup başka bir ekran seç.");
                    }
                    return;
                }
                if (!latestScreens.TryGetValue(roomId, out var last) || !last.AsSpan().SequenceEqual(bytes))
                    latestScreens[roomId] = bytes;
                else if (session.ScreenShareImage?.Source != null) return;
                if (session.WatchingPeerId != myId || session.ScreenShareImage == null || !session.ScreenShareImage.IsVisible) return;
                var (preview, blank) = await Task.Run(() =>
                {
                    var decoded = DecodeScreen(bytes);
                    return (decoded, IsBlackScreen(decoded));
                });
                if (token.IsCancellationRequested || session.WatchingPeerId != myId) return;
                session.ScreenShareImage.Source = preview;
                UpdateViewerCount(roomId);
                ShowScreenStatus(session, blank ? "Ekran siyah görünüyor · Paylaştığın ekranı kontrol et." : "");
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[ScreenCapture] {ex.Message}"); }
            finally { busy = false; }
        };
        myScreenShareTimers[roomId] = timer;
        timer.Start();
    }

    private void StopScreenShareCapture(string roomId)
    {
        if (broadcastCards.Remove(roomId,out var item))
        {
            item.Clock.Stop();
            BroadcastCards.Children.Remove(item.Card);
        }
        if (myScreenShareTimers.Remove(roomId, out var timer)) timer.Stop();
        if (shareLifetime.Remove(roomId, out var life)) { life.Cancel(); life.Dispose(); }
        latestScreens.Remove(roomId);
    }

    private Task<bool> SendScreenStateAsync(string roomId, PeerInfo peer, bool live) =>
        SendTcpPacketAsync(peer, new NetworkPacket
        {
            Type = "screen_state", Id = myId, Name = username, RoomId = roomId,
            TargetId = peer.Id, Text = live ? "start" : "stop"
        });

    private Task BroadcastScreenShareStateAsync(string roomId, bool isSharing) =>
        Task.WhenAll(peers.Values.Where(p => CanReceiveSharedFile(roomId, null, p.Id)).ToArray()
            .Select(p => SendScreenStateAsync(roomId, p, isSharing)));

    // One persistent connection per viewer. Frames are length-prefixed JPEGs, not JSON.
    private void UpdateViewerCount(string roomId)
    {
        var session = privateStreams.TryGetValue(roomId, out var direct) ? direct.Session : sessions.GetValueOrDefault(roomId);
        if (session != null && session.WatchingPeerId == myId &&
            session.ScreenStats is { } stats)
        {
            var count = screenReaders.Keys.Count(k => k.Room == roomId);
            string label = $"{count} izleyici";
            if (stats.Text != label) stats.Text = label;
        }
    }

    private async Task ServeScreenAsync(NetworkStream stream, string room, string viewer, IPAddress address, string? linkNonce)
    {
        bool Allowed() => peers.TryGetValue(viewer, out var peer) && peer.Address.Equals(address) &&
            (privateStreams.TryGetValue(room, out var direct)
                ? direct.Mine && direct.Peer == viewer && CanReceiveSharedFile(GeneralRoomId, direct.Peer, viewer)
                : room != GeneralRoomId && CanReceiveSharedFile(room, null, viewer));
        if (!Allowed() || !shareLifetime.TryGetValue(room, out var life)) return;
        var key = (room, viewer);
        if (screenReaders.Remove(key, out var old)) old.Cancel();
        using var reader = CancellationTokenSource.CreateLinkedTokenSource(life.Token);
        screenReaders[key] = reader;
        UpdateViewerCount(room);
        var token = reader.Token;
        if (linkNonce is { Length: 32 }) liveLinks[(room, viewer, true)] = (linkNonce, token);
        var length = new byte[4];
        byte[]? previous = null;
        long sent = 0;
        try
        {
            while (!token.IsCancellationRequested && Allowed())
            {
                if (assistancePaused)
                {
                    BinaryPrimitives.WriteInt32BigEndian(length, 0);
                    reader.CancelAfter(4000);
                    await stream.WriteAsync(length, token);
                    reader.CancelAfter(Timeout.Infinite);
                    await Task.Delay(800, token);
                    continue;
                }
                if (!latestScreens.TryGetValue(room, out var frame) ||
                    (ReferenceEquals(frame, previous) && Environment.TickCount64 - sent < 1500))
                {
                    await Task.Delay(20, token);
                    continue;
                }
                BinaryPrimitives.WriteInt32BigEndian(length, frame.Length);
                reader.CancelAfter(4000);
                long writeStart = Environment.TickCount64;
                await stream.WriteAsync(length, token);
                await stream.WriteAsync(frame, token);
                reader.CancelAfter(Timeout.Infinite);
                if (Environment.TickCount64 - writeStart > 230)
                {
                    var publisher = privateStreams.TryGetValue(room, out var link) ? link.Session : sessions.GetValueOrDefault(room);
                    if (publisher != null) publisher.SlowUntil = Environment.TickCount64 + 4500;
                }
                previous = frame;
                sent = Environment.TickCount64;
            }
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or SocketException or ObjectDisposedException) { }
        finally
        {
            reader.Cancel();
            if (screenReaders.GetValueOrDefault(key) == reader)
            {
                liveLinks.Remove((room, viewer, true));
                screenReaders.Remove(key);
            }
            UpdateViewerCount(room);
        }
    }

    private async Task WatchScreenAsync(ChatSession session, string peerId, CancellationTokenSource view)
    {
        var token = view.Token;
        int failures = 0;
        var expiry = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        expiry.Tick += (_, _) =>
        {
            expiry.Stop();
            if (!token.IsCancellationRequested && session.WatchingPeerId == peerId && failures > 0 &&
                session.ScreenShareImage != null) session.ScreenShareImage.Source = null;
        };
        try
        {
            while (!token.IsCancellationRequested && session.WatchingPeerId == peerId)
            {
                var roomKey = session.PrivateStreamId ?? session.RoomId;
                var linkKey = (roomKey, peerId, false);
                var nonce = Guid.NewGuid().ToString("N");
                using var connection = CancellationTokenSource.CreateLinkedTokenSource(token);
                try
                {
                    if (!peers.TryGetValue(peerId, out var peer)) throw new IOException("Yayıncı çevrimdışı.");
                    using var client = new TcpClient { NoDelay = true };
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                    timeout.CancelAfter(4500);
                    await client.ConnectAsync(peer.Address, peer.ListenPort, timeout.Token);
                    using var stream = client.GetStream();
                    var request = new NetworkPacket { Type = "screen_watch", Id = myId, TargetId = peerId, RoomId = roomKey, SequenceId = nonce };
                    await stream.WriteAsync(Encoding.UTF8.GetBytes(JsonUtil.Serialize(request) + "\n"), timeout.Token);
                    var length = new byte[4];
                    long sampled = Environment.TickCount64;
                    int frames = 0;
                    while (!token.IsCancellationRequested)
                    {
                        timeout.CancelAfter(5000);
                        await stream.ReadExactlyAsync(length, timeout.Token);
                        int size = BinaryPrimitives.ReadInt32BigEndian(length);
                        if (size == 0)
                        {
                            expiry.Stop();
                            failures = 0;
                            if (session.ScreenShareImage != null) session.ScreenShareImage.Source = null;
                            ShowScreenStatus(session, "Uzaktan yardım sırasında yayın duraklatıldı.");
                            continue;
                        }
                        if (size < 0 || size > MaxScreenBytes) throw new InvalidDataException("Görüntü boyutu geçersiz.");
                        var bytes = new byte[size];
                        await stream.ReadExactlyAsync(bytes, timeout.Token);
                        timeout.CancelAfter(Timeout.Infinite);
                        var (frame, blank) = await Task.Run(() =>
                        {
                            var decoded = DecodeScreen(bytes);
                            return (decoded, IsBlackScreen(decoded));
                        }, token);
                        if (token.IsCancellationRequested || session.WatchingPeerId != peerId) return;
                        expiry.Stop();
                        failures = 0;
                if (blank)
                {
                    if (session.ScreenShareImage != null) session.ScreenShareImage.Source = frame;
                    ShowScreenStatus(session, "Yayın bağlı · Seçilen ekran siyah görünüyor.");
                    continue;
                }
                        liveLinks[linkKey] = (nonce, connection.Token);
                        if (session.ScreenShareImage != null) session.ScreenShareImage.Source = frame;
                        frames++;
                        long elapsed = Environment.TickCount64 - sampled;
                        if (session.ScreenStats is { } stats && (elapsed >= 1000 || stats.Text.Length == 0))
                        {
                            stats.Text = $"{frame.PixelWidth} × {frame.PixelHeight}";
                            if (elapsed >= 1000)
                            {
                                if (frames > 1) stats.Text += $" · {frames * 1000.0 / elapsed:0} FPS";
                                frames = 0;
                                sampled = Environment.TickCount64;
                            }
                        }
                        ShowScreenStatus(session, "");
                    }
                }
                catch (Exception ex) when (!token.IsCancellationRequested)
                {
                    connection.Cancel();
                    System.Diagnostics.Debug.WriteLine($"[ScreenView] {ex.Message}");
                    if (++failures == 1 && session.ScreenShareImage?.Source != null) expiry.Start();
                    ShowScreenStatus(session, failures >= 4
                        ? "Yayın alınamıyor · Yayıncı bağlantısını ve ekran seçimini kontrol etmeli. Yeniden deneniyor…"
                        : "Bağlantı kesildi · Yeniden bağlanılıyor…");
                    if (failures >= 8 && session.PrivateStreamId != null)
                    {
                        EndPrivateStream(session);
                        AddSystemMessage(session, "Özel yayın bağlantısı kesildi.");
                        return;
                    }
                    await Task.Delay(failures == 1 ? 350 : 1200, token);
                }
                finally
                {
                    connection.Cancel();
                    if (liveLinks.GetValueOrDefault(linkKey).Nonce == nonce) liveLinks.Remove(linkKey);
                }
            }
        }
        catch (Exception) when (token.IsCancellationRequested) { }
        finally
        {
            expiry.Stop();
            if (screenViews.GetValueOrDefault(session) == view) screenViews.Remove(session);
            view.Dispose();
        }
    }

    private void HandleRemoteScreenShareState(string roomId, string peerId, string peerName, string state)
    {
        if (string.IsNullOrWhiteSpace(roomId) || string.IsNullOrWhiteSpace(peerId) || peerId == myId ||
            !joinedRoomIds.Contains(roomId) || roomId == GeneralRoomId)
            return;

        Dispatcher.Invoke(() =>
        {
            if (!roomScreenSharers.TryGetValue(roomId, out var set))
            {
                set = new HashSet<string>();
                roomScreenSharers[roomId] = set;
            }

            bool started = string.Equals(state, "start", StringComparison.OrdinalIgnoreCase);
            if (started)
                set.Add(peerId);
            else
                set.Remove(peerId);

            if (sessions.TryGetValue(roomId, out var session))
            {
                RefreshRoomMemberList(session);

                if (!started && string.Equals(session.WatchingPeerId, peerId, StringComparison.OrdinalIgnoreCase))
                {
                    CloseScreenShareViewer(session);
                    AddSystemMessage(session, $"{peerName} ekran paylaşımını durdurdu.");
                }
            }
        });
    }

    private void HandleLegacyScreenFrame(string roomId, string peerId)
    {
        if (!sessions.TryGetValue(roomId, out var session) || session.WatchingPeerId != peerId ||
            !screenViews.Remove(session, out var view)) return;
        view.Cancel();
        if (session.ScreenShareImage != null) session.ScreenShareImage.Source = null;
        ShowScreenStatus(session, "Yayını izlemek için paylaşan kişinin CHAT sürümünü güncellemesi gerekiyor.");
    }

    private static byte[]? CaptureScreenJpeg(string device, int maxWidth, int quality, bool plain = false)
    {
        var display = System.Windows.Forms.Screen.AllScreens.FirstOrDefault(x => x.DeviceName == device);
        if (display == null) return null;
        var bounds = display.Bounds;
        int width = bounds.Width;
        int height = bounds.Height;
        if (width <= 0 || height <= 0)
            return null;

        IntPtr hDesktop = IntPtr.Zero;
        IntPtr hMemDc = IntPtr.Zero;
        IntPtr hBitmap = IntPtr.Zero;
        IntPtr hOldObj = IntPtr.Zero;

        try
        {
            hDesktop = NativeScreenMethods.GetDC(IntPtr.Zero);
            if (hDesktop == IntPtr.Zero)
                return null;

            hMemDc = NativeScreenMethods.CreateCompatibleDC(hDesktop);
            if (hMemDc == IntPtr.Zero)
                return null;

            hBitmap = NativeScreenMethods.CreateCompatibleBitmap(hDesktop, width, height);
            if (hBitmap == IntPtr.Zero)
                return null;

            hOldObj = NativeScreenMethods.SelectObject(hMemDc, hBitmap);
            if (hOldObj == IntPtr.Zero || hOldObj == new IntPtr(-1)) return null;
            bool ok = NativeScreenMethods.BitBlt(
                hMemDc, 0, 0, width, height,
                hDesktop, bounds.Left, bounds.Top,
                plain ? NativeScreenMethods.SRCCOPY : NativeScreenMethods.SRCCOPY | NativeScreenMethods.CAPTUREBLT);

            if (!ok)
                ok = NativeScreenMethods.BitBlt(hMemDc, 0, 0, width, height,
                    hDesktop, bounds.Left, bounds.Top, NativeScreenMethods.SRCCOPY);
            if (!ok || NativeScreenMethods.SelectObject(hMemDc, hOldObj) == IntPtr.Zero)
                return null;
            hOldObj = IntPtr.Zero;

            var source = System.Windows.Interop.Imaging.CreateBitmapSourceFromHBitmap(
                hBitmap,
                IntPtr.Zero,
                Int32Rect.Empty,
                System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());

            // Retry an empty layered capture once without CAPTUREBLT. Keep the same selected monitor.
            if (!plain && IsBlackScreen(source))
                return CaptureScreenJpeg(device, maxWidth, quality, true);
            System.Windows.Media.Imaging.BitmapSource finalSource = source;
            if (source.PixelWidth > maxWidth && source.PixelWidth > 0)
            {
                double scale = (double)maxWidth / source.PixelWidth;
                finalSource = new System.Windows.Media.Imaging.TransformedBitmap(
                    source,
                    new ScaleTransform(scale, scale));
            }

            var encoder = new System.Windows.Media.Imaging.JpegBitmapEncoder
            {
                QualityLevel = Math.Clamp(quality, 20, 95)
            };
            encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(finalSource));

            using var ms = new MemoryStream();
            encoder.Save(ms);
            return ms.ToArray();
        }
        catch
        {
            return null;
        }
        finally
        {
            if (hOldObj != IntPtr.Zero && hMemDc != IntPtr.Zero)
                NativeScreenMethods.SelectObject(hMemDc, hOldObj);
            if (hBitmap != IntPtr.Zero)
                NativeScreenMethods.DeleteObject(hBitmap);
            if (hMemDc != IntPtr.Zero)
                NativeScreenMethods.DeleteDC(hMemDc);
            if (hDesktop != IntPtr.Zero)
                NativeScreenMethods.ReleaseDC(IntPtr.Zero, hDesktop);
        }
    }

    private static class NativeScreenMethods
    {
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        internal static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint key);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        internal static extern bool UnregisterHotKey(IntPtr hwnd, int id);

        internal const int SRCCOPY = 0x00CC0020;
        internal const int CAPTUREBLT = 0x40000000;

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        internal static extern IntPtr GetDC(IntPtr hWnd);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        internal static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

        [System.Runtime.InteropServices.DllImport("gdi32.dll")]
        internal static extern IntPtr CreateCompatibleDC(IntPtr hdc);

        [System.Runtime.InteropServices.DllImport("gdi32.dll")]
        internal static extern bool DeleteDC(IntPtr hdc);

        [System.Runtime.InteropServices.DllImport("gdi32.dll")]
        internal static extern IntPtr CreateCompatibleBitmap(IntPtr hdc, int nWidth, int nHeight);

        [System.Runtime.InteropServices.DllImport("gdi32.dll")]
        internal static extern IntPtr SelectObject(IntPtr hdc, IntPtr hgdiobj);

        [System.Runtime.InteropServices.DllImport("gdi32.dll")]
        internal static extern bool DeleteObject(IntPtr ho);

        [System.Runtime.InteropServices.DllImport("gdi32.dll")]
        internal static extern bool BitBlt(
            IntPtr hdcDest, int nXDest, int nYDest, int nWidth, int nHeight,
            IntPtr hdcSrc, int nXSrc, int nYSrc, int dwRop);
    }

    private void RefreshRoomMemberList(ChatSession session)
    {
        if (session.RoomMembersList == null || session.RoomId == GeneralRoomId ||
            !string.IsNullOrWhiteSpace(session.TargetPeerId))
            return;

        if (!knownRooms.TryGetValue(session.RoomId, out var room))
            return;

        string? selectedMemberId = (session.RoomMembersList.SelectedItem as RoomMemberItem)?.UserId;
        session.RoomMembersList.Items.Clear();

        var now = DateTime.Now;
        var entries = GetRoomMemberEntries(room.RoomId);

        foreach (var entry in entries)
        {
            if (entry.UserId == myId)
            {
                bool selfMuted = room.MutedUserIds.Contains(myId);
                bool selfSharing = IsUserSharingScreenInRoom(room.RoomId, myId);
                bool isOwner = myId == room.OwnerId;
                var avatar = ResolveAvatarVisual(username, isMine: true, specialColorHex: MySpecialColorHex);
                string selfRole = myId == room.OwnerId ? " 👑" : (isAdminAuthenticated || ActiveGrantPerms != AdminPerms.None ? " 🛡️" : "");
                string selfMute = selfMuted ? " 🔇" : "";
                string selfLive = selfSharing ? " 🖥️ CANLI" : "";

                session.RoomMembersList.Items.Add(new RoomMemberItem
                {
                    UserId = myId,
                    UserName = username,
                    IsSelf = true,
                    Initial = avatar.Label,
                    AvatarBrush = avatar.Fill,
                    AvatarTextBrush = avatar.LabelBrush,
                    IsOwner = isOwner,
                    RoleText = isOwner ? "Oda sahibi" : isAdminAuthenticated ? "Yönetici" :
                        ActiveGrantPerms != AdminPerms.None ? "Yetkili" : "",
                    RoleBrush = isOwner ? (Brush)Resources["RoomOwnerRoleBrush"] : ChatTheme.TextMuted,
                    StatusText = selfMuted ? "Susturuldu" : "",
                    IsSharingScreen = selfSharing,
                    ScreenBadge = selfSharing ? "CANLI" : "",
                    DisplayText = $"{username} (Sen){selfRole}{selfMute}{selfLive}",
                    NameBrush = isAdminAuthenticated
                        ? BrushFromHex(adminNameColorHex)
                        : ActiveGrantPerms != AdminPerms.None && !string.IsNullOrWhiteSpace(myGrantedColorHex)
                            ? BrushFromHex(myGrantedColorHex)
                            : ChatTheme.Text
                });
                continue;
            }

            if (!peers.TryGetValue(entry.UserId, out var p) || now - p.LastSeen > TimeSpan.FromSeconds(12))
                continue;

            bool isMuted = room.MutedUserIds.Contains(p.Id);
            bool isSharing = IsUserSharingScreenInRoom(room.RoomId, p.Id);
            bool isRoomOwner = p.Id == room.OwnerId;
            string? grantColor = GetGrantedColorFor(p.Id);
            var peerAvatar = ResolveAvatarVisual(p.Name, isMine: false,
                specialColorHex: p.IsAdmin ? p.AdminColorHex : grantColor, peerId: p.Id);
            string roleTag = p.Id == room.OwnerId ? " 👑" : (p.IsAdmin || HasGrantFor(p.Id) ? " 🛡️" : "");
            string muteTag = isMuted ? " 🔇" : "";
            string liveTag = isSharing ? " 🖥️ CANLI" : "";

            session.RoomMembersList.Items.Add(new RoomMemberItem
            {
                UserId = p.Id,
                UserName = p.Name,
                Initial = peerAvatar.Label,
                AvatarBrush = peerAvatar.Fill,
                AvatarTextBrush = peerAvatar.LabelBrush,
                IsOwner = isRoomOwner,
                RoleText = isRoomOwner ? "Oda sahibi" : p.IsAdmin ? "Yönetici" : HasGrantFor(p.Id) ? "Yetkili" : "",
                RoleBrush = isRoomOwner ? (Brush)Resources["RoomOwnerRoleBrush"] : ChatTheme.TextMuted,
                StatusText = isMuted ? "Susturuldu" : "",
                IsSharingScreen = isSharing,
                ScreenBadge = isSharing ? "CANLI" : "",
                DisplayText = $"{p.Name}{roleTag}{muteTag}{liveTag}",
                NameBrush = p.IsAdmin
                    ? (Brush)Resources["RoomOwnerRoleBrush"]
                    : HasGrantFor(p.Id) ? BrushFromHex(GetGrantedColorFor(p.Id)!) : ChatTheme.Text
            });
        }

        if (selectedMemberId != null)
            session.RoomMembersList.SelectedItem = session.RoomMembersList.Items.OfType<RoomMemberItem>()
                .FirstOrDefault(m => m.UserId == selectedMemberId);
        bool canClose = CanCloseRoom(room);
        if (session.CloseRoomButton != null)
            session.CloseRoomButton.Visibility = canClose ? Visibility.Visible : Visibility.Collapsed;
        if (session.LeaveRoomButton != null)
            session.LeaveRoomButton.Visibility = canClose ? Visibility.Collapsed : Visibility.Visible;

        if (session.InputBox != null)
        {
            bool isMutedHere = room.MutedUserIds.Contains(myId) && !IsPrivileged;
            session.InputBox.IsEnabled = !isMutedHere;
        }
    }

    private void RefreshAllRoomMemberLists()
    {
        foreach (var session in sessions.Values)
        {
            if (session.RoomId == GeneralRoomId || session.TargetPeerId != null)
                continue;

            RefreshRoomMemberList(session);
        }
    }

    private async Task KickUserFromRoomAsync(ChatSession session, RoomMemberItem member)
    {
        if (!knownRooms.TryGetValue(session.RoomId, out var room) || !CanModerateRoom(room))
        {
            MessageBox.Show("Bu odada kullanıcı atma yetkin yok.", "CHAT");
            return;
        }

        if (member.UserId == myId || member.UserId == room.OwnerId)
            return;

        room.KickedUserIds.Add(member.UserId);
        if (roomMemberIds.TryGetValue(room.RoomId, out var members))
            members.Remove(member.UserId);

        if (roomScreenSharers.TryGetValue(room.RoomId, out var sharers))
            sharers.Remove(member.UserId);

        if (string.Equals(session.WatchingPeerId, member.UserId, StringComparison.OrdinalIgnoreCase))
            CloseScreenShareViewer(session);

        RefreshRoomMemberList(session);
        RefreshRoomsList();
        AddSystemMessage(session, $"{member.UserName} odadan atıldı.");

        if (peers.TryGetValue(member.UserId, out var targetPeer))
        {
            await SendTcpPacketAsync(targetPeer, new NetworkPacket
            {
                Type = "room_kick",
                Id = myId,
                Name = username,
                IsAdmin = isAdminAuthenticated,
                AdminColorHex = MySpecialColorHex,
                TargetId = member.UserId,
                RoomId = room.RoomId,
                Text = room.Name
            });
        }

        if (room.OwnerId == myId)
            await BroadcastRoomsAsync();
    }

    private async Task ToggleMuteUserInRoomAsync(ChatSession session, RoomMemberItem member)
    {
        if (!knownRooms.TryGetValue(session.RoomId, out var room) || !CanModerateRoom(room))
        {
            MessageBox.Show("Bu odada susturma yetkin yok.", "CHAT");
            return;
        }

        if (member.UserId == myId)
            return;

        bool nowMuted;
        if (room.MutedUserIds.Contains(member.UserId))
        {
            room.MutedUserIds.Remove(member.UserId);
            nowMuted = false;
        }
        else
        {
            room.MutedUserIds.Add(member.UserId);
            nowMuted = true;
        }

        RefreshRoomMemberList(session);
        AddSystemMessage(session, nowMuted
            ? $"{member.UserName} odada susturuldu."
            : $"{member.UserName} kullanıcısının susturması kaldırıldı.");

        if (peers.TryGetValue(member.UserId, out var targetPeer))
        {
            await SendTcpPacketAsync(targetPeer, new NetworkPacket
            {
                Type = "room_mute",
                Id = myId,
                Name = username,
                IsAdmin = isAdminAuthenticated,
                AdminColorHex = MySpecialColorHex,
                TargetId = member.UserId,
                RoomId = room.RoomId,
                IsMuted = nowMuted,
                Text = room.Name
            });
        }

        if (room.OwnerId == myId)
            await BroadcastRoomsAsync();
    }

    private void OpenCreateRoomDialog()
    {
        var dialog = new Window
        {
            Title = "CHAT - Yeni Oda Oluştur",
            Width = 420,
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
            Text = "Yeni Oda",
            Foreground = ChatTheme.Text,
            FontSize = 16,
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, 0, 0, 14)
        });

        stack.Children.Add(new TextBlock
        {
            Text = "Oda Adı:",
            Foreground = ChatTheme.Text,
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 6)
        });

        var nameBox = DialogKit.Input();
        stack.Children.Add(MakeInputBox(nameBox, 40, 13.5));

        stack.Children.Add(new TextBlock
        {
            Text = "Şifre (boş bırakılırsa açık oda olur):",
            Foreground = ChatTheme.TextMuted,
            FontSize = 12,
            Margin = new Thickness(0, 12, 0, 6)
        });

        var passBox = DialogKit.PasswordBox();
        stack.Children.Add(MakePasswordBox(passBox, 40, 13.5));

        var hintText = new TextBlock
        {
            Text = "🔓  Açık oda — şifre girmeden herkes katılabilir",
            Foreground = ChatTheme.Green,
            FontSize = 11.5,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 10, 0, 0)
        };
        stack.Children.Add(hintText);

        passBox.PasswordChanged += (_, _) =>
        {
            bool locked = !string.IsNullOrEmpty(passBox.Password);
            hintText.Text = locked
                ? "🔒  Şifreli oda — katılmak için şifre gerekecek"
                : "🔓  Açık oda — şifre girmeden herkes katılabilir";
            hintText.Foreground = locked ? ChatTheme.Gold : ChatTheme.Green;
        };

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
            Height = 32,
            Margin = new Thickness(0, 0, 8, 0),
            Background = ChatTheme.CardBg,
            Foreground = ChatTheme.Text,
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand,
            Style = ControlStyles.RoundedButtonStyle()
        };
        cancelBtn.Click += (_, _) => dialog.DialogResult = false;

        var createBtn = new Button
        {
            Content = "Oluştur",
            Width = 100,
            Height = 32,
            Background = ChatTheme.Accent,
            Foreground = ChatTheme.AccentForeground,
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand,
            Style = ControlStyles.RoundedButtonStyle()
        };
        buttonRow.Children.Add(cancelBtn);
        buttonRow.Children.Add(createBtn);

        createBtn.Click += (_, _) =>
        {
            string roomName = nameBox.Text.Trim();
            if (string.IsNullOrWhiteSpace(roomName))
            {
                MessageBox.Show("Lütfen bir oda adı gir.", "CHAT");
                return;
            }

            string rawPass = passBox.Password;
            bool isLocked = !string.IsNullOrEmpty(rawPass);
            string hash = isLocked ? HashPassword(rawPass) : "";
            string roomId = $"room_{Guid.NewGuid():N}";

            knownRooms[roomId] = new RoomInfo
            {
                RoomId = roomId,
                Name = roomName,
                IsLocked = isLocked,
                PasswordHash = hash,
                OwnerId = myId,
                OwnerName = username,
                LastSeen = DateTime.Now
            };
            joinedRoomIds.Add(roomId);
            expandedRoomIds.Add(roomId);
            GetOrCreateRoomMembers(roomId).Add(myId);
            RefreshRoomsList();

            var createdSession = CreateSessionTab(
                sessionId: roomId,
                roomId: roomId,
                title: $"{(isLocked ? "🔒" : "🔓")} {roomName}",
                subtitle: isLocked
                    ? "Şifreli oda • Sahibi odayı kapatabilir ve moderasyon yapabilir"
                    : "Açık oda • Sahibi odayı kapatabilir ve moderasyon yapabilir",
                targetPeerId: null,
                closable: true);

            if (createdSession.CloseRoomButton != null)
                createdSession.CloseRoomButton.Visibility = Visibility.Visible;

            RefreshRoomMemberList(createdSession);
            _ = NotifyJoinedRoomAsync(roomId);
            _ = BroadcastRoomsAsync();
            dialog.DialogResult = true;
        };

        stack.Children.Add(buttonRow);
        root.Child = stack;
        dialog.Content = root;
        dialog.Loaded += (_, _) => nameBox.Focus();
        DialogKit.ApplyWindowStyle(dialog);
        dialog.ShowDialog();
    }

    private bool PromptRoomPassword(RoomInfo room)
    {
        if (!room.IsLocked || string.IsNullOrEmpty(room.PasswordHash))
            return true;

        bool verified = false;

        var dialog = new Window
        {
            Title = $"🔒 {room.Name} - Oda Şifresi",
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
            Text = $"'{room.Name}' odasına girmek için şifre gir:",
            Foreground = ChatTheme.Text,
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 10)
        });

        var passBox = DialogKit.PasswordBox();
        stack.Children.Add(MakePasswordBox(passBox, 40, 13.5));

        var pwButtonRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 16, 0, 0)
        };

        var cancelPwBtn = new Button
        {
            Content = "Vazgeç",
            Width = 96,
            Height = 32,
            Margin = new Thickness(0, 0, 8, 0),
            Background = ChatTheme.CardBg,
            Foreground = ChatTheme.Text,
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand,
            Style = ControlStyles.RoundedButtonStyle()
        };
        cancelPwBtn.Click += (_, _) => dialog.DialogResult = false;

        var okBtn = new Button
        {
            Content = "Giriş Yap",
            Width = 100,
            Height = 32,
            Background = ChatTheme.Accent,
            Foreground = ChatTheme.AccentForeground,
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand,
            Style = ControlStyles.RoundedButtonStyle()
        };
        pwButtonRow.Children.Add(cancelPwBtn);
        pwButtonRow.Children.Add(okBtn);

        passBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                okBtn.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            }
        };

        okBtn.Click += (_, _) =>
        {
            if (HashPassword(passBox.Password) == room.PasswordHash)
            {
                verified = true;
                dialog.DialogResult = true;
            }
            else
            {
                MessageBox.Show("Hatalı oda şifresi.", "CHAT");
                passBox.Clear();
                passBox.Focus();
            }
        };

        stack.Children.Add(pwButtonRow);
        root.Child = stack;
        dialog.Content = root;
        dialog.Loaded += (_, _) => passBox.Focus();
        DialogKit.ApplyWindowStyle(dialog);
        dialog.ShowDialog();

        return verified;
    }

    private async void EnterRoom(RoomInfo room)
    {
        if (room == null || string.IsNullOrWhiteSpace(room.RoomId))
            return;

        if (room.RoomId == GeneralRoomId)
        {
            if (generalSession != null)
                ChatTabs.SelectedItem = generalSession.Tab;
            return;
        }

        if (room.KickedUserIds.Contains(myId) && !IsPrivileged)
        {
            MessageBox.Show($"'{room.Name}' odasından atıldın.", "CHAT");
            return;
        }

        bool newlyJoined = !joinedRoomIds.Contains(room.RoomId);
        if (newlyJoined)
        {
            if (!PromptRoomPassword(room))
                return;
            joinedRoomIds.Add(room.RoomId);
            GetOrCreateRoomMembers(room.RoomId).Add(myId);
        }

        var roomSession = CreateSessionTab(
            sessionId: room.RoomId,
            roomId: room.RoomId,
            title: $"{(room.IsLocked ? "🔒" : "🔓")} {room.Name}",
            subtitle: room.IsLocked
                ? "Şifreli oda • Yalnızca bu odadakiler görür"
                : "Açık oda • Yalnızca bu odadakiler görür",
            targetPeerId: null,
            closable: true);

        if (roomSession.CloseRoomButton != null)
            roomSession.CloseRoomButton.Visibility = CanCloseRoom(room) ? Visibility.Visible : Visibility.Collapsed;

        RefreshRoomMemberList(roomSession);
        RefreshRoomsList();

        // Odaya yeni katılan kişi, odadaki diğer kullanıcılardan son N mesajlık geçmişi ister.
        if (newlyJoined)
        {
            RestoreEntries(historyEntries.Where(h => h.RoomId == room.RoomId && string.IsNullOrEmpty(h.TargetPeerId)).ToArray());
            await NotifyJoinedRoomAsync(room.RoomId);
            await RequestRoomHistoryAsync(room.RoomId);
        }
    }

    private async Task RequestRoomHistoryAsync(string roomId)
    {
        if (string.IsNullOrWhiteSpace(roomId) || roomId == GeneralRoomId)
            return;

        var request = new NetworkPacket
        {
            Type = "history_request",
            Id = myId,
            Name = username,
            RoomId = roomId,
            TargetId = myId  // yanıtın dönmesi hedefi; her yanıtçı TargetId'ye göre cevap verir
        };

        foreach (var peer in peers.Values.ToList())
            await SendTcpPacketAsync(peer, request);
    }

    private void RefreshRoomsList()
    {
        if (roomsTreePanel == null)
            return;

        roomsTreePanel.Children.Clear();
        UpdateDirectUnread();
        DirectRows.Children.Clear();
        if (DirectSidebar.Visibility == Visibility.Visible)
        {
            AddDirectMessageRows(DirectRows);
            return;
        }

        var roomsToShow = knownRooms.Values
            .Where(r => r != null && r.RoomId != GeneralRoomId)
            .OrderBy(r => r.Name)
            .ToList();


        foreach (var room in roomsToShow)
        {
            bool isExpanded = expandedRoomIds.Contains(room.RoomId);
            var members = GetRoomMemberNames(room);

            var roomContainer = new StackPanel { Margin = new Thickness(0, 0, 0, 3) };

            sessions.TryGetValue(room.RoomId, out var roomSession);
            bool isSelectedRoom = roomSession != null && ReferenceEquals(ChatTabs.SelectedItem, roomSession.Tab);
            var rowBorder = new Border
            {
                Height = 32,
                Padding = new Thickness(4, 0, 8, 0),
                CornerRadius = new CornerRadius(6),
                Margin = new Thickness(8, 1, 8, 1),
                Cursor = Cursors.Hand,
                ContextMenu = BuildRoomContextMenu(room)
            };

            var rowStyle = new Style(typeof(Border));
            if (isSelectedRoom)
                rowStyle.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("BgActiveRoomBrush")));
            else
            {
                rowStyle.Setters.Add(new Setter(Border.BackgroundProperty, Brushes.Transparent));
                rowStyle.Triggers.Add(new Trigger
                {
                    Property = UIElement.IsMouseOverProperty,
                    Value = true,
                    Setters =
                    {
                        new Setter(Border.BackgroundProperty, new DynamicResourceExtension("LeftItemHoverBrush"))
                    }
                });
            }
            rowBorder.Style = rowStyle;

            var rowDock = new DockPanel { LastChildFill = true };

            var arrowBtn = new Button
            {
                Content = RoomIcon(isExpanded ? "M3,5 L9,11 L15,5" : "M5,3 L11,9 L5,15", 10, "LeftMutedBrush"),
                Width = 20,
                Height = 24,
                Padding = new Thickness(0),
                Margin = new Thickness(0, 0, 5, 0),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand,
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = isExpanded ? "Üyeleri gizle" : "Üyeleri göster",
                Style = ControlStyles.RoundedButtonStyle(5)
            };
            DockPanel.SetDock(arrowBtn, Dock.Left);

            var roomTypeIcon = RoomIcon(room.IsLocked ? RoomLockGeometry : RoomOpenGeometry, 15, "LeftMutedBrush");
            roomTypeIcon.Margin = new Thickness(0, 0, 7, 0);
            DockPanel.SetDock(roomTypeIcon, Dock.Left);

            bool hasUnread = roomSession?.UnreadCount > 0;
            var roomTitle = new TextBlock
            {
                Text = room.Name,
                FontSize = 13,
                FontWeight = (hasUnread && !isSelectedRoom) ? FontWeights.Bold : FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                ToolTip = room.Name
            };
            roomTitle.SetResourceReference(TextBlock.ForegroundProperty, "LeftTextBrush");

            var memberCount = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6, 0, 0, 0),
                ToolTip = $"Odada {members.Count} kişi"
            };
            var peopleIcon = RoomIcon(RoomPeopleGeometry, 14, "LeftMutedBrush");
            peopleIcon.Margin = new Thickness(0, 0, 4, 0);
            var countText = new TextBlock
            {
                Text = members.Count.ToString(),
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center
            };
            countText.SetResourceReference(TextBlock.ForegroundProperty, "LeftMutedBrush");
            memberCount.Children.Add(peopleIcon);
            memberCount.Children.Add(countText);
            DockPanel.SetDock(memberCount, Dock.Right);

            arrowBtn.Click += (_, e) =>
            {
                e.Handled = true;
                if (!expandedRoomIds.Add(room.RoomId))
                    expandedRoomIds.Remove(room.RoomId);
                RefreshRoomsList();
            };

            rowBorder.MouseLeftButtonUp += (_, _) => EnterRoom(room);

            var unreadBadge = new Border
            {
                Width = 20,
                Height = 20,
                CornerRadius = new CornerRadius(10),
                Background = ChatTheme.Accent,
                Child = new TextBlock
                {
                    Text = roomSession?.UnreadBadgeText ?? "0",
                    FontSize = 10,
                    FontWeight = FontWeights.Bold,
                    Foreground = ChatTheme.AccentForeground,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                },
                Visibility = (hasUnread && !isSelectedRoom) ? Visibility.Visible : Visibility.Collapsed,
                Margin = new Thickness(6, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            DockPanel.SetDock(unreadBadge, Dock.Right);

            rowDock.Children.Add(arrowBtn);
            rowDock.Children.Add(unreadBadge);
            rowDock.Children.Add(memberCount);
            rowDock.Children.Add(roomTypeIcon);
            rowDock.Children.Add(roomTitle);
            var rowGrid = new Grid();
            rowGrid.Children.Add(rowDock);
            if (isSelectedRoom)
            {
                var stripe = new Border
                {
                    Width = 3, Height = 18, CornerRadius = new CornerRadius(2),
                    HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(-4, 0, 0, 0), IsHitTestVisible = false
                };
                stripe.SetResourceReference(Border.BackgroundProperty, "AccentBrushRes");
                rowGrid.Children.Add(stripe);
            }
            rowBorder.Child = rowGrid;
            roomContainer.Children.Add(rowBorder);

            if (isExpanded)
            {
                var membersStack = new StackPanel { Margin = new Thickness(39, 1, 8, 2) };
                if (members.Count == 0)
                {
                    var emptyMembers = new TextBlock
                    {
                        Text = "Odada kimse yok",
                        FontSize = 11,
                        Margin = new Thickness(0, 2, 0, 2)
                    };
                    emptyMembers.SetResourceReference(TextBlock.ForegroundProperty, "LeftMutedBrush");
                    membersStack.Children.Add(emptyMembers);
                }
                else
                {
                    foreach (var mName in members)
                    {
                        var memberRow = new DockPanel
                        {
                            Margin = new Thickness(0, 2, 0, 2),
                            LastChildFill = true
                        };
                        var onlineDot = new Ellipse
                        {
                            Width = 7,
                            Height = 7,
                            Margin = new Thickness(0, 0, 8, 0),
                            VerticalAlignment = VerticalAlignment.Center
                        };
                        onlineDot.SetResourceReference(Shape.FillProperty, "RoomMemberOnlineBrush");
                        DockPanel.SetDock(onlineDot, Dock.Left);
                        var memberName = new TextBlock
                        {
                            Text = mName,
                            FontSize = 12,
                            VerticalAlignment = VerticalAlignment.Center,
                            TextTrimming = TextTrimming.CharacterEllipsis,
                            ToolTip = mName
                        };
                        memberName.SetResourceReference(TextBlock.ForegroundProperty, "LeftMutedBrush");
                        memberRow.Children.Add(onlineDot);
                        memberRow.Children.Add(memberName);
                        membersStack.Children.Add(memberRow);
                    }
                }
                roomContainer.Children.Add(membersStack);
            }

            roomsTreePanel.Children.Add(roomContainer);
        }
    }

    private void HandleRemoteRoomClosed(string roomId, string roomName, string closedBy)
    {
        if (string.IsNullOrWhiteSpace(roomId) || roomId == GeneralRoomId)
            return;

        StopScreenShareCapture(roomId);
        roomScreenSharers.Remove(roomId);

        knownRooms.Remove(roomId);
        joinedRoomIds.Remove(roomId);
        expandedRoomIds.Remove(roomId);
        roomMemberIds.Remove(roomId);

        if (sessions.TryGetValue(roomId, out var rSession))
        {
            CloseScreenShareViewer(rSession);
            sessions.Remove(roomId);
            ChatTabs.Items.Remove(rSession.Tab);
            if (generalSession != null)
            {
                ChatTabs.SelectedItem = generalSession.Tab;
                AddSystemMessage(generalSession, $"'{roomName}' odası {closedBy} tarafından kapatıldı.");
            }
        }

        RefreshRoomsList();
    }

    // =====================================================================
    //  KULLANICI LİSTESİ
    // =====================================================================

    private void Sidebar_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        // Küçük pencerelerde bir yayın kartına yer bırak, diğerlerini kaydır.
        BroadcastScroller.MaxHeight = Math.Clamp(e.NewSize.Height - 460, 104, 226);
    }

    private const int OnlineRowHeight = 38; // 36 + iki kenar boşluğu
    private ScrollViewer? onlineWheelViewer;
    private double onlineWheelStart, onlineWheelTarget;
    private long onlineWheelTime;

    private void StopOnlineWheel(object? sender = null, RoutedEventArgs? e = null)
    {
        if (onlineWheelViewer == null) return;
        CompositionTarget.Rendering -= AnimateOnlineWheel;
        onlineWheelViewer = null;
    }

    private void OnlineUsersMouseDown(object sender, MouseButtonEventArgs e)
    {
        StopOnlineWheel(sender, e);
        if (e.ChangedButton != MouseButton.Left || e.OriginalSource is not Visual source ||
            FindAncestor<ScrollBar>(source) is not { Orientation: Orientation.Vertical } bar ||
            bar.Template.FindName("PART_Track", bar) is not Track { Thumb: { } thumb } ||
            FindDescendant<ScrollViewer>(UsersList) is not { } scroll) return;
        double y = e.GetPosition(thumb).Y;
        if (y < 0) scroll.PageUp();
        else if (y > thumb.ActualHeight) scroll.PageDown();
        else return;
        e.Handled = true;
    }

    private void OnlineUsersWheel(object sender, MouseWheelEventArgs e)
    {
        var scroll = onlineWheelViewer ?? FindDescendant<ScrollViewer>(UsersList);
        if (scroll == null || scroll.ScrollableHeight <= 0 || e.Delta == 0) return;
        e.Handled = true;
        int lines = SystemParameters.WheelScrollLines;
        if (lines == 0) return;
        double distance = lines < 0 ? scroll.ViewportHeight :
            Math.Min(Math.Min(lines, 2) * OnlineRowHeight, Math.Max(OnlineRowHeight, scroll.ViewportHeight - OnlineRowHeight));
        double step = -e.Delta / 120d * distance;
        double offset = scroll.VerticalOffset;
        // Yön değişince önceki hareketin kalanını bekleme.
        bool animate = !AppSettings.Current.ReduceMotion && SystemParameters.ClientAreaAnimation;
        double origin = onlineWheelViewer != null && (!animate || (onlineWheelTarget - offset) * step > 0)
            ? onlineWheelTarget : offset;
        onlineWheelTarget = Math.Clamp(origin + step, 0, scroll.ScrollableHeight);
        // Aynı karede gelen tekerlek olaylarını birleştir, hareket kapalıyken de adım kaybetme.
        onlineWheelStart = offset;
        onlineWheelTime = Environment.TickCount64 - (animate ? 0 : 145);
        if (onlineWheelViewer != null) return;
        onlineWheelViewer = scroll;
        CompositionTarget.Rendering += AnimateOnlineWheel;
    }

    private void AnimateOnlineWheel(object? sender, EventArgs e)
    {
        if (onlineWheelViewer is not { } scroll) return;
        if (!scroll.IsVisible || scroll.ScrollableHeight <= 0)
        {
            StopOnlineWheel();
            return;
        }
        double remaining = Math.Max(0, 1 - (Environment.TickCount64 - onlineWheelTime) / 145d);
        scroll.ScrollToVerticalOffset(onlineWheelTarget + (onlineWheelStart - onlineWheelTarget) * remaining * remaining * remaining);
        if (remaining == 0) StopOnlineWheel();
    }

    private void DirectSidebar_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        // Başlıklar ve boşluklar 105, konuşmalar için en az 76 birim.
        const int row = OnlineRowHeight, inset = 12;
        int rows = Math.Clamp((int)((e.NewSize.Height - 105 - 76 - inset) / row), 1, 5);
        ActiveUsersContainer.MaxHeight = inset + rows * row;
    }

    private void RefreshUsers()
    {
        var scroll = UsersList.IsVisible ? FindDescendant<ScrollViewer>(UsersList) : null;
        double offset = scroll?.VerticalOffset ?? 0;
        int first = (int)(offset / OnlineRowHeight);
        PeerListItem? anchor = null;
        if (offset > 0)
        {
            while (first < UsersList.Items.Count)
            {
                var candidate = (PeerListItem)UsersList.Items[first];
                if (candidate.PeerId == myId || peers.ContainsKey(candidate.PeerId)) { anchor = candidate; break; }
                first++;
            }
        }

        // Mevcut satırları PeerId bazında eşleştirip güncelle; Items.Clear() /
        // ScrollIntoView(Items[0]) ile kaydırma pozisyonunun en üste sıfırlanmasını
        // engelle (aşağı kaydırıp bırakınca yukarı fırlama/sorununu giderir).
        for (int i = UsersList.Items.Count - 1; i >= 0; i--)
        {
            var id = ((PeerListItem)UsersList.Items[i]).PeerId;
            if (id != myId && !peers.ContainsKey(id)) UsersList.Items.RemoveAt(i);
        }
        var existing = UsersList.Items.Cast<PeerListItem>().ToDictionary(i => i.PeerId);
        int position = 0;

        void AddOrUpdate(string peerId, Action<PeerListItem> apply)
        {
            var item = existing.GetValueOrDefault(peerId) ?? new PeerListItem { PeerId = peerId };
            apply(item);
            if (position >= UsersList.Items.Count || UsersList.Items[position] != item)
            {
                bool selected = UsersList.SelectedItem == item;
                if (existing.ContainsKey(peerId)) UsersList.Items.Remove(item);
                UsersList.Items.Insert(position, item);
                if (selected) UsersList.SelectedItem = item;
            }
            position++;
        }

        AddOrUpdate(myId, item =>
        {
            item.DisplayText = $"{username} (Sen)";
            var visual = ResolveAvatarVisual(username, isMine: true);
            item.Initial = visual.Label;
            item.AvatarBrush = visual.Fill;
            item.NameBrush = ChatTheme.Text;
            item.IsAdmin = isAdminAuthenticated;
        });

        var activePeers = peers.Values.Where(p => p.Id != myId)
            .OrderBy(p => p.Name, StringComparer.Create(CultureInfo.GetCultureInfo("tr-TR"), true))
            .ThenBy(p => p.Id, StringComparer.Ordinal)
            .ToList();

        foreach (var peer in activePeers)
        {
            string peerLabel = FormatDisplayName(peer.Name, peer.IsAdmin);
            string? grantColor = GetGrantedColorFor(peer.Id);

            Brush itemBrush = ChatTheme.Text;
            if (peer.IsAdmin && !string.IsNullOrWhiteSpace(peer.AdminColorHex))
            {
                try { itemBrush = BrushFromHex(peer.AdminColorHex!); }
                catch { itemBrush = ChatTheme.Text; }
            }
            else if (grantColor != null)
            {
                itemBrush = BrushFromHex(grantColor);
            }

            AddOrUpdate(peer.Id, item =>
            {
                item.DisplayText = $"{peerLabel}{(grantColor != null ? " [Yetkili]" : "")}";
                var visual = ResolveAvatarVisual(peer.Name, false, peer.IsAdmin ? peer.AdminColorHex : grantColor, peer.Id);
                item.Initial = visual.Label;
                item.AvatarBrush = visual.Fill;
                item.IsAdmin = peer.IsAdmin;
                item.HasGrant = grantColor != null;
                item.NameBrush = ChatTheme.ReadableText(itemBrush, ChatTheme.CardBg);
            });
        }

        if (anchor != null && scroll != null)
        {
            int shift = (UsersList.Items.IndexOf(anchor) - first) * OnlineRowHeight;
            if (shift != 0)
            {
                scroll.ScrollToVerticalOffset(Math.Max(0, offset + shift));
                if (onlineWheelViewer == scroll)
                {
                    onlineWheelStart += shift;
                    onlineWheelTarget += shift;
                }
            }
        }
        ActiveUsersTitleText.Text = $"ÇEVRİMİÇİ ({activePeers.Count + 1})";
        NoOnlinePeers.Visibility = Visibility.Collapsed;
        NetworkStatusText.Text = networkReady ? $"Yerel ağ · {activePeers.Count + 1} kişi çevrimiçi" : "Yerel ağ · Bağlantı yok";
        NetworkDot.Foreground = networkReady ? ChatTheme.PositiveBrush : ChatTheme.TextMuted;
        NetworkLabel.Text = networkReady ? "Yerel ağ modu" : "Çevrimdışı";
    }

    private bool isActiveUsersExpanded = true;

    private void ActiveUsersToggleBtn_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        isActiveUsersExpanded = !isActiveUsersExpanded;

        if (ActiveUsersContainer != null)
            ActiveUsersContainer.Visibility = isActiveUsersExpanded
                ? Visibility.Visible
                : Visibility.Collapsed;

        if (ActiveUsersToggleBtn != null)
            ActiveUsersToggleBtn.Content = isActiveUsersExpanded ? "▾" : "▸";
    }
}
