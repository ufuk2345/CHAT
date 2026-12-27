using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Net;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace AtolyeChat;

/// <summary>Bir kişiye verilebilen yönetici yetkileri.</summary>
[Flags]
public enum AdminPerms
{
    None = 0,
    Kick = 1,       // Odadan atma
    Mute = 2,       // Susturma
    Delete = 4,     // Mesaj silme
    Profile = 16,
    Room = 8,       // Oda açma / kapatma
    Admin = Kick | Mute | Delete | Room
}

public static class PermLabels
{
    public static string Describe(AdminPerms p)
    {
        if (p == AdminPerms.None) return "yetki yok";
        var parts = new List<string>();
        if (p.HasFlag(AdminPerms.Kick)) parts.Add("atma");
        if (p.HasFlag(AdminPerms.Mute)) parts.Add("susturma");
        if (p.HasFlag(AdminPerms.Delete)) parts.Add("mesaj silme");
        if (p.HasFlag(AdminPerms.Room)) parts.Add("oda yönetimi");
        if (p.HasFlag(AdminPerms.Profile)) parts.Add("özel profil");
        return string.Join(", ", parts);
    }
}

public class AdminGrant
{
    public string UserId { get; set; } = "";
    public string Name { get; set; } = "";
    public AdminPerms Perms { get; set; }
    public string ColorHex { get; set; } = "#FFD54F";
    public DateTime ExpiresUtc { get; set; }
}

public static class JsonUtil
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        IncludeFields = false
    };

    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Options);

    public static T? Deserialize<T>(string json) where T : class =>
        JsonSerializer.Deserialize<T>(json, Options);
}

/// <summary>(r,c) demetlerini JSON'da {"r":..,"c":..} olarak taşımak için dönüştürücü.</summary>
public sealed class PosConverter : JsonConverter<(int r, int c)>
{
    public override (int r, int c) Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartObject)
        {
            reader.Skip();
            return default;
        }

        int r = 0, c = 0;
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            if (reader.TokenType != JsonTokenType.PropertyName) continue;
            string name = reader.GetString() ?? "";
            reader.Read();
            if (name.Equals("r", StringComparison.OrdinalIgnoreCase) || name.Equals("Item1", StringComparison.OrdinalIgnoreCase))
                r = reader.TokenType == JsonTokenType.Number ? reader.GetInt32() : 0;
            else if (name.Equals("c", StringComparison.OrdinalIgnoreCase) || name.Equals("Item2", StringComparison.OrdinalIgnoreCase))
                c = reader.TokenType == JsonTokenType.Number ? reader.GetInt32() : 0;
            else
                reader.Skip();
        }
        return (r, c);
    }

    public override void Write(Utf8JsonWriter writer, (int r, int c) value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        writer.WriteNumber("r", value.r);
        writer.WriteNumber("c", value.c);
        writer.WriteEndObject();
    }
}

public sealed class NullablePosConverter : JsonConverter<(int r, int c)?>
{
    private static readonly PosConverter Inner = new();

    public override (int r, int c)? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null)
            return null;
        return Inner.Read(ref reader, typeof((int r, int c)), options);
    }

    public override void Write(Utf8JsonWriter writer, (int r, int c)? value, JsonSerializerOptions options)
    {
        if (value is null)
            writer.WriteNullValue();
        else
            Inner.Write(writer, value.Value, options);
    }
}

public class ChessMatchSummary
{
    public string MatchId { get; set; } = "";
    public string HostId { get; set; } = "";
    public string WhiteId { get; set; } = "";
    public string WhiteName { get; set; } = "";
    public string BlackId { get; set; } = "";
    public string BlackName { get; set; } = "";
    public int SpectatorCount { get; set; }
    public DateTime LastSeen { get; set; }
    public int TimeControlSeconds { get; set; } = 600;
    public bool IsAccepted { get; set; }
    public string Status { get; set; } = "";
}

public class MatchListItem
{
    public string MatchId { get; set; } = "";
    public string DisplayText { get; set; } = "";
    public override string ToString() => DisplayText;
}

/// <summary>Satranç salonundaki "AKTİF KİŞİLER" satırı.</summary>
public class ActivePersonItem
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Status { get; set; } = "Boşta";
    public string Initial => string.IsNullOrWhiteSpace(Name) ? "?" : Name.Trim()[..1].ToUpperInvariant();
    public Brush AvatarBrush => AvatarKit.ColorFor(Name);
    public Brush TextBrush => ChatTheme.Text;
    public Brush BgBrush => ChatTheme.Make("#00000000");
    public Brush NameBrush => ChatTheme.Text;
    public Brush StatusBrush => Status == "Maçta" ? ChatTheme.Accent : ChatTheme.TextDim;
    public override string ToString() => Name + " — " + Status;
}

public class ChessMatchState
{
    public string MatchId { get; set; } = "";
    public string HostId { get; set; } = "";
    public string WhiteId { get; set; } = "";
    public string WhiteName { get; set; } = "";
    public string BlackId { get; set; } = "";
    public string BlackName { get; set; } = "";
    public string Turn { get; set; } = "W";
    public int WhiteSeconds { get; set; } = 600;
    public int BlackSeconds { get; set; } = 600;
    public bool IsGameOver { get; set; }
    public string Status { get; set; } = "";
    public bool SuppressEndCheck { get; set; }
    public string[][] Board { get; set; } = Array.Empty<string[]>();
    public List<string> MoveHistory { get; set; } = new();
    public HashSet<string> SpectatorIds { get; set; } = new();
    public Dictionary<string, string> SpectatorNames { get; set; } = new();

    [JsonConverter(typeof(NullablePosConverter))]
    public (int r, int c)? LastMoveFrom { get; set; }

    [JsonConverter(typeof(NullablePosConverter))]
    public (int r, int c)? LastMoveTo { get; set; }

    [JsonConverter(typeof(NullablePosConverter))]
    public (int r, int c)? EnPassantTarget { get; set; }

    public bool WhiteCanCastleKingside { get; set; } = true;
    public bool WhiteCanCastleQueenside { get; set; } = true;
    public bool BlackCanCastleKingside { get; set; } = true;
    public bool BlackCanCastleQueenside { get; set; } = true;

    public int TimeControlSeconds { get; set; } = 600;
    public string InviteeColor { get; set; } = "B";
    public bool IsAccepted { get; set; }
    public string AcceptedById { get; set; } = "";
}

public class RoomInfo
{
    public string RoomId { get; set; } = "";
    public string Name { get; set; } = "";
    public bool IsLocked { get; set; }
    public string PasswordHash { get; set; } = "";
    public string OwnerId { get; set; } = "";
    public string OwnerName { get; set; } = "";
    public DateTime LastSeen { get; set; }
    public HashSet<string> KickedUserIds { get; set; } = new();
    public HashSet<string> MutedUserIds { get; set; } = new();
}

public class RoomListItem
{
    public string RoomId { get; set; } = "";
    public string DisplayText { get; set; } = "";
    public bool IsExpanded { get; set; }
    public List<string> MemberNames { get; set; } = new();
    public override string ToString() => DisplayText;
}

public class RoomMemberItem
{
    public string UserId { get; set; } = "";
    public string UserName { get; set; } = "";
    public string DisplayText { get; set; } = "";
    public Brush NameBrush { get; set; } = Brushes.White;
    public bool IsSelf { get; set; }
    public string MemberName => IsSelf ? $"{UserName} (Sen)" : UserName;
    public string Initial { get; set; } = "?";
    public Brush AvatarBrush { get; set; } = Brushes.Transparent;
    public Brush AvatarTextBrush { get; set; } = Brushes.White;
    public bool IsOwner { get; set; }
    public Visibility OwnerVisibility => IsOwner ? Visibility.Visible : Visibility.Collapsed;
    public string RoleText { get; set; } = "";
    public Brush RoleBrush { get; set; } = Brushes.White;
    public Visibility RoleVisibility => string.IsNullOrEmpty(RoleText) ? Visibility.Collapsed : Visibility.Visible;
    public string StatusText { get; set; } = "";
    public Visibility StatusVisibility => string.IsNullOrEmpty(StatusText) ? Visibility.Collapsed : Visibility.Visible;
    public bool IsSharingScreen { get; set; }
    public string ScreenBadge { get; set; } = "";
    public override string ToString() => DisplayText;
}

public sealed record ReplyReference(string MessageId, string Name, string Preview);

public sealed record MessageReaction(string UserId, string Name, string Emoji, bool Added, long Version);

public class HistoryEntry
{
    public string MessageId { get; set; } = "";
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SendBatchId { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int SendBatchIndex { get; set; }
    public string SessionId { get; set; } = "";
    public string RoomId { get; set; } = "general";
    public string SessionTitle { get; set; } = "";
    public string? TargetPeerId { get; set; }
    public string Name { get; set; } = "";
    public string Text { get; set; } = "";
    public string Time { get; set; } = "";
    public DateTime? SentAt { get; set; }
    public long Revision { get; set; }
    public bool Deleted { get; set; }
    public string SenderId { get; set; } = "";
    public bool IsMine { get; set; }
    public bool IsSystem { get; set; }
    public bool SenderIsAdmin { get; set; }
    public string? SenderColorHex { get; set; }
    public bool IsFileCard { get; set; }
    public string? FileName { get; set; }
    public long FileSize { get; set; }
    public string? FileSenderId { get; set; }
    public string? LocalFilePath { get; set; }
    public string? DownloadedPath { get; set; }
    public long ModifiedUtc { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public byte[]? ImagePreviewBytes { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ReplyReference? Reply { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<MessageReaction>? Reactions { get; set; }
}

public class ChatSession : INotifyPropertyChanged
{
    internal long LastActivity { get; set; }
    internal readonly Queue<ChatMessage> DownloadQueue = new();
    internal string? PrivateStreamId { get; set; }
    internal Button? PrivateShareButton { get; set; }
    public Border? ScreenSharePanel { get; set; }
    public Image? ScreenShareImage { get; set; }
    public TextBlock? ScreenStats { get; set; }
    public TextBlock? ScreenShareTitleText { get; set; }
    public Button? ScreenShareFullscreenBtn { get; set; }
    internal ScreenShareQuality BroadcastQuality { get; set; }
    internal long SlowUntil { get; set; }
    public string? WatchingPeerId { get; set; }
    public bool IsScreenShareFullscreen { get; set; }
    public string SessionId { get; set; } = "";
    public string RoomId { get; set; } = "general";
    public string Title { get; set; } = "";
    public string? TargetPeerId { get; set; }
    public TabItem Tab { get; set; } = null!;
    private int _unreadCount;
    public int UnreadCount
    {
        get => _unreadCount;
        set
        {
            if (SetField(ref _unreadCount, value))
            {
                OnPropertyChanged(nameof(HasUnread));
                OnPropertyChanged(nameof(UnreadBadgeText));
            }
        }
    }
    public bool HasUnread => _unreadCount > 0;
    public string UnreadBadgeText => _unreadCount > 99 ? "99+" : _unreadCount.ToString();
    public Border? UnreadBadge { get; set; }
    public TextBlock? UnreadBadgeTextBlock { get; set; }
    public System.Collections.ObjectModel.ObservableCollection<ChatMessage> Messages { get; set; } = new();
    // The original messages retain their own identifiers and transfer states.
    // Only the visual list collapses parts of a single send into one card.
    public ObservableCollection<ChatMessage> DisplayMessages { get; } = new();
    public ListBox MessagesList { get; set; } = null!;
    internal Action? OpenSearch { get; set; }
    internal Action<ChatMessage, bool>? OnChatAppend { get; set; }
    public TextBox InputBox { get; set; } = null!;
    public Border TransferPanel { get; set; } = null!;
    public TextBlock TransferLabel { get; set; } = null!;
    public TextBlock? TransferPercentText { get; set; }
    public ProgressBar TransferBar { get; set; } = null!;
    public Border? RoomMembersPanel { get; set; }
    public ListBox? RoomMembersList { get; set; }
    public Button? CloseRoomButton { get; set; }
    public Button? LeaveRoomButton { get; set; }
    public Button? SendButton { get; set; }
    public StackPanel? HeaderStack { get; set; }
    public Border? ProgressOverlay { get; set; }
    public TextBlock? ProgressFileNameText { get; set; }
    public ProgressBar? ProgressBar { get; set; }
    public TextBlock? ProgressPercentText { get; set; }
    public System.Threading.CancellationTokenSource? DownloadCancellation { get; set; }
    public ChatMessage? DownloadMessage { get; set; }
    public string? DownloadRequestId { get; set; }
    public TaskCompletionSource<string>? DownloadCompletion { get; set; }
    public bool DownloadReceiving { get; set; }
    public bool DownloadCancelledByUser { get; set; }
    public ObservableCollection<string> PendingFiles { get; set; } = new();
    public HashSet<string> PastedFiles { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Border? PendingFilesPanel { get; set; }
    public WrapPanel? PendingFilesList { get; set; }
    public Border? TypingPanel { get; set; }
    public ReplyReference? PendingReply { get; set; }
    public Border? ReplyPanel { get; set; }
    public TextBlock? ReplyNameText { get; set; }
    public TextBlock? ReplyPreviewText { get; set; }
    public TextBlock? ScreenShareConnectingText { get; set; }
    public TextBlock? TypingIndicatorText { get; set; }
    public DispatcherTimer? TypingTimer { get; set; }
    public string TypingPeerId { get; set; } = "";
    public string TypingPeerName { get; set; } = "";

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propName));

    private bool SetField<T>(ref T field, T value, [CallerMemberName] string? propName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return false;
        field = value;
        OnPropertyChanged(propName);
        return true;
    }
}

public class PeerListItem : INotifyPropertyChanged
{
    private Brush _nameBrush = Brushes.White;

    public string PeerId { get; set; } = "";
    private string _displayText = "";
    public string DisplayText
    {
        get => _displayText;
        set { if (_displayText != value) { _displayText = value; OnPropertyChanged(nameof(DisplayText)); } }
    }
    public Brush NameBrush
    {
        get => _nameBrush;
        set { _nameBrush = value; OnPropertyChanged(nameof(NameBrush)); }
    }
    private string _initial = "?";
    private Brush _avatarBrush = Brushes.Gray;
    public string Initial
    {
        get => _initial;
        set { if (_initial != value) { _initial = value; OnPropertyChanged(nameof(Initial)); } }
    }
    public Brush AvatarBrush
    {
        get => _avatarBrush;
        set
        {
            if (Equals(_avatarBrush, value) || (_avatarBrush is SolidColorBrush old && value is SolidColorBrush next && old.Color == next.Color))
                return;
            _avatarBrush = value;
            OnPropertyChanged(nameof(AvatarBrush));
            OnPropertyChanged(nameof(AvatarTextBrush));
        }
    }
    public Brush AvatarTextBrush => ChatTheme.ContrastForeground(AvatarBrush);
    public bool IsAdmin { get; set; }
    public bool HasGrant { get; set; }
    public override string ToString() => DisplayText;

    public event PropertyChangedEventHandler? PropertyChanged;
    protected void OnPropertyChanged([CallerMemberName] string? propName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propName));
}

public class NetworkPacket
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int ListenPort { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ReceiverId { get; set; }
    internal NetworkPacket ForPeer(string id)
    {
        var packet = (NetworkPacket)MemberwiseClone();
        packet.ReceiverId = id;
        return packet;
    }
    internal NetworkPacket ForDelivery(bool receipts)
    {
        var copy = (NetworkPacket)MemberwiseClone();
        copy.SupportsReceipts = receipts;
        return copy;
    }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string[]? ActiveRooms { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string[]? LiveRooms { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool SupportsReceipts { get; set; }
    public bool FileReceipts { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsReplay { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public byte[]? ProfileThumb { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int ProfileFrame { get; set; }
    public string? ProfileSymbol { get; set; }
    public string? ProfileColor { get; set; }
    public string? Type { get; set; }
    public string? MessageId { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SendBatchId { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int SendBatchIndex { get; set; }
    public string? Id { get; set; }
    public string? Name { get; set; }
    public bool IsAdmin { get; set; }
    public string? AdminColorHex { get; set; }
    public string? TargetId { get; set; }
    public string? RoomId { get; set; }
    public string? Text { get; set; }
    public bool IsMuted { get; set; }
    public string? FileName { get; set; }
    public long FileSize { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public byte[]? ImagePreviewBytes { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? FileRequestId { get; set; }
    public List<RoomInfo>? Rooms { get; set; }
    public string? MatchId { get; set; }
    public string? ChessRole { get; set; }
    public int FromR { get; set; }
    public int FromC { get; set; }
    public int ToR { get; set; }
    public int ToC { get; set; }
    public ChessMatchState? ChessState { get; set; }
    public int TimeControlSeconds { get; set; }
    public string? ChessColor { get; set; }
    public bool IsAccepted { get; set; }
    public int PermsValue { get; set; }
    public int? ExpiresInSec { get; set; }
    public string? AdminColorHex2 { get; set; }
    public int ChunkIndex { get; set; }
    public int TotalChunks { get; set; }
    public string? SequenceId { get; set; }
    public string? Time { get; set; }
    public DateTime? SentAt { get; set; }
    public long Revision { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ReplyReference? Reply { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public MessageReaction? Reaction { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<MessageReaction>? ReactionSnapshot { get; set; }
}

public class PeerInfo
{
    public int ListenPort { get; set; } = MainWindow.ChatPort;
    public bool SupportsReceipts { get; set; }
    public bool FileReceipts { get; set; }
    public byte[]? PhotoBytes { get; set; }
    public ImageBrush? Photo { get; set; }
    public string? Symbol { get; set; }
    public int AvatarFrame { get; set; }
    public string? SymbolColor { get; set; }
    public string? RoomsSnapshot { get; set; }
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public bool IsAdmin { get; set; }
    public string? AdminColorHex { get; set; }
    public IPAddress Address { get; set; } = IPAddress.None;
    public DateTime LastSeen { get; set; }
}

public class ChatMessage : INotifyPropertyChanged
{
    public DateTime? SentAt { get; set; }
    private long revision;
    public long Revision
    {
        get => revision;
        set
        {
            if (!SetField(ref revision, value)) return;
            OnPropertyChanged(nameof(TimeCaption));
            OnPropertyChanged(nameof(IsCode));
            NotifyMessageHeaderLayout();
        }
    }
    public string TimeCaption => Revision > 0 ? $"düzenlendi · {Time}" : Time;
    private string dayCaption = "";
    public string DayCaption
    {
        get => dayCaption;
        set => SetField(ref dayCaption, value);
    }
    internal Func<System.Threading.Tasks.Task>? RetryDelivery { get; set; }
    private string _delivery = "";
    public string Delivery
    {
        get => _delivery;
        set
        {
            if (!SetField(ref _delivery, value)) return;
            OnPropertyChanged(nameof(DeliveryHint));
            OnPropertyChanged(nameof(CanRetryDelivery));
        }
    }
    public bool CanRetryDelivery => RetryDelivery != null;
    public string DeliveryHint => Delivery switch
    {
        "…" => "Gönderiliyor", "✓" => "Gönderildi · Alıcı onayı yok",
        "✓✓" => "Tüm alıcıların uygulamasına teslim edildi", _ => Delivery
    };

    private bool _isMine;
    private bool _isSystem;
    private string _name = "";
    private string _text = "";
    private string _time = "";
    private HorizontalAlignment _bubbleAlignment = HorizontalAlignment.Left;
    private Brush _bubbleBrush = Brushes.Transparent;
    private Brush _nameBrush = Brushes.White;
    private Brush _borderBrush = Brushes.Transparent;
    private Thickness _borderThickness = new(0);
    private string? _badgeText;
    private Brush _badgeForeground = Brushes.White;
    private Brush _badgeBackground = Brushes.Transparent;
    private Visibility _badgeVisibility = Visibility.Collapsed;
    private bool _isGroupContinuation;
    private bool _startsUnread;
    public bool StartsUnread
    {
        get => _startsUnread;
        set
        {
            if (SetField(ref _startsUnread, value))
                NotifyMessageHeaderLayout();
        }
    }
    private string _initial = "?";
    private Brush? _avatarRing;
    public Brush? AvatarRing
    {
        get => _avatarRing;
        set => SetField(ref _avatarRing, value);
    }

    private Brush _avatarBrush = AvatarKit.ColorFor("?");
    private Brush _avatarTextBrush = Brushes.White;
    private Brush _textBrush = ChatTheme.Text;

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propName));

    private bool SetField<T>(ref T field, T value, [CallerMemberName] string? propName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return false;
        field = value;
        OnPropertyChanged(propName);
        return true;
    }

    public string MessageId { get; set; } = "";
    public string SenderId { get; set; } = "";
    public string? SendBatchId { get; set; }
    public int SendBatchIndex { get; set; }
    public ReplyReference? Reply { get; set; }
    public string? CodeLanguage { get; set; }
    public string CodeText { get; set; } = "";
    public bool IsCode => !IsFileCard && !IsSystem && !string.IsNullOrEmpty(CodeLanguage);
    private IReadOnlyList<MessageReaction> _reactions = Array.Empty<MessageReaction>();
    public IReadOnlyList<MessageReaction> Reactions
    {
        get => _reactions;
        set => SetField(ref _reactions, value);
    }

    private IReadOnlyList<ChatMessage> _batchParts = Array.Empty<ChatMessage>();
    public IReadOnlyList<ChatMessage> BatchParts => _batchParts;
    public bool HasGroupedParts => _batchParts.Count > 1;
    public bool HasImageGallery => _batchParts.Count(part => part.IsFileCard && MainWindow.IsPreviewImageFile(part.FileName)) > 1;

    public void SetBatchParts(IReadOnlyList<ChatMessage> parts)
    {
        if (_batchParts.Count == parts.Count && _batchParts.SequenceEqual(parts))
            return;
        _batchParts = parts;
        OnPropertyChanged(nameof(BatchParts));
        OnPropertyChanged(nameof(HasGroupedParts));
        OnPropertyChanged(nameof(HasImageGallery));
    }

    public bool IsMine
    {
        get => _isMine;
        set
        {
            if (SetField(ref _isMine, value))
                OnPropertyChanged(nameof(DownloadButtonText));
        }
    }

    public bool IsSystem
    {
        get => _isSystem;
        set
        {
            if (SetField(ref _isSystem, value))
                NotifyMessageHeaderLayout();
        }
    }

    public string Name
    {
        get => _name;
        set => SetField(ref _name, value);
    }

    public string Text
    {
        get => _text;
        set => SetField(ref _text, value);
    }

    public string Time
    {
        get => _time;
        set => SetField(ref _time, value);
    }

    public HorizontalAlignment BubbleAlignment
    {
        get => _bubbleAlignment;
        set => SetField(ref _bubbleAlignment, value);
    }

    public Brush BubbleBrush
    {
        get => _bubbleBrush;
        set => SetField(ref _bubbleBrush, value);
    }

    public Brush NameBrush
    {
        get => _nameBrush;
        set => SetField(ref _nameBrush, value);
    }

    public Brush BorderBrush
    {
        get => _borderBrush;
        set => SetField(ref _borderBrush, value);
    }

    public Thickness BorderThickness
    {
        get => _borderThickness;
        set => SetField(ref _borderThickness, value);
    }

    public string? BadgeText
    {
        get => _badgeText;
        set => SetField(ref _badgeText, value);
    }

    public Brush BadgeForeground
    {
        get => _badgeForeground;
        set => SetField(ref _badgeForeground, value);
    }

    public Brush BadgeBackground
    {
        get => _badgeBackground;
        set => SetField(ref _badgeBackground, value);
    }

    public Visibility BadgeVisibility
    {
        get => _badgeVisibility;
        set => SetField(ref _badgeVisibility, value);
    }

    public bool IsGroupContinuation
    {
        get => _isGroupContinuation;
        set
        {
            if (SetField(ref _isGroupContinuation, value))
                NotifyMessageHeaderLayout();
        }
    }

    public bool IsVisualContinuation => !IsSystem && IsGroupContinuation && !StartsUnread && Revision == 0;
    // Retain the avatar gutter so all messages from a sender share the same edge.
    public Visibility AvatarVisibility => IsSystem ? Visibility.Collapsed
        : IsVisualContinuation ? Visibility.Hidden : Visibility.Visible;
    public Visibility HeaderVisibility => IsSystem || IsVisualContinuation ? Visibility.Collapsed : Visibility.Visible;

    private void NotifyMessageHeaderLayout()
    {
        OnPropertyChanged(nameof(IsVisualContinuation));
        OnPropertyChanged(nameof(AvatarVisibility));
        OnPropertyChanged(nameof(HeaderVisibility));
    }

    public string Initial
    {
        get => _initial;
        set => SetField(ref _initial, value);
    }

    public Brush AvatarBrush
    {
        get => _avatarBrush;
        set => SetField(ref _avatarBrush, value);
    }

    public Brush AvatarTextBrush
    {
        get => _avatarTextBrush;
        set => SetField(ref _avatarTextBrush, value);
    }

    public Brush TextBrush
    {
        get => _textBrush;
        set => SetField(ref _textBrush, value);
    }

    private CornerRadius _bubbleCornerRadius = new(14);
    public CornerRadius BubbleCornerRadius
    {
        get => _bubbleCornerRadius;
        set => SetField(ref _bubbleCornerRadius, value);
    }

    private Thickness _bubblePadding = new(14, 10, 14, 10);
    public Thickness BubblePadding
    {
        get => _bubblePadding;
        set => SetField(ref _bubblePadding, value);
    }

    public bool IsFileCard { get; set; }
    public string? FileName { get; set; }
    public string FileCategory => System.IO.Path.GetExtension(FileName ?? "").ToLowerInvariant() switch
    {
        ".zip" or ".rar" or ".7z" or ".tar" or ".gz" => "archive",
        ".png" or ".jpg" or ".jpeg" or ".webp" or ".bmp" or ".gif" or ".svg" => "image",
        ".cs" or ".js" or ".ts" or ".php" or ".html" or ".css" or ".py" or ".cpp" or ".c" or ".java" or ".json" or ".xml" or ".sql" => "code",
        ".mp3" or ".wav" or ".ogg" or ".flac" or ".m4a" => "audio",
        ".mp4" or ".mkv" or ".mov" or ".webm" or ".avi" => "video",
        ".pdf" or ".doc" or ".docx" or ".txt" or ".md" or ".rtf" => "document",
        _ => "other"
    };
    public long FileSize { get; set; }
    public string FileSizeText => FileSize < 1024 ? $"{FileSize} bayt" : MainWindow.FormatBytes(FileSize);
    public string? FileSenderId { get; set; }
    private bool _isDownloaded;
    public bool IsDownloaded
    {
        get => _isDownloaded;
        set
        {
            if (SetField(ref _isDownloaded, value))
                OnPropertyChanged(nameof(DownloadButtonText));
        }
    }
    public string DownloadButtonText => IsMine ? "Dosyayı Aç" : IsDownloaded ? "İndirildi" : "İndir";
    public string? DownloadedPath { get; set; }
    public string? LocalFilePath { get; set; }
    private byte[]? _imagePreviewBytes;
    private WeakReference<ImageSource>? _imagePreviewCache;
    public byte[]? ImagePreviewBytes
    {
        get => _imagePreviewBytes;
        set
        {
            if (ReferenceEquals(_imagePreviewBytes, value)) return;
            _imagePreviewBytes = value;
            _imagePreviewCache = null;
            OnPropertyChanged(nameof(ImagePreviewBytes));
            OnPropertyChanged(nameof(ImagePreview));
            OnPropertyChanged(nameof(HasImagePreview));
        }
    }
    public bool HasImagePreview => _imagePreviewBytes != null;
    public ImageSource? ImagePreview
    {
        get
        {
            if (_imagePreviewBytes == null) return null;
            if (_imagePreviewCache?.TryGetTarget(out var cached) == true) return cached;
            var image = MainWindow.DecodeImagePreview(_imagePreviewBytes);
            if (image != null) _imagePreviewCache = new WeakReference<ImageSource>(image);
            return image;
        }
    }
}
