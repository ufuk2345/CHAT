using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace AtolyeChat;

public partial class MainWindow : Window
{
    private const int DiscoveryPort = 47777;
    internal const int ChatPort = 47778;
    private const long MaxFileSizeBytes = 5L * 1024 * 1024 * 1024;
    private const int ChunkSizeBytes = 262144;
    private const string GeneralRoomId = "general";

    private static readonly (string Label, string Hex)[] AdminColorPresets =
    [
        ("Altın Sarısı", "#FFD54F"),
        ("Gece Moru", "#B388FF"),
        ("Neon Kızıl", "#FF5252"),
        ("Zümrüt", "#69F0AE"),
        ("Buz Mavisi", "#40C4FF"),
        ("Turkuaz", "#4DD0E1"),
        ("Beyaz", "#FFFFFF")
    ];

    // Only these identifiers may be resolved from a peer. Never load a peer-supplied path.
    private static readonly (string Id, string Name, string Sky, string Light, string Ink)[] AvatarPresets =
    [
        ("art:moon", "Hilal", "#12162F", "#CEDCFF", "#080E23"),
        ("art:gate", "Kızıl Geçit", "#480E21", "#FF6248", "#1B0711"),
        ("art:forest", "Çamlık", "#113639", "#8DE4BA", "#052326"),
        ("art:bloom", "Sakura", "#411D50", "#FFB9DB", "#3B102F"),
        ("art:raven", "Kuzgun", "#30323B", "#F2F2F4", "#0A0B10"),
        ("art:horse", "Gece Atı", "#37291F", "#E5CCAB", "#201715"),
        ("art:ice", "Buzul", "#0A284B", "#88E7FF", "#071C3D"),
        ("art:sunset", "Ufuk", "#641C3B", "#FFB954", "#331326")
    ];
    private static readonly Dictionary<string, BitmapSource> portraitCache = new();
    private static BitmapSource? ProfilePicture(string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) return null;
        if (!key.StartsWith("art:", StringComparison.Ordinal))
            return File.Exists(key) ? LoadBoundedImage(key, 256) : null;
        if (portraitCache.TryGetValue(key, out var cached)) return cached;
        int index = Array.FindIndex(AvatarPresets, a => a.Id == key);
        if (index < 0) return null;
        var art = AvatarPresets[index];
        var sky = ChatTheme.Make(art.Sky);
        var ink = ChatTheme.Make(art.Ink);
        var light = ChatTheme.Make(art.Light);
        var bright = ChatTheme.MixBrush(light,ChatTheme.White,.67);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(2.56,2.56));
            void Shape(Brush color, string path) => dc.DrawGeometry(color,null,Geometry.Parse(path));
            void Star(double x, double y, double r)
            {
                dc.PushTransform(new TranslateTransform(x,y));
                dc.PushTransform(new ScaleTransform(r/5,r/5));
                Shape(bright,"M0,-6 Q1,-1 5,0 Q1,1 0,6 Q-1,1 -5,0 Q-1,-1 0,-6Z");
                dc.Pop(); dc.Pop();
            }
            var backdrop = new RadialGradientBrush(ChatTheme.MixBrush(sky,light,.52).Color,sky.Color)
            { Center = new Point(.5,.63), GradientOrigin = new Point(.5,.63), RadiusX=.64, RadiusY=.65 };
            dc.DrawRectangle(backdrop,null,new Rect(0,0,100,100));
            Star(27,24,3); Star(78,37,2.5); Star(63,14,2);
            if (index is 1 or 2 or 4 or 5 or 7)
                dc.DrawEllipse(new LinearGradientBrush(bright.Color,light.Color,90),null,new Point(50,48),31,31);
            switch (index)
            {
                case 0:
                    Shape(new LinearGradientBrush(bright.Color,light.Color,65),
                        "M60,17 A33,33 0 1 0 81,61 A28,28 0 0 1 60,17Z");
                    Star(63,38,9); Star(80,24,4);
                    Shape(ink,"M0,82 Q12,69 31,80 Q49,68 67,80 Q81,65 100,72 V100 H0Z");
                    break;
                case 1:
                    Shape(ink,"M9,25 Q50,34 91,25 L86,34 Q50,42 14,34Z M20,43 H80 V48 H20Z M31,36 H38 L35,81 H25Z M62,36 H69 L75,81 H65Z M47,36 H53 V44 H47Z");
                    Shape(ink,"M0,54 L16,65 33,72 50,76 73,68 100,51 V100 H0Z");
                    Shape(light,"M45,76 H55 L63,80 H37 Z M34,84 H66 L74,89 H26Z");
                    break;
                case 2:
                    Shape(ChatTheme.MixBrush(sky,light,.25),"M0,66 L25,39 44,58 68,34 100,62 V100 H0Z");
                    foreach (var (x,y,scale) in new[]{(22,46,.69),(79,38,.83),(49,21,1.0)})
                    {
                        dc.PushTransform(new TranslateTransform(x,y));
                        dc.PushTransform(new ScaleTransform(scale,scale));
                        Shape(ink,"M0,0 L-13,25 -6,22 -19,40 -9,37 -24,57 -3,54 -3,72 3,72 3,54 24,57 9,37 19,40 6,22 13,25 Z");
                        dc.Pop();dc.Pop();
                    }
                    Shape(ink,"M0,68 Q45,91 100,71 V100 H0Z");
                    break;
                case 3:
                    Shape(ink,"M0,85 Q56,65 100,10 L100,19 Q66,66 0,96Z M72,47 Q60,31 62,8 L67,31 78,43Z");
                    for(int i=0;i<5;i++)
                    {
                        dc.PushTransform(new RotateTransform(72*i,48,51));
                        Shape(new LinearGradientBrush(bright.Color,light.Color,90),
                            "M48,53 C35,44 28,22 44,17 L48,23 53,17 C69,23 61,44 48,53Z");
                        dc.Pop();
                    }
                    dc.DrawEllipse(sky,null,new Point(48,51),6,6);
                    Star(48,51,4);
                    break;
                case 4:
                    Shape(ink,"M47,45 Q43,34 31,30 L6,23 15,34 8,32 24,44 15,42 Q27,55 41,56 L30,71 45,65 50,78 55,64 70,70 59,55 Q75,51 87,38 L77,41 94,28 83,31 93,18 Q58,24 54,42 L53,36 61,34 53,31 Q46,29 47,45Z");
                    Shape(ink,"M0,73 Q27,57 47,81 Q78,66 100,74 V100 H0Z");
                    break;
                case 5:
                    Shape(ink,"M21,87 Q23,71 43,58 L49,47 34,54 23,64 15,56 27,41 35,28 35,15 45,24 52,14 53,24 Q71,23 82,46 L71,42 Q86,58 84,83 L73,67 77,87Z");
                    Shape(light,"M32,39 L41,35 36,41Z M54,31 Q73,44 69,65 Q65,42 54,31Z");
                    break;
                case 6:
                    Star(51,28,10);Star(68,24,4);
                    Shape(light,"M0,83 L25,42 34,51 50,33 64,51 75,44 100,80 V100 H0Z");
                    Shape(ink,"M0,90 L25,42 22,61 30,55 32,62 50,33 44,56 53,51 39,77 62,59 75,44 70,64 78,58 100,83 V100 H0Z");
                    Shape(bright,"M31,61 L50,33 61,48 50,44 43,55 44,49Z");
                    break;
                case 7:
                    Shape(sky,"M0,32 L32,60 45,55 56,65 77,47 100,39 V100 H0Z");
                    Shape(light,"M0,65 H100 V100 H0Z");
                    Shape(ink,"M0,45 L45,69 18,75 44,78 14,84 H0Z M100,52 L61,68 88,73 54,78 100,86Z M0,82 Q55,98 100,77 V100 H0Z");
                    Shape(bright,"M43,67 H60 L47,70 H55 L41,74 49,70 H38Z M40,80 H58 L46,83Z");
                    break;
            }
            dc.Pop();
        }
        var result = new RenderTargetBitmap(256,256,96,96,PixelFormats.Pbgra32);
        result.Render(visual);
        result.Freeze();
        return portraitCache[key] = result;
    }

    private static readonly string PrimaryRoot = ResolveDataRoot();
    public static string DataRoot { get; private set; } = PrimaryRoot;

    private static string ResolveDataRoot()
    {
        try
        {
            string exePath = Environment.ProcessPath ?? "";
            string exeDir = !string.IsNullOrEmpty(exePath)
                ? (Path.GetDirectoryName(exePath) ?? AppContext.BaseDirectory)
                : AppContext.BaseDirectory;

            string probe = Path.Combine(exeDir, $".write_test_{Guid.NewGuid():N}");
            File.WriteAllText(probe, "ok");
            File.Delete(probe);
            return exeDir;
        }
        catch
        {
            try
            {
                string fallback = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "AtolyeChat");
                Directory.CreateDirectory(fallback);
                return fallback;
            }
            catch
            {
                return AppContext.BaseDirectory;
            }
        }
    }

    private static string HistoryFilePath => Path.Combine(
        DataRoot,
        "gecmis_log.json");

    private bool historyLoaded;

    private static readonly string[] QuickEmojis =
    [
        "😀", "😂", "🤣", "😊", "😎", "👍", "👌", "😒", "👎", "🔥",
        "❤️", "👏", "🤝", "🙏", "🤔", "👀", "🎉", "⚡",
        "💻", "🖥️", "📁", "🚀", "☕", "😅", "🫡", "✅"
    ];

    private string username = Environment.UserName;
    private string myId = "";
    private FileStream? profileLock;
    private EventWaitHandle? identityLock;
    private bool networkReady;
    private bool notificationsEnabled = true;

    private static string LoadLocalIdentity(string root)
    {
        string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AtolyeChat", "device.id");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (!File.Exists(path)) AppSettings.WriteAtomic(path, Guid.NewGuid().ToString());
        if (!Guid.TryParse(File.ReadAllText(path), out var device)) throw new InvalidDataException();
        if (root == PrimaryRoot) return device.ToString();
        // USB kopyaları başka bilgisayarlarda aynı ağ kimliğini kullanmasın.
        byte[] bytes = SHA256.HashData(Encoding.UTF8.GetBytes($"{device:N}/{Path.GetFileName(root)}"));
        return new Guid(bytes.AsSpan(0,16)).ToString();
    }

    private static IEnumerable<string> ProfileRoots()
    {
        yield return PrimaryRoot;
        string profiles = Path.Combine(PrimaryRoot, "Profiller");
        if (Directory.Exists(profiles))
            foreach (var path in Directory.EnumerateDirectories(profiles))
                if (Guid.TryParseExact(Path.GetFileName(path), "N", out _) &&
                    !File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint)) yield return path;
    }

    private static string ProfileName(string root)
    {
        string file = Path.Combine(root, "ayarlar.json");
        if (!File.Exists(file)) return "";
        using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(file));
        return doc.RootElement.TryGetProperty("DisplayName", out var name) ? name.GetString()?.Trim() ?? "" : "";
    }

    private string? SelectProfile(string name, bool startup)
    {
        if (string.IsNullOrWhiteSpace(name)) return "Kullanıcı adı boş olamaz.";
        try
        {
            using var gate = new Mutex(false, @"Local\AtolyeChat.ProfileSelection");
            try { if (!gate.WaitOne(1500)) return "Profil meşgul. Tekrar dene."; }
            catch (AbandonedMutexException) { }
            try
            {
                string? match = ProfileRoots().FirstOrDefault(root =>
                    string.Equals(ProfileName(root), name, StringComparison.OrdinalIgnoreCase));
                if (!startup && match != null && match != DataRoot) return "Bu ad başka bir yerel profile ait.";
                string root = startup ? match ?? (ProfileName(PrimaryRoot).Length == 0
                    ? PrimaryRoot : Path.Combine(PrimaryRoot, "Profiller", Guid.NewGuid().ToString("N"))) : DataRoot;
                if (startup)
                {
                    Directory.CreateDirectory(root);
                    myId = LoadLocalIdentity(root);
                    identityLock = new EventWaitHandle(false, EventResetMode.ManualReset, $@"Local\AtolyeChat.Profile.{myId}", out bool acquired);
                    if (!acquired) return "Profil zaten açık. Başka bir ad gir.";
                    profileLock = new FileStream(Path.Combine(root, ".session.lock"), FileMode.OpenOrCreate,
                        FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
                    DataRoot = root;
                    AppSettings.Load(root);
                }
                var settings = AppSettings.Current;
                string old = settings.DisplayName;
                settings.DisplayName = name;
                AppSettings.Save();
                if (AppSettings.SaveFailed)
                {
                    settings.DisplayName = old;
                    return "Profil kaydedilemedi. Yazma iznini kontrol et.";
                }
                username = name;
                return null;
            }
            finally { gate.ReleaseMutex(); }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            return "Profil açılamadı. Dosyaları ve izinleri kontrol et.";
        }
    }

    private void ReleaseProfile()
    {
        profileLock?.Dispose();
        profileLock = null;
        identityLock?.Dispose();
        identityLock = null;
    }

    private string? customAvatarPath;
    private string myAvatarEmoji = "";
    private string myAvatarColorHex = "";

    private readonly HashSet<string> expandedRoomIds = new();

    private bool isAdminAuthenticated = false;
    private string adminNameColorHex = "#FFD54F";

    private readonly Dictionary<string, AdminGrant> grants = new();
    private AdminPerms myGrantedPerms = AdminPerms.None;
    private string myGrantedColorHex = "";
    private DateTime myGrantExpiresUtc = DateTime.MinValue;
    private string myGrantedByName = "";

    private System.Net.Sockets.UdpClient? udp;
    private System.Net.Sockets.TcpListener? tcp;
    private CancellationTokenSource? cancellation;

    private readonly TimeSpan typingThrottle = TimeSpan.FromMilliseconds(1500);
    private readonly TimeSpan typingHideAfter = TimeSpan.FromSeconds(4);

    private readonly Dictionary<string, PeerInfo> peers = new();
    private readonly Dictionary<string, RoomInfo> knownRooms = new();
    private readonly HashSet<string> joinedRoomIds = new() { GeneralRoomId };
    private readonly Dictionary<string, ChatSession> sessions = new();
    private readonly List<HistoryEntry> historyEntries = new();
    private readonly object historyLock = new();

    private ChatSession? generalSession;
    private StackPanel? roomsTreePanel;
    private TabItem? directHome;
    private TabItem? lastRoomTab;
    private Border? profileCardBorder;
    private Border? inlineAvatarPanel;
    private Popup? avatarPopup;
    private Border? avatarPopupCard;
    private Popup? themePopup;
    private Border? themePopupCard;
    private StackPanel? profileStackContainer;
    private Button? adminButton;
    private Border? accentBar;
    private Border? accentSwatch;
    private Border? topThemeBar;
    private Button? topThemePickerBtn;
    private Button? topDarkLightBtn;
    private TextBlock? topThemeLabel;
    private Button? underThemeCreateRoomBtn;
    private PeerListItem? rightClickedUser;

    // Seçili mesaj metni için yüzen "Kopyala" baloncuk durumu.
    private Popup? messageCopyPopup;
    private Button? messageCopyButton;
    private System.Windows.Shapes.Path? messageCopyIcon;
    private System.Windows.Shapes.Path? messageCopyTail;
    private TextBox? messageCopyAnchor;
    private bool messageCopyPopupOpen;
    private bool messageCopyDismissWired;

    private bool applyingTheme;
    private bool themeSwitchUpdateQueued;
    private bool askingName;
    private bool _ownedRoomsNotifiedOnClose;

    private const uint FLASHW_ALL = 3;
    private const uint FLASHW_TIMERNOFG = 12;

    [StructLayout(LayoutKind.Sequential)]
    private struct FLASHWINFO
    {
        public uint cbSize;
        public IntPtr hwnd;
        public uint dwFlags;
        public uint uCount;
        public uint dwTimeout;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FlashWindowEx(ref FLASHWINFO pwfi);

    private void ApplyProfileSettings()
    {
        var st = AppSettings.Current;
        st.MutedChats ??= new();
        st.HiddenChats ??= new();
        notificationsEnabled = st.NotificationsEnabled;
        SoundBtn.Content = notificationsEnabled ? "🔔" : "🔕";
        customAvatarPath = st.AvatarPath;
        if (!string.IsNullOrWhiteSpace(st.DisplayName)) username = st.DisplayName;
        myAvatarEmoji = st.AvatarEmoji ?? "";
        myAvatarColorHex = st.AvatarColor ?? "";
        _screenShareQuality = (ScreenShareQuality)Math.Clamp(st.Quality, 0, 2);
        ThemeLibrary.Apply(st.ThemeId, st.Dark, st.CustomAccent, st.CustomBackground);
    }

    public MainWindow()
    {
        InitializeComponent();
        ApplyAppIcon();
        AppSettings.Load(DataRoot);
        DirectShortcut.Style = ChatPreferencesButton.Style = ControlStyles.RoundedButtonStyle(9);
        ApplyProfileSettings();
        AppTheme.ThemeChanged += HandleAppThemeChanged;
        AppTheme.ThemeChanged += RefreshMessageCopyPopupTheme;

        // İlk tema uygulamasını eksiksiz yap: seçili temanın tüm renk, fırça ve
        // vurgu değerleri baştan arayüze yansın; tema değişiminde düzeltme beklemesin.
        HandleAppThemeChanged();

        knownRooms[GeneralRoomId] = new RoomInfo
        {
            RoomId = GeneralRoomId,
            Name = "Genel Sohbet",
            IsLocked = false,
            PasswordHash = "",
            OwnerId = "system",
            LastSeen = DateTime.MaxValue
        };

        try
        {
            AskUsername(isStartup: true);
            if (profileLock == null)
            {
                isExiting = true;
                Application.Current.Shutdown();
                return;
            }
            ApplyProfileSettings();
            HandleAppThemeChanged();

            // Varsayılan dikey oranı koru; küçük atölye ekranlarında taşma olmasın.
            var workArea = SystemParameters.WorkArea;
            double availableHeight = Math.Max(1, workArea.Height - 16);
            double availableWidth = Math.Max(1, workArea.Width - 16);
            MinHeight = Math.Min(MinHeight, availableHeight);
            MinWidth = Math.Min(MinWidth, availableWidth);
            Height = Math.Min(Height, availableHeight);
            Width = Math.Min(availableWidth, Math.Max(MinWidth, Math.Min(Width, Height * 1150.0 / 820.0)));

            generalSession = CreateSessionTab(
                sessionId: GeneralRoomId,
                roomId: GeneralRoomId,
                title: "🌐 Genel Sohbet",
                subtitle: "Yerel ağ ortak odası • Dosya bırakabilirsin (Maks. 5 GB)",
                targetPeerId: null,
                closable: false);

            InjectLeftPanelControls();
            RefreshRoomsList();
            RefreshProfileCard();
            LoadTemporaryHistory();
        }
        catch (Exception ex)
        {
            try
            {
                File.AppendAllText(
                    Path.Combine(DataRoot, "hata_log.txt"),
                    $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} Başlangıç hatası: {ex}{Environment.NewLine}");
            }
            catch { }
            if (profileLock == null || generalSession == null)
            {
                ReleaseProfile();
                isExiting = true;
                MessageBox.Show("Oturum açılamadı. CHAT’i yeniden başlat.", "CHAT");
                Application.Current.Shutdown();
                return;
            }
        }

        CardCover.SizeChanged += (_,_) => PositionCover(CardCover,AppSettings.Current.CoverPosition);
        CardCover.Loaded += (_,_) => RefreshCardCover();
        StateChanged += (_,_) => SyncCoverClock();
        IsVisibleChanged += (_,_) => SyncCoverClock();
        Loaded += async (_, _) =>
        {
            RefreshCardCover();
            // Tray ikonu (WinForms.NotifyIcon) tek dosya (single-file) publish'te erken
            // System.Windows.Forms tip yüklemesi yapar ve isim girişi penceresinden önce
            // çalıştırıldığında başlangıç akışını bozar. Bu yüzden AskUsername modal
            // dialogından sonra, Loaded'da (ana pencere görünür oldukça) başlatılır.
            try { InitializeTray(); } catch { }



            RefreshUsers();
            if (!AppSettings.Current.TourOffered && IsVisible && !isExiting)
            {
                try
                {
                    ShowChatTour(true);
                    AppSettings.Current.TourOffered = true;
                    AppSettings.Save();
                }
                catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
            }
            if (isExiting || !IsLoaded) return;
            await StartNetwork();
        };

        Closed += (_, _) =>
        {

            SaveDrafts();
            coverClock.Stop();
            playingCovers.Clear();
            FlushHistory();
            AppTheme.ThemeChanged -= HandleAppThemeChanged;
            AppTheme.ThemeChanged -= RefreshMessageCopyPopupTheme;
            StopNetwork();
            ReleaseProfile();
        };
    }

    protected override async void OnClosing(CancelEventArgs e)
    {
        if (isExiting)
        {
            base.OnClosing(e);
            return;
        }

        // Kullanıcı X butonuna bastığında veya pencereyi kapatmaya çalıştığında
        // uygulamayı sonlandırmak yerine sistem tepsisine gizle; ağ bağlantısı
        // arka planda aktif kalsın. Gerçek çıkış yalnızca tepsi menüsündeki
        // "Çıkış" seçeneğiyle yapılır (isExiting == true).
        e.Cancel = true;
        if (!AppSettings.Current.CloseToTray || trayIcon?.Icon == null)
        {
            if (!isExiting) ExitApplication();
            return;
        }
        HideToTray();
    }

    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);

        // Küçültme (-) tuşu / WindowState.Minimized ile pencere normal şekilde
        // görev çubuğunda küçülmüş olarak kalır; tepsiye taşınmaz.
    }

    private void ApplyAppIcon()
    {
        try
        {
            string[] candidatePaths =
            [
                Path.Combine(AppContext.BaseDirectory, "CHAT.ico"),
                Path.Combine(DataRoot, "CHAT.ico")
            ];

            string? foundPath = candidatePaths.FirstOrDefault(File.Exists);
            if (!string.IsNullOrWhiteSpace(foundPath))
            {
                using var iconStream = File.OpenRead(foundPath);
                var decoder = BitmapDecoder.Create(
                    iconStream,
                    BitmapCreateOptions.PreservePixelFormat,
                    BitmapCacheOption.OnLoad);

                var bestFrame = decoder.Frames
                    .OrderByDescending(f => f.PixelWidth * f.PixelHeight)
                    .FirstOrDefault();

                if (bestFrame != null)
                {
                    Icon = bestFrame;
                }
            }
        }
        catch { }
    }

    private static ControlTemplate BuildThemeSwitchTemplate()
    {
        var template = new ControlTemplate(typeof(Button));
        var track = new FrameworkElementFactory(typeof(Border));
        track.Name = "TrackBorder";
        track.SetValue(Border.WidthProperty, 70.0);
        track.SetValue(Border.HeightProperty, 28.0);
        track.SetValue(Border.CornerRadiusProperty, new CornerRadius(14));
        track.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        track.SetValue(Border.BackgroundProperty, ChatTheme.InputBg);
        track.SetValue(Border.BorderBrushProperty, ChatTheme.InputBorder);

        var scene = new FrameworkElementFactory(typeof(Grid));
        scene.SetValue(UIElement.ClipProperty, new RectangleGeometry(new Rect(0, 0, 68, 26), 13, 13));
        scene.SetValue(UIElement.IsHitTestVisibleProperty, false);

        // Keep the original landscape geometry and scale it to the smaller track.
        var landscape = new FrameworkElementFactory(typeof(Viewbox));
        landscape.SetValue(Viewbox.StretchProperty, Stretch.Fill);
        var sky = new FrameworkElementFactory(typeof(Grid));
        sky.SetValue(FrameworkElement.WidthProperty, 80.0);
        sky.SetValue(FrameworkElement.HeightProperty, 30.0);

        FrameworkElementFactory MakePath(string geometry, Brush fill, double opacity = 1)
        {
            var shape = new FrameworkElementFactory(typeof(System.Windows.Shapes.Path));
            shape.SetValue(System.Windows.Shapes.Path.DataProperty, Geometry.Parse(geometry));
            shape.SetValue(System.Windows.Shapes.Shape.FillProperty, fill);
            shape.SetValue(UIElement.OpacityProperty, opacity);
            return shape;
        }
        FrameworkElementFactory MakeEllipse(double x, double y, double size, Brush fill, double opacity = 1)
        {
            var shape = new FrameworkElementFactory(typeof(System.Windows.Shapes.Ellipse));
            shape.SetValue(FrameworkElement.WidthProperty, size);
            shape.SetValue(FrameworkElement.HeightProperty, size);
            shape.SetValue(Canvas.LeftProperty, x);
            shape.SetValue(Canvas.TopProperty, y);
            shape.SetValue(System.Windows.Shapes.Shape.FillProperty, fill);
            shape.SetValue(UIElement.OpacityProperty, opacity);
            return shape;
        }

        var day = new FrameworkElementFactory(typeof(Canvas));
        day.Name = "DayScene";
        day.SetValue(Panel.BackgroundProperty, ChatTheme.Accent);
        // Two separate cloud banks create depth rather than a flat icon.
        day.AppendChild(MakePath("M0,25 C8,19 13,22 19,23 C24,14 33,15 37,22 C42,16 50,15 55,20 C58,12 66,11 70,15 C73,8 77,8 80,10 L80,30 L0,30 Z", ChatTheme.White, 0.46));
        day.AppendChild(MakePath("M10,30 L10,28 C16,25 22,26 27,28 C31,21 37,21 43,26 C50,20 57,20 61,23 C65,16 71,17 74,20 C77,15 80,15 80,15 L80,30 Z", ChatTheme.White, 0.92));
        day.AppendChild(MakeEllipse(1, -18, 47, ChatTheme.White, 0.10));
        sky.AppendChild(day);

        var night = new FrameworkElementFactory(typeof(Canvas));
        night.Name = "NightScene";
        night.SetValue(Panel.BackgroundProperty, ChatTheme.PanelBg);
        night.AppendChild(MakeEllipse(36, -17, 64, ChatTheme.White, 0.065));
        night.AppendChild(MakeEllipse(46, -9, 48, ChatTheme.White, 0.08));
        night.AppendChild(MakeEllipse(54, -3, 36, ChatTheme.White, 0.09));
        night.AppendChild(MakePath("M12,5 L13.2,8 L16,9 L13.2,10.2 L12,13 L10.8,10.2 L8,9 L10.8,8 Z", ChatTheme.White));
        night.AppendChild(MakePath("M31,16 L32,18 L34,19 L32,20 L31,22 L30,20 L28,19 L30,18 Z", ChatTheme.White, 0.90));
        night.AppendChild(MakePath("M48,4 L49,6 L51,7 L49,8 L48,10 L47,8 L45,7 L47,6 Z", ChatTheme.White, 0.76));
        night.AppendChild(MakeEllipse(22, 4, 2, ChatTheme.White, 0.72));
        night.AppendChild(MakeEllipse(16, 23, 2, ChatTheme.White, 0.65));
        night.AppendChild(MakeEllipse(40, 25, 1.5, ChatTheme.White, 0.80));
        sky.AppendChild(night);
        landscape.AppendChild(sky);
        scene.AppendChild(landscape);

        var thumb = new FrameworkElementFactory(typeof(Border));
        thumb.Name = "ThumbBorder";
        thumb.SetValue(Border.WidthProperty, 22.0);
        thumb.SetValue(Border.HeightProperty, 22.0);
        thumb.SetValue(Border.CornerRadiusProperty, new CornerRadius(11));
        thumb.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
        thumb.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        thumb.SetValue(FrameworkElement.MarginProperty, new Thickness(3, 0, 0, 0));
        thumb.SetValue(UIElement.EffectProperty, new DropShadowEffect
        {
            Color = Colors.Black, BlurRadius = 5, ShadowDepth = 1, Opacity = 0.44
        });
        var disc = new FrameworkElementFactory(typeof(Grid));
        var sun = new FrameworkElementFactory(typeof(Border));
        sun.Name = "SunDisc";
        sun.SetValue(Border.CornerRadiusProperty, new CornerRadius(11));
        sun.SetValue(Border.BorderThicknessProperty, new Thickness(0.6));
        sun.SetValue(Border.BorderBrushProperty, ChatTheme.White);
        sun.SetValue(Border.BackgroundProperty, ChatTheme.Gold);
        disc.AppendChild(sun);

        var moon = new FrameworkElementFactory(typeof(Border));
        moon.Name = "MoonDisc";
        moon.SetValue(Border.CornerRadiusProperty, new CornerRadius(11));
        moon.SetValue(Border.BorderThicknessProperty, new Thickness(0.6));
        moon.SetValue(Border.BorderBrushProperty, ChatTheme.White);
        moon.SetValue(Border.BackgroundProperty, ChatTheme.White);
        var craters = new FrameworkElementFactory(typeof(Canvas));
        var craterBrush = ChatTheme.ShadeBrush(((SolidColorBrush)ChatTheme.White).Color, -0.43);
        craters.AppendChild(MakeEllipse(3.5, 4.5, 6.4, craterBrush, 0.70));
        craters.AppendChild(MakeEllipse(12.8, 11, 5, craterBrush, 0.82));
        craters.AppendChild(MakeEllipse(5.5, 14.5, 3.2, craterBrush, 0.56));
        craters.AppendChild(MakeEllipse(13.8, 3.6, 2.5, craterBrush, 0.50));
        moon.AppendChild(craters);
        disc.AppendChild(moon);
        thumb.AppendChild(disc);
        scene.AppendChild(thumb);
        track.AppendChild(scene);

        template.VisualTree = track;
        return template;
    }

    private void RestoreDraft(ChatSession session)
    {
        var settings = AppSettings.Current;
        if (!settings.KeepDrafts || settings.Drafts == null ||
            !settings.Drafts.TryGetValue(session.SessionId, out var saved)) return;
        try
        {
            var bytes = System.Security.Cryptography.ProtectedData.Unprotect(Convert.FromBase64String(saved),
                System.Text.Encoding.UTF8.GetBytes(session.SessionId), System.Security.Cryptography.DataProtectionScope.CurrentUser);
            session.InputBox.Text = System.Text.Encoding.UTF8.GetString(bytes);
            session.InputBox.CaretIndex = session.InputBox.Text.Length;
        }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
    }

    private void SaveDrafts()
    {
        var settings = AppSettings.Current;
        if (!settings.KeepDrafts) return;
        settings.Drafts ??= new();
        foreach (var session in sessions.Values)
        {
            var text = session.InputBox.Text;
            if (string.IsNullOrWhiteSpace(text)) { settings.Drafts.Remove(session.SessionId); continue; }
            try
            {
                settings.Drafts[session.SessionId] = Convert.ToBase64String(System.Security.Cryptography.ProtectedData.Protect(
                    System.Text.Encoding.UTF8.GetBytes(text), System.Text.Encoding.UTF8.GetBytes(session.SessionId),
                    System.Security.Cryptography.DataProtectionScope.CurrentUser));
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
        }
        AppSettings.Save();
    }

    private static void UpdateThemeSwitchVisual(Button? button, bool animate = true)
    {
        if (button == null)
            return;

        bool isDark = ChatTheme.IsDark;
        button.ToolTip = isDark ? "Açık moda geç" : "Koyu moda geç";
        System.Windows.Automation.AutomationProperties.SetName(button, (string)button.ToolTip);
        button.ApplyTemplate();
        if (button.Template?.FindName("TrackBorder", button) is not Border track ||
            button.Template.FindName("ThumbBorder", button) is not Border thumb ||
            button.Template.FindName("DayScene", button) is not Canvas day ||
            button.Template.FindName("NightScene", button) is not Canvas night ||
            button.Template.FindName("SunDisc", button) is not Border sun ||
            button.Template.FindName("MoonDisc", button) is not Border moon)
            return;

        string accent = ChatTheme.AccentHex;
        static Color ColorOf(Brush brush) => ((SolidColorBrush)brush).Color;
        static LinearGradientBrush Gradient(Color top, Color bottom)
        {
            var brush = new LinearGradientBrush(top, bottom, 90);
            brush.Freeze();
            return brush;
        }
        track.BorderBrush = ChatTheme.ShadeBrush(accent, isDark ? -0.34 : 0.15);
        day.Background = Gradient(ColorOf(ChatTheme.ShadeBrush(accent, -0.12)),
            ColorOf(ChatTheme.ShadeBrush(accent, 0.50)));
        night.Background = Gradient(ColorOf(ChatTheme.ShadeBrush(accent, -0.87)),
            ColorOf(ChatTheme.ShadeBrush(accent, -0.55)));
        var gold = ColorOf(ChatTheme.Gold);
        sun.Background = Gradient(ColorOf(ChatTheme.ShadeBrush(gold, 0.30)),
            ColorOf(ChatTheme.ShadeBrush(gold, -0.08)));
        moon.Background = Gradient(ColorOf(ChatTheme.White),
            ColorOf(ChatTheme.ShadeBrush(accent, 0.61)));

        // Only the slide and the two scene layers animate. Duplicate theme notifications
        // keep the same animation running, and a quick reverse starts at the current value.
        const double duration = 300;
        static DoubleAnimation Transition(double from, double to) =>
            new(from, to, TimeSpan.FromMilliseconds(duration))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                FillBehavior = FillBehavior.Stop
            };

        void Fade(UIElement element, double targetOpacity)
        {
            if (animate && Equals(element.GetAnimationBaseValue(UIElement.OpacityProperty), targetOpacity))
                return;
            double currentOpacity = element.Opacity;
            element.BeginAnimation(UIElement.OpacityProperty, null);
            element.Opacity = targetOpacity;
            if (animate && Math.Abs(currentOpacity - targetOpacity) > 0.01)
                element.BeginAnimation(UIElement.OpacityProperty, Transition(currentOpacity, targetOpacity));
        }

        Fade(night, isDark ? 1.0 : 0.0);
        Fade(moon, isDark ? 1.0 : 0.0);

        double target = isDark ? track.Width - track.BorderThickness.Left
            - track.BorderThickness.Right - thumb.Width - 6.0 : 0.0;
        var previous = thumb.RenderTransform as TranslateTransform;
        double current = previous?.X ?? 0.0;
        if (animate && previous != null &&
            Equals(previous.GetAnimationBaseValue(TranslateTransform.XProperty), target))
            return;

        var translation = new TranslateTransform(target, 0);
        thumb.RenderTransform = translation;
        if (animate && Math.Abs(current - target) > 0.1)
            translation.BeginAnimation(TranslateTransform.XProperty, Transition(current, target),
                HandoffBehavior.SnapshotAndReplace);
    }
    private void QueueThemeSwitchVisualUpdate()
    {
        if (topDarkLightBtn == null || themeSwitchUpdateQueued)
            return;

        themeSwitchUpdateQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            themeSwitchUpdateQueued = false;
            UpdateThemeSwitchVisual(topDarkLightBtn, !AppSettings.Current.ReduceMotion);
        }));
    }

    private void BuildAccentBar(Panel parent)
    {
        accentBar = new Border
        {
            Height = 3,
            CornerRadius = new CornerRadius(2),
            Background = AppTheme.AccentBrush,
            Margin = new Thickness(0, 4, 0, 6)
        };
        accentSwatch = new Border
        {
            Width = 10,
            Height = 10,
            CornerRadius = new CornerRadius(5),
            Background = AppTheme.AccentBrush,
            HorizontalAlignment = HorizontalAlignment.Right,
            Visibility = Visibility.Collapsed
        };

        topThemeBar = new Border
        {
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(7, 5, 7, 5),
            Margin = new Thickness(0, 2, 0, 6)
        };

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        topThemeLabel = new TextBlock
        {
            Text = "🎨 Tema",
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        Grid.SetColumn(topThemeLabel, 0);

        topThemePickerBtn = new Button
        {
            Content = "Seç",
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Padding = new Thickness(8, 0, 8, 0),
            Height = 28,
            Margin = new Thickness(4, 0, 0, 0),
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand,
            ToolTip = "Hazır temaları aç",
            Style = ControlStyles.RoundedButtonStyle(6)
        };
        topThemePickerBtn.Click += (_, _) => ToggleInlineThemePanel();
        Grid.SetColumn(topThemePickerBtn, 1);

        topDarkLightBtn = new Button
        {
            Content = ChatTheme.IsDark ? "🌙" : "☀️",
            Width = 70,
            MinWidth = 70,
            Height = 28,
            Padding = new Thickness(0),
            Margin = new Thickness(6, 0, 0, 0),
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            Cursor = Cursors.Hand,
            FocusVisualStyle = null,
            ToolTip = ChatTheme.IsDark ? "Açık Moda Geç" : "Koyu Moda Geç",
            Template = BuildThemeSwitchTemplate()
        };
        topDarkLightBtn.Loaded += (_, _) => UpdateThemeSwitchVisual(topDarkLightBtn, animate: false);
        topDarkLightBtn.Click += (_, _) =>
        {
            // Gerçek koyu/açık mod geçişi: seçili tema korumalı, hem koyu hem açık
            // modda seçili temanın kendi yüzey denge ile uygulanır.
            bool nextDark = !ChatTheme.IsDark;
            ThemeLibrary.Apply(AppSettings.Current.ThemeId, nextDark, AppSettings.Current.CustomAccent, AppSettings.Current.CustomBackground);
            AppSettings.Current.Dark = nextDark;
            AppSettings.Save();
        };
        Grid.SetColumn(topDarkLightBtn, 2);

        grid.Children.Add(topThemeLabel);
        grid.Children.Add(topThemePickerBtn);
        topDarkLightBtn.Margin = new Thickness(0);
        TopModeSlot.Content = topDarkLightBtn;
        topThemeBar.Visibility = Visibility.Collapsed;
        topThemeBar.Child = grid;

        underThemeCreateRoomBtn = new Button
        {
            Content = "+ Oda Oluştur",
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Height = 32,
            Margin = new Thickness(0, 4, 0, 6),
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand,
            ToolTip = "Yeni açık veya şifreli oda oluştur",
            Style = ControlStyles.RoundedButtonStyle(8)
        };
        underThemeCreateRoomBtn.Click += (_, _) => OpenCreateRoomDialog();

        roomsTreePanel = new StackPanel
        {
            Margin = new Thickness(0, 2, 0, 8)
        };

        parent.Children.Add(topThemeBar);
        RoomScroller.Content = roomsTreePanel;
        parent.Children.Add(accentSwatch);
    }

    private void EnsureThemePopup()
    {
        if (themePopup != null || topThemePickerBtn == null)
            return;

        themePopupCard = new Border
        {
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(8),
            MinWidth = 210,
            Background = ChatTheme.CardBg,
            BorderBrush = ChatTheme.BorderStrong
        };

        themePopup = new Popup
        {
            PlacementTarget = topThemePickerBtn,
            Placement = PlacementMode.Bottom,
            StaysOpen = false,
            AllowsTransparency = true,
            PopupAnimation = SystemParameters.ClientAreaAnimation ? PopupAnimation.Fade : PopupAnimation.None,
            Child = themePopupCard
        };

        LocationChanged += (_, _) =>
        {
            if (themePopup is { IsOpen: true })
                themePopup.IsOpen = false;
        };
    }

    private void RebuildThemePopupContent()
    {
        if (themePopupCard == null)
            return;

        themePopupCard.SetResourceReference(Border.BackgroundProperty, "ChatFloatingSurface");
        themePopupCard.SetResourceReference(Border.BorderBrushProperty, "SurfaceBorderBrush");

        var stack = new StackPanel();

        var headerDock = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        var titleText = new TextBlock
        {
            Text = "Hazır Temalar",
            Foreground = ChatTheme.Text,
            FontSize = 12,
            FontWeight = FontWeights.Bold,
            VerticalAlignment = VerticalAlignment.Center
        };
        DockPanel.SetDock(titleText, Dock.Left);

        var closeBtn = new Button
        {
            Content = "✕",
            Width = 22,
            Height = 22,
            MinWidth = 22,
            MinHeight = 22,
            Padding = new Thickness(0),
            FontSize = 11,
            FontWeight = FontWeights.Bold,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Background = Brushes.Transparent,
            Foreground = ChatTheme.TextMuted,
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand
        };
        DockPanel.SetDock(closeBtn, Dock.Right);
        closeBtn.Click += (_, _) =>
        {
            if (themePopup != null)
                themePopup.IsOpen = false;
        };

        headerDock.Children.Add(closeBtn);
        headerDock.Children.Add(titleText);
        stack.Children.Add(headerDock);

        foreach (var preset in ThemeLibrary.Presets)
        {
            bool isActive = string.Equals(AppSettings.Current.ThemeId, preset.Id, StringComparison.OrdinalIgnoreCase);

            var cardBtn = new Button
            {
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(8, 5, 8, 5),
                Margin = new Thickness(0, 0, 0, 4),
                Background = isActive ? ChatTheme.PanelBg : Brushes.Transparent,
                BorderBrush = isActive ? AppTheme.AccentBrush : ChatTheme.Border,
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand,
                Style = ControlStyles.RoundedButtonStyle(6)
            };

            var row = new DockPanel();
            var dot = new Border
            {
                Width = 10,
                Height = 10,
                CornerRadius = new CornerRadius(5),
                Background = BrushFromHex(preset.AccentHex),
                Margin = new Thickness(0, 0, 7, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            DockPanel.SetDock(dot, Dock.Left);

            var nameText = new TextBlock
            {
                Text = isActive ? $"{preset.Name} • Aktif" : preset.Name,
                // Tema adları her zaman net, okunabilir bir ton kalsın: koyu modda beyaz/çok açık,
                // açık modda koyu/siyah. Aksan rengine veya silik griye sinkirme.
                Foreground = ChatTheme.Text,
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };

            row.Children.Add(dot);
            row.Children.Add(nameText);
            cardBtn.Content = row;

            string themeId = preset.Id;
            cardBtn.Click += (_, _) =>
            {
                AppSettings.Current.ThemeId = themeId;
                AppSettings.Current.CustomAccent = null;
                AppSettings.Current.CustomBackground = null;
                ThemeLibrary.Apply(themeId, ChatTheme.IsDark);
                AppSettings.Save();
                if (themePopup != null)
                    themePopup.IsOpen = false;
            };

            stack.Children.Add(cardBtn);
        }

        themePopupCard.Child = stack;
    }

    private void ToggleInlineThemePanel()
    {
        EnsureThemePopup();
        if (themePopup == null)
            return;

        if (themePopup.IsOpen)
        {
            themePopup.IsOpen = false;
            return;
        }

        RebuildThemePopupContent();
        themePopup.IsOpen = true;
    }

    private void RefreshAccentBar()
    {
        if (accentBar != null)
            accentBar.Background = AppTheme.AccentBrush;
        if (accentSwatch != null)
            accentSwatch.Background = AppTheme.AccentBrush;
    }

    private void ApplyThemeColors()
    {
        Background = ChatTheme.WindowBg;
        RefreshAccentBar();
        ApplyLeftPanelTheme();
        RefreshSessionsTheme();
        RefreshUsers();
        RefreshAllRoomMemberLists();
        // Oda/kanal satırları ve başlık/durum/üye alanları tema geçişinde
        // güncel ChatTheme renkleriyle yeniden boyansın; null/güvenli zaten
        // RefreshRoomsList içinde kontrol edilir.
        RefreshRoomsList();

        // Keep the original light-mode gradient; dark modes use the radial accent wash.
        bool useRadialGlow = ChatTheme.IsDark || string.Equals(AppSettings.Current.ThemeId, "discord-gece", StringComparison.OrdinalIgnoreCase);
        if (LeftPanelSoftTopGlow != null)
        {
            LeftPanelSoftTopGlow.Background = ChatTheme.SoftTopGlowBrush;
            LeftPanelSoftTopGlow.Visibility = useRadialGlow ? Visibility.Collapsed : Visibility.Visible;
        }
        if (ChatSoftTopGlow != null)
        {
            ChatSoftTopGlow.Background = ChatTheme.SoftTopGlowBrush;
            ChatSoftTopGlow.Visibility = useRadialGlow ? Visibility.Collapsed : Visibility.Visible;
        }

        // Tema değişiminde eski gölge/parlaktan arınmak: açık popup/inline panelleri
        // da yeni tema değerleriyle yeniden düzenlenir (efekt takılmaz).
        if (themePopupCard != null)
        {
            themePopupCard.SetResourceReference(Border.BackgroundProperty, "ChatFloatingSurface");
            themePopupCard.SetResourceReference(Border.BorderBrushProperty, "SurfaceBorderBrush");
            themePopupCard.Effect = null;
        }
        if (avatarPopupCard != null)
        {
            avatarPopupCard.SetResourceReference(Border.BackgroundProperty, "ProfilePopupSurface");
            avatarPopupCard.SetResourceReference(Border.BorderBrushProperty, "SurfaceBorderBrush");
            avatarPopupCard.Effect = null;
        }
        if (inlineAvatarPanel != null)
        {
            inlineAvatarPanel.Background = ChatTheme.CardBg;
            inlineAvatarPanel.BorderBrush = ChatTheme.BorderStrong;
            inlineAvatarPanel.Effect = null;
        }

        if (topThemeBar != null)
        {
            topThemeBar.Background = ChatTheme.CardBg;
            topThemeBar.BorderBrush = ChatTheme.AccentCardBorder;
            topThemeBar.Effect = null;
        }

    }

    private void HandleAppThemeChanged()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(HandleAppThemeChanged));
            return;
        }

        if (applyingTheme)
            return;

        applyingTheme = true;
        try
        {
            ApplyThemeColors();
            QueueThemeSwitchVisualUpdate();
        }
        catch (Exception ex)
        {
            try
            {
                File.AppendAllText(
                    Path.Combine(DataRoot, "hata_log.txt"),
                    $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} Tema hatası: {ex.Message}{Environment.NewLine}");
            }
            catch { }
        }
        finally
        {
            applyingTheme = false;
        }
    }

    // =====================================================================
    //  MESAJ SEÇİMİ İÇİN YÜZEN "KOPYALA" BALONCUĞU
    // =====================================================================

    private void AttachMessageCopyPopup(ListBox messagesList)
    {
        if (messagesList == null) return;

        // Tek bir AddHandler'ın geçersiz işleyici türü ile karşılaşması
        // (ör. TextBoxBase.SelectionChangedEvent'ın beklediği delegate türü
        // SelectionChangedEventHandler'den farklı olması) tüm oturum sekmesi
        // oluşturmasını iptal edemez: her kayıt ayrı ayrı korunur.
        static void SafeAdd(ListBox list, RoutedEvent routedEvent, Delegate handler, bool handledEventsToo = false)
        {
            try { list.AddHandler(routedEvent, handler, handledEventsToo); } catch { }
        }

        SafeAdd(messagesList, TextBoxBase.SelectionChangedEvent, new RoutedEventHandler(OnMessageTextSelectionChanged), handledEventsToo: true);
        SafeAdd(messagesList, UIElement.MouseUpEvent, new MouseButtonEventHandler(OnMessageTextMouseUp), handledEventsToo: true);
        SafeAdd(messagesList, TextBoxBase.GotFocusEvent, new RoutedEventHandler(OnMessageTextGotFocus));
        SafeAdd(messagesList, TextBoxBase.LostFocusEvent, new RoutedEventHandler(OnMessageTextLostFocus));
    }

    private void OnMessageTextMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || e.OriginalSource is not Visual origin) return;
        var box = origin as TextBox ?? FindAncestor<TextBox>(origin);
        if (box?.Tag as string != "message") return;
        if (box.SelectionLength > 0) ShowMessageCopyPopup(box);
        else HideMessageCopyPopup();
    }

    private void AttachMessageCopyPopupScroll(ListBox messagesList)
    {
        if (messagesList == null) return;
        var scroll = FindDescendant<ScrollViewer>(messagesList);
        if (scroll != null)
            scroll.ScrollChanged += (_, _) => HideMessageCopyPopup();
    }

    private void EnsureMessageCopyPopup()
    {
        if (messageCopyPopup != null) return;
        var line = new StackPanel { Orientation = Orientation.Horizontal };
        messageCopyIcon = RoomIcon("M8,8 H21 V21 H8 Z M5,16 H3 V3 H16 V5", 15, "LeftTextBrush");
        line.Children.Add(messageCopyIcon);
        line.Children.Add(new TextBlock
        {
            Text = "Kopyala", FontSize = 12.5, FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(7,0,0,0), VerticalAlignment = VerticalAlignment.Center
        });
        var button = new Button
        {
            Content = line, Padding = new Thickness(12,7,12,7), MinHeight = 34,
            Style = ControlStyles.RoundedButtonStyle(10), BorderThickness = new Thickness(1),
            Focusable = false, Cursor = Cursors.Hand, UseLayoutRounding = true
        };
        System.Windows.Automation.AutomationProperties.SetName(button, "Seçili metni kopyala");
        button.Click += (_, _) =>
        {
            var selected = messageCopyAnchor?.SelectedText;
            if (!string.IsNullOrEmpty(selected)) TrySetClipboard(selected);
            HideMessageCopyPopup();
        };
        messageCopyButton = button;
        var bubble = new Grid { UseLayoutRounding = true };
        button.Margin = new Thickness(6,9,6,9);
        var tail = messageCopyTail = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M0,0 L7,7 L14,0"), StrokeThickness = 1,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0,2,0,2), IsHitTestVisible = false,
            RenderTransformOrigin = new Point(.5,.5)
        };
        bubble.Children.Add(button);
        bubble.Children.Add(tail);
        messageCopyPopup = new Popup
        {
            AllowsTransparency = true, StaysOpen = true, Focusable = false,
            Placement = PlacementMode.Custom, Child = bubble,
            PopupAnimation = SystemParameters.ClientAreaAnimation ? PopupAnimation.Fade : PopupAnimation.None,
            CustomPopupPlacementCallback = PositionCopyPopup
        };
        messageCopyPopup.Opened += (_, _) =>
        {
            if (messageCopyAnchor is not { IsVisible: true } box || !bubble.IsVisible) return;
            var first = box.GetRectFromCharacterIndex(box.SelectionStart);
            if (first.IsEmpty) return;
            bool below = bubble.PointToScreen(new Point()).Y > box.PointToScreen(first.TopLeft).Y;
            tail.VerticalAlignment = below ? VerticalAlignment.Top : VerticalAlignment.Bottom;
            tail.RenderTransform = new ScaleTransform(1, below ? -1 : 1);
        };
    }

    private void RefreshMessageCopyPopupTheme()
    {
        if (messageCopyButton == null || messageCopyIcon == null) return;
        if (messageCopyTail != null)
        {
            messageCopyTail.Fill = ChatTheme.PanelBg2;
            messageCopyTail.Stroke = ChatTheme.BorderStrong;
        }
        messageCopyButton.Background = ChatTheme.PanelBg2;
        messageCopyButton.BorderBrush = ChatTheme.BorderStrong;
        messageCopyButton.Foreground = ChatTheme.Text;
        messageCopyIcon.Stroke = ChatTheme.ReadableText(ChatTheme.Accent, ChatTheme.PanelBg2);
    }

    private void ShowMessageCopyPopup(TextBox anchor)
    {
        try
        {
            if (anchor == null)
            {
                HideMessageCopyPopup();
                return;
            }

            string sel = anchor.SelectedText;
            if (string.IsNullOrEmpty(sel))
            {
                HideMessageCopyPopup();
                return;
            }

            EnsureMessageCopyPopup();
            if (messageCopyPopup == null) return;
            messageCopyAnchor = anchor;

            RefreshMessageCopyPopupTheme();

            messageCopyPopup.PlacementTarget = anchor;

            // Tek seferlik dışı-tık/kaydır/pencere-deaktif kapatma bağlamaları.
            if (!messageCopyDismissWired)
            {
                messageCopyDismissWired = true;

                // Boş alana / pencere içinde başka bir yere tıklandığında kapan,
                // ancak baloncuğun kendi "Kopyala" butonunun ve seçili metnin
                // aynı TextBox'ın tıklamalarını engelleme (seçimi bozma).
                PreviewMouseDown += OnMessageCopyDismissPreviewMouseDown;

                // Fare tekerleğiyle kaydırıldığında kapan.
                PreviewMouseWheel += (_, _) => HideMessageCopyPopup();

                // Pencere arka plana alındığında/değiştirildiğinde kapan.
                Deactivated += (_, _) => HideMessageCopyPopup();
            }

            messageCopyPopup.IsOpen = false;
            messageCopyPopup.IsOpen = true;
            messageCopyPopupOpen = true;
        }
        catch
        {
            HideMessageCopyPopup();
        }
    }

    private CustomPopupPlacement[] PositionCopyPopup(Size popupSize, Size targetSize, Point offset)
    {
        var box = messageCopyAnchor;
        if (box == null || box.SelectionLength == 0) return Array.Empty<CustomPopupPlacement>();
        var first = box.GetRectFromCharacterIndex(box.SelectionStart);
        var last = box.GetRectFromCharacterIndex(box.SelectionStart + box.SelectionLength - 1, true);
        if (first.IsEmpty) first = last;
        if (first.IsEmpty) return Array.Empty<CustomPopupPlacement>();
        if (last.IsEmpty) last = first;
        double center = Math.Abs(first.Top - last.Top) < 1
            ? (first.Left + last.Right) / 2 : targetSize.Width / 2;
        double x = center - popupSize.Width / 2;
        // WPF selects the visible candidate using the target monitor's DPI.
        return new[]
        {
            new CustomPopupPlacement(new Point(x, first.Top - popupSize.Height - 1), PopupPrimaryAxis.Horizontal),
            new CustomPopupPlacement(new Point(x, last.Bottom + 1), PopupPrimaryAxis.Horizontal)
        };
    }

    private void HideMessageCopyPopup()
    {
        if (messageCopyPopup == null || !messageCopyPopupOpen) return;
        messageCopyPopup.IsOpen = false;
        messageCopyPopupOpen = false;
        messageCopyAnchor = null;
    }

    // Baloncuğun dışındaki (sayfa/pencere içindeki boş alan vb.) tıklamalarda
    // baloncuğu kapat. "Kopyala" butonu bir ayrı Popup penceresinde olduğu için
    // bu olayın tetiklenmez; nonetheles, baloncuğun çocuk 요소'u ve seçili metni
    // barındıran anchor TextBox'a tıklama olduğunda kapanmayı iptal ediyoruz.
    private void OnMessageCopyDismissPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (messageCopyPopup == null || !messageCopyPopupOpen)
            return;

        var source = e.OriginalSource as DependencyObject;

        // Anchor TextBox'ın kendisi veya onun içindeki seçime tıklandıysa kapanma (seçimi bozma).
        if (source != null && messageCopyAnchor != null)
        {
            if (source == messageCopyAnchor || IsDescendantOf(source, messageCopyAnchor))
                return;
        }

        // Baloncuğun kendi içeriğine (özellikle "Kopyala" butonuna) tıklandıysa kapanma;
        // butonun kendi Click zaten metni kopyalıp kapatır.
        if (source != null && messageCopyPopup.Child is DependencyObject popupChild)
        {
            if (source == popupChild || IsDescendantOf(source, popupChild))
                return;
        }

        HideMessageCopyPopup();
    }

    private void OnMessageTextSelectionChanged(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not TextBox box || box.Tag as string != "message" || !box.IsKeyboardFocusWithin)
            return;

        if (box.SelectionLength > 0 && Mouse.LeftButton != MouseButtonState.Pressed)
            ShowMessageCopyPopup(box);
        else
            HideMessageCopyPopup();
    }

    private void OnMessageTextGotFocus(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is TextBox box && box.Tag as string == "message" && box.SelectedText.Length > 0)
            ShowMessageCopyPopup(box);
    }

    private void OnMessageTextLostFocus(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is TextBox box && box.Tag as string == "message")
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (messageCopyAnchor == box)
                    HideMessageCopyPopup();
            }), DispatcherPriority.Background);
        }
    }

    // =====================================================================
    //  YARDIMCILAR VE ORTAK AVATAR
    // =====================================================================

    private static Brush BrushFromHex(string hex) => ChatTheme.Make(hex);

    private static Brush Tint(Brush source, double opacity)
    {
        Brush copy = source.CloneCurrentValue();
        copy.Opacity = opacity;
        if (copy.CanFreeze)
            copy.Freeze();
        return copy;
    }

    private ImageBrush? localAvatar;
    private byte[]? avatarThumbnail;
    private string? loadedAvatarPath;

    private void ReadAvatar()
    {
        if (loadedAvatarPath == customAvatarPath) return;
        loadedAvatarPath = customAvatarPath;
        localAvatar = null;
        avatarThumbnail = null;
        if (string.IsNullOrEmpty(customAvatarPath) || ProfilePicture(customAvatarPath) is not { } photo) return;
        localAvatar = new ImageBrush(photo) { Stretch = Stretch.UniformToFill };
        localAvatar.Freeze();
        try
        {
            int side = Math.Min(photo.PixelWidth, photo.PixelHeight);
            var square = new CroppedBitmap(photo, new Int32Rect((photo.PixelWidth-side)/2, (photo.PixelHeight-side)/2, side, side));
            double scale = Math.Min(1, 64d/side);
            var encoder = new JpegBitmapEncoder { QualityLevel = 75 };
            encoder.Frames.Add(BitmapFrame.Create(new TransformedBitmap(square, new ScaleTransform(scale, scale))));
            using var bytes = new MemoryStream();
            encoder.Save(bytes);
            if (bytes.Length > 6144)
            {
                bytes.SetLength(0);
                bytes.Position = 0;
                var smaller = new JpegBitmapEncoder { QualityLevel = 58 };
                smaller.Frames.Add(BitmapFrame.Create(new TransformedBitmap(square, new ScaleTransform(scale * .75, scale * .75))));
                smaller.Save(bytes);
            }
            if (bytes.Length <= 6144) avatarThumbnail = bytes.ToArray();
        }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex.Message); }
    }

    public (Brush Fill, string Label, Brush LabelBrush) ResolveAvatarVisual(
        string displayName, bool isMine, string? specialColorHex = null, string? peerId = null)
    {
        if (isMine)
        {
            ReadAvatar();
            if (localAvatar != null) return (localAvatar, "", ChatTheme.Text);
        }
        else if (peerId != null && peers.TryGetValue(peerId, out var remote))
        {
            if (remote.Photo != null) return (remote.Photo, "", ChatTheme.Text);
            if (remote.Symbol is { Length: >0 and <=8 } && remote.SymbolColor is { Length: 7 } color &&
                color[0] == '#' && color.Skip(1).All(Uri.IsHexDigit))
                return GetAvatarVisual(displayName, true, null, null, remote.Symbol, color);
        }
        return GetAvatarVisual(displayName, isMine, specialColorHex, null, myAvatarEmoji, myAvatarColorHex);
    }

    private static (Brush Fill, string Label, Brush LabelBrush) GetAvatarVisual(string displayName,
        bool isMine, string? specialColorHex, string? customAvatarPath, string myAvatarEmoji, string myAvatarColorHex)
    {
        string fallbackLetter = string.IsNullOrWhiteSpace(displayName)
            ? "?"
            : System.Globalization.StringInfo.GetNextTextElement(displayName.Trim()).ToUpperInvariant();

        if (isMine && !string.IsNullOrWhiteSpace(customAvatarPath) )
        {
            try
            {
                if (ProfilePicture(customAvatarPath) is { } bmp)
                    return (new ImageBrush(bmp) { Stretch = Stretch.UniformToFill }, "", Brushes.White);
            }
            catch { }
        }

        if (isMine && (!string.IsNullOrWhiteSpace(myAvatarEmoji) || !string.IsNullOrWhiteSpace(myAvatarColorHex)))
        {
            Brush bg = !string.IsNullOrWhiteSpace(myAvatarColorHex)
                ? BrushFromHex(myAvatarColorHex)
                : (!string.IsNullOrWhiteSpace(specialColorHex) ? BrushFromHex(specialColorHex) : AppTheme.AccentBrush);
            string text = !string.IsNullOrWhiteSpace(myAvatarEmoji) ? myAvatarEmoji : fallbackLetter;
            return (bg, text, ChatTheme.ContrastForeground(bg));
        }

        Brush defaultBg = !string.IsNullOrWhiteSpace(specialColorHex)
            ? BrushFromHex(specialColorHex)
            : (isMine ? ChatTheme.AccentBrush : ChatTheme.MixBrush(ChatTheme.AccentBrush, ChatTheme.PanelBg, ChatTheme.IsDark ? 0.37 : 0.24));
        return (defaultBg, fallbackLetter, ChatTheme.ContrastForeground(defaultBg));
    }

    private void ApplyAvatarToAllMyMessages()
    {
        foreach (var session in sessions.Values)
            SyncSessionAvatars(session);
    }

    private static string HashPassword(string password)
    {
        if (string.IsNullOrEmpty(password))
            return "";
        byte[] bytes = SHA256.HashData(Encoding.UTF8.GetBytes(password));
        return Convert.ToHexString(bytes);
    }

    internal static string FormatBytes(long bytes)
    {
        string[] sizes = ["B", "KB", "MB", "GB"];
        double len = bytes;
        int order = 0;
        while (len >= 1024 && order < sizes.Length - 1)
        {
            order++;
            len /= 1024;
        }
        return $"{len:0.##} {sizes[order]}";
    }

    // =====================================================================
    //  YÖNETİCİ DURUMU VE YETKİLER
    // =====================================================================

    private bool IsPrivileged => isAdminAuthenticated || ActiveGrantPerms != AdminPerms.None;
    private bool HasProfileAccess => isAdminAuthenticated ||
        (myGrantedPerms.HasFlag(AdminPerms.Profile) && DateTime.UtcNow <= myGrantExpiresUtc);
    private static bool StandardCover(string key) => key is "" or "Gece Yarısı" or "Kızıl Orman" or "Dallar";
    private string VisibleCover(string key) => HasProfileAccess || StandardCover(key) ? key : "";
    private int VisibleFrame(int value) => value is 0 or 1 || HasProfileAccess && value >= 2 && value <= AvatarPresets.Length + 4 ? value : 0;
    private event Action? ProfileAccessChanged;
    private bool lastProfileAccess;

    private AdminPerms ActiveGrantPerms =>
        myGrantedPerms != AdminPerms.None && DateTime.UtcNow <= myGrantExpiresUtc
            ? myGrantedPerms & AdminPerms.Admin
            : AdminPerms.None;

    private bool CanDo(AdminPerms perm)
    {
        if (isAdminAuthenticated)
            return true;
        return (ActiveGrantPerms & perm) == perm;
    }

    private string? MySpecialColorHex
    {
        get
        {
            if (isAdminAuthenticated)
                return adminNameColorHex;
            if (ActiveGrantPerms != AdminPerms.None && !string.IsNullOrWhiteSpace(myGrantedColorHex))
                return myGrantedColorHex;
            return null;
        }
    }

    private string? GetGrantedColorFor(string userId)
    {
        if (!string.IsNullOrWhiteSpace(userId) &&
            grants.TryGetValue(userId, out var grant) &&
            (grant.Perms & AdminPerms.Admin) != AdminPerms.None &&
            DateTime.UtcNow <= grant.ExpiresUtc)
        {
            return string.IsNullOrWhiteSpace(grant.ColorHex) ? "#FFD54F" : grant.ColorHex;
        }
        return null;
    }

    private bool HasGrantFor(string userId) => GetGrantedColorFor(userId) != null;

    private (string Text, Brush Fore, Brush Back)? GetBadge(string userId, bool isAdmin, string? colorHex)
    {
        if (isAdmin)
            return ("YÖNETİCİ", ChatTheme.GoldTextBrush, ChatTheme.IsDark ? ChatTheme.Make("#3A2F12") : ChatTheme.Make("#FFF3CD"));

        string? grantColor = GetGrantedColorFor(userId);
        if (grantColor != null)
        {
            var backdrop = ChatTheme.MixBrush(ChatTheme.CardBg, BrushFromHex(grantColor), 0.12);
            return ("YETKİLİ", ChatTheme.ReadableText(BrushFromHex(grantColor), backdrop), backdrop);
        }

        return null;
    }

    private Brush GetUserDisplayBrush(string userId, bool isMine, bool isSystem, string? packetColorHex = null)
    {
        if (isSystem)
            return ChatTheme.TextMuted;

        if (isMine && isAdminAuthenticated)
            return ChatTheme.ReadableText(BrushFromHex(adminNameColorHex), ChatTheme.CardBg);

        if (string.IsNullOrWhiteSpace(packetColorHex) && peers.TryGetValue(userId, out var sender) && sender.IsAdmin)
            packetColorHex = sender.AdminColorHex;
        packetColorHex ??= GetGrantedColorFor(userId);
        if (!string.IsNullOrWhiteSpace(packetColorHex))
        {
            try { return ChatTheme.ReadableText(BrushFromHex(packetColorHex), ChatTheme.CardBg); }
            catch { }
        }

        return GetRegularChatNameBrush(userId, isMine);
    }

    private static Brush GetRegularChatNameBrush(string userId, bool isMine)
    {
        Brush preferred = ChatTheme.AccentTextBrush;
        if (!isMine && !string.IsNullOrWhiteSpace(userId))
        {
            // A peer's identity keeps its hue when switching themes. ReadableText
            // adjusts luminance for the current message surface.
            try { preferred = AvatarKit.ColorFor(userId.ToUpperInvariant()); }
            catch (OverflowException) { }
        }
        return ChatTheme.ReadableText(preferred, ChatTheme.CardBg);
    }

    private string FormatDisplayName(string rawName, bool isAdmin)
    {
        if (isAdmin && !rawName.Contains("[Yönetici]", StringComparison.OrdinalIgnoreCase))
            return $"{rawName} [Yönetici]";
        return rawName;
    }

    private string MyDisplayName => FormatDisplayName(username, isAdminAuthenticated);

    // =====================================================================
    //  SOL PANEL
    // =====================================================================

    private void InjectLeftPanelControls()
    {
        foreach (var b in new[] { ChangeNameBtn, AdminBtn, SoundBtn, CreateRoomButton })
        {
            b.Style = ControlStyles.RoundedButtonStyle();
            b.Cursor = Cursors.Hand;
        }

        profileCardBorder = UserBar;
        adminButton = AdminBtn;

        BuildAccentBar(LeftTopStack);
        BackToRoomsButton.Style = ControlStyles.RoundedButtonStyle(8);
        HookProfileAvatarClick();

        if (LeftTopStack != null && topThemeBar != null)
        {
            var kanallarHeader = LeftTopStack.Children
                .OfType<Grid>()
                .FirstOrDefault(d => d.Children.OfType<TextBlock>()
                    .Any(t => t.Text == "ODALAR"));

            if (kanallarHeader != null)
            {
                LeftTopStack.Children.Remove(kanallarHeader);

                int insertIdx = LeftTopStack.Children.IndexOf(topThemeBar) + 1;
                LeftTopStack.Children.Insert(
                    Math.Clamp(insertIdx, 0, LeftTopStack.Children.Count),
                    kanallarHeader);
            }

            if (GeneralChatCard != null && LeftTopStack.Children.Contains(GeneralChatCard))
            {
                LeftTopStack.Children.Remove(GeneralChatCard);

                int cardIdx = kanallarHeader != null
                    ? LeftTopStack.Children.IndexOf(kanallarHeader) + 1
                    : LeftTopStack.Children.IndexOf(topThemeBar) + 1;

                LeftTopStack.Children.Insert(
                    Math.Clamp(cardIdx, 0, LeftTopStack.Children.Count),
                    GeneralChatCard);
            }
        }

        RoomsHost.Visibility = Visibility.Collapsed;

        UsersList.PreviewMouseRightButtonDown -= UsersList_PreviewMouseRightButtonDown;
        UsersList.PreviewMouseRightButtonDown += UsersList_PreviewMouseRightButtonDown;
        UsersList.ContextMenu = CreateUsersContextMenu();
        UsersList.PreviewKeyDown += (_, e) =>
        {
            if (e.Key is Key.Enter or Key.Space && !e.IsRepeat && UsersList.SelectedItem is PeerListItem peer)
            {
                e.Handled = true;
                OpenPeerChat(peer);
            }
        };
        if (GeneralChatCard is not null)
        {
            GeneralChatCard.MouseEnter += (_, _) =>
            {
                if (!IsGeneralChannelActive())
                    GeneralChatCard.Background = (Brush)Resources["LeftItemHoverBrush"];
            };
            GeneralChatCard.MouseLeave += (_, _) => UpdateActiveChannelHighlight();
        }
        ChatTabs.SelectionChanged += ChatTabs_SelectionChanged;
        PreviewKeyDown += (_, e) =>
        {
            if (SettingsLayer.IsVisible)
            {
                if (e.Key == Key.Escape) { e.Handled = true; ClosePreferences(); }
                return;
            }
            if (e.Key == Key.OemComma && Keyboard.Modifiers == ModifierKeys.Control)
            {
                e.Handled = true;
                OpenConversationPreferences(ChatPreferencesButton, e);
                return;
            }
            if (e.Key == Key.F11 && Keyboard.Modifiers == ModifierKeys.None &&
                sessions.Values.FirstOrDefault(s => s.Tab == ChatTabs.SelectedItem) is { ScreenSharePanel.IsVisible: true, ScreenShareFullscreenBtn: { } full })
            {
                e.Handled = true;
                if (!e.IsRepeat) full.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                return;
            }
            if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control &&
                sessions.Values.FirstOrDefault(s => s.Tab == ChatTabs.SelectedItem)?.OpenSearch is { } search)
            {
                e.Handled = true;
                search();
            }
        };

        ApplyLeftPanelTheme();
    }

    private void UsersList_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        rightClickedUser = null;

        if (e.OriginalSource is DependencyObject dep)
        {
            var item = ItemsControl.ContainerFromElement(UsersList, dep) as ListBoxItem;
            if (item?.Content is PeerListItem peer)
            {
                rightClickedUser = peer;
                UsersList.SelectedItem = peer;
                item.Focus();
            }
        }
    }

    private void HookProfileAvatarClick()
    {
        if (UserBar != null)
        {
            UserBar.Cursor = Cursors.Hand;
            UserBar.ToolTip = "Avatar seçmek için profile tıkla";
            UserBar.MouseLeftButtonUp -= UserBar_MouseLeftButtonUp;
            UserBar.MouseLeftButtonUp += UserBar_MouseLeftButtonUp;
        }
    }

    private void UserBar_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject dep)
        {
            if (FindAncestor<Button>(dep) != null)
                return;


        }

        ToggleInlineAvatarPanel();
    }

    private static bool IsDescendantOf(DependencyObject node, DependencyObject ancestor)
    {
        while (node != null)
        {
            if (ReferenceEquals(node, ancestor))
                return true;
            node = VisualTreeHelper.GetParent(node);
        }
        return false;
    }

    private void EnsureInlineAvatarPanel()
    {
        if (inlineAvatarPanel != null || ProfileCardHost?.Parent is not Panel parentPanel)
            return;

        int userBarIndex = parentPanel.Children.IndexOf(ProfileCardHost);
        if (userBarIndex < 0)
            return;

        profileStackContainer = new StackPanel { Orientation = Orientation.Vertical };
        DockPanel.SetDock(profileStackContainer, Dock.Bottom);

        inlineAvatarPanel = new Border
        {
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10),
            Margin = new Thickness(0, 0, 0, 6),
            Background = ChatTheme.CardBg,
            BorderBrush = ChatTheme.BorderStrong,
            Visibility = Visibility.Collapsed
        };

        parentPanel.Children.Remove(ProfileCardHost);
        profileStackContainer.Children.Add(inlineAvatarPanel);
        profileStackContainer.Children.Add(ProfileCardHost);
        parentPanel.Children.Insert(userBarIndex, profileStackContainer);
    }

    private void RebuildInlineAvatarContent()
    {
        EnsureAvatarPopup();
        if (avatarPopupCard == null || avatarPopup == null) return;

        avatarPopupCard.SetResourceReference(Border.BackgroundProperty, "ProfilePopupSurface");
        avatarPopupCard.SetResourceReference(Border.BorderBrushProperty, "SurfaceBorderBrush");
        avatarPopupCard.Child = BuildAvatarEditor(avatarPopup);
    }

    private async Task SaveProfileAsync(string? path, string emoji, string hex, string? selected)
    {
        if (isAdminAuthenticated && selected != null) adminNameColorHex = selected;
        customAvatarPath = path;
        loadedAvatarPath = null;
        localAvatar = null;
        avatarThumbnail = null;
        myAvatarEmoji = emoji;
        myAvatarColorHex = hex;
        AppSettings.Current.AvatarPath = path ?? "";
        AppSettings.Current.AvatarEmoji = emoji;
        AppSettings.Current.AvatarColor = hex;
        AppSettings.Save();
        RefreshProfileCard();
        RefreshAllRoomMemberLists();
        ApplyAvatarToAllMyMessages();
        RefreshUsers();
        await AnnouncePresenceAsync();
    }

    private static SolidColorBrush CardAccent(string cover, bool tinted)
    {
        int index = Array.FindIndex(CoverChoices, c => c.Title == cover);
        if (index < 0 || tinted) return (SolidColorBrush)ChatTheme.AccentBrush;
        var art = AvatarPresets[index];
        var light = ChatTheme.Make(art.Light);
        return ChatTheme.IsDark ? light : ChatTheme.MixBrush(ChatTheme.Make(art.Sky), light, .28);
    }

    private static Brush AdminCardBorder(SolidColorBrush accent, Brush surface)
    {
        var edge = ChatTheme.MixBrush(surface, accent, .44).Color;
        var gleam = ChatTheme.MixBrush(accent, ChatTheme.Text, .42).Color;
        var line = ChatTheme.MixBrush(surface, accent, .78).Color;
        return new LinearGradientBrush(new GradientStopCollection
        {
            new GradientStop(gleam, 0), new GradientStop(line, .11),
            new GradientStop(edge, .34), new GradientStop(line, .64),
            new GradientStop(gleam, .83), new GradientStop(edge, 1)
        }, 32);
    }

    private static Brush ProfileSurface(int style, Brush? adminAccent)
    {
        var accent = adminAccent ?? ChatTheme.Accent;
        Brush basis = adminAccent != null ? ChatTheme.MixBrush(ChatTheme.CardBg, accent, .10) : ChatTheme.CardBg;
        if (style == 1) return ChatTheme.MixBrush(ChatTheme.PanelBg, basis, .32);
        if (style != 2) return basis;
        return new LinearGradientBrush(ChatTheme.MixBrush(basis, accent, .23).Color,
            ChatTheme.MixBrush(basis, accent, .03).Color, 22);
    }

    private const int MatchCoverFrame = 4;
    private int CurrentAvatarFrame()
    {
        var settings = AppSettings.Current;
        return ResolveFrame(VisibleFrame(settings.AvatarFrame), VisibleCover(settings.ProfileCover), settings.TintCover);
    }

    private static int ResolveFrame(int frame, string cover, bool tinted)
    {
        if (frame != MatchCoverFrame) return frame;
        int match = Array.FindIndex(CoverChoices, item => item.Title == cover);
        return match < 0 || tinted ? 1 : match + 5;
    }

    private static Brush ProfileRing(int frame, string cover = "", bool tinted = false)
    {
        frame = ResolveFrame(frame, cover, tinted);
        if (frame < 5 || frame >= AvatarPresets.Length + 5)
            return frame switch
            {
                1 => ChatTheme.Accent,
                2 => new LinearGradientBrush(ChatTheme.MixBrush(ChatTheme.Accent, ChatTheme.Text, .15).Color,
                    ChatTheme.MixBrush(ChatTheme.Green, ChatTheme.Accent, .12).Color, 55),
                3 => new LinearGradientBrush(ChatTheme.MixBrush(ChatTheme.Gold, ChatTheme.White, .45).Color,
                    ChatTheme.MixBrush(ChatTheme.Gold, ChatTheme.PanelBg, .27).Color, 65),
                _ => Brushes.Transparent
            };
        var art = AvatarPresets[frame-5];
        var light = ChatTheme.Make(art.Light);
        var shine = ChatTheme.MixBrush(light,ChatTheme.White,.74).Color;
        var deep = ChatTheme.MixBrush(ChatTheme.Make(art.Sky),light,.30).Color;
        return new LinearGradientBrush(new GradientStopCollection {
            new GradientStop(deep,0), new GradientStop(light.Color,.13), new GradientStop(shine,.23),
            new GradientStop(light.Color,.28), new GradientStop(deep,.48), new GradientStop(light.Color,.7),
            new GradientStop(shine,.82), new GradientStop(light.Color,.86), new GradientStop(deep,1)
        }, 40);
    }

    private static readonly (string Title, string File, string? Palette)[] CoverChoices =
    [
        ("Gece Yarısı", "moonlit-sky-6.gif", null),
        ("Kızıl Orman", "crimson-woods-2.webp", null),
        ("Dallar", "bare-tree.gif", null),
        ("Ay Çiçekleri", "moon-blossoms.webp", null),
        ("Gölgeler", "wing-shadow.webp", null),
        ("Yolculuk", "horseback-duo.webp", null),
        ("Buz Gecesi", "moonlit-sky-6.gif", "buz-mavisi"),
        ("Gün Batımı", "crimson-woods-2.webp", "kehribar-gunes")
    ];

    private static readonly SemaphoreSlim coverDecodeGate = new(1);
    private readonly Dictionary<string, WeakReference<(BitmapSource Image, int Delay)[]>> coverCache = new();
    private readonly Dictionary<Border, (int Index, long Next, (BitmapSource Image, int Delay)[] Frames)> playingCovers = new();
    private readonly DispatcherTimer coverClock = new(DispatcherPriority.Background);
    private (string Key, bool Animate, bool Tint, double Position, Brush Accent)? currentCardCover;

    private static (BitmapSource Image, int Delay)[] DecodeCover(string source, bool firstOnly, Color? tone)
    {
        var builtIn = CoverChoices.Any(c => c.File == source);
        if (!builtIn && (!System.IO.Path.IsPathFullyQualified(source) || source.StartsWith(@"\\") ||
            new FileInfo(source).Length > 16 * 1024 * 1024)) throw new InvalidDataException();
        using Stream stream = builtIn
            ? typeof(MainWindow).Assembly.GetManifestResourceStream("Covers." + source) ?? throw new FileNotFoundException()
            : File.OpenRead(source);
        var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnDemand);
        var frames = decoder.Frames;
        var first = frames[0];
        int width = first.PixelWidth, height = first.PixelHeight;
        bool gif = decoder is GifBitmapDecoder;
        if (gif && decoder.Metadata is BitmapMetadata meta)
        {
            width = Convert.ToInt32(meta.GetQuery("/logscrdesc/Width") ?? width);
            height = Convert.ToInt32(meta.GetQuery("/logscrdesc/Height") ?? height);
        }
        long area = (long)width * height;
        if (area < 1 || area > 16000000 || frames.Count > 300 || area * frames.Count > 20000000)
            throw new InvalidDataException();
        var result = new (BitmapSource, int)[firstOnly ? 1 : frames.Count];
        byte[]? canvas = gif ? new byte[area * 4] : null;
        for (int i = 0; i < result.Length; i++)
        {
            var frame = frames[i];
            int w = frame.PixelWidth, h = frame.PixelHeight;
            if (w > width || h > height) throw new InvalidDataException();
            var pixels = new byte[w * h * 4];
            new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0).CopyPixels(pixels, w * 4, 0);
            int delay = 100;
            if (gif && frame.Metadata is BitmapMetadata info && canvas != null)
            {
                int x = Convert.ToInt32(info.GetQuery("/imgdesc/Left"));
                int y = Convert.ToInt32(info.GetQuery("/imgdesc/Top"));
                if (x < 0 || y < 0 || x + w > width || y + h > height) throw new InvalidDataException();
                int disposal = Convert.ToInt32(info.GetQuery("/grctlext/Disposal"));
                delay = Convert.ToInt32(info.GetQuery("/grctlext/Delay")) * 10;
                var prior = disposal == 3 ? (byte[])canvas.Clone() : null;
                for (int row = 0; row < h; row++)
                {
                    int offset = ((y + row) * width + x) * 4;
                    for (int col = 0; col < w * 4; col += 4)
                    {
                        int p = row * w * 4 + col;
                        if (pixels[p+3] != 0) Buffer.BlockCopy(pixels, p, canvas, offset + col, 4);
                    }
                }
                pixels = (byte[])canvas.Clone();
                if (disposal == 2)
                    for (int row = 0; row < h; row++) Array.Clear(canvas, ((y + row) * width + x)*4, w*4);
                else if (prior != null) canvas = prior;
            }
            else
            {
                if (width != w || height != h) throw new InvalidDataException();
                if (frames.Count > 1 && frame.Metadata is BitmapMetadata webp)
                    delay = Convert.ToInt32(webp.GetQuery("/ANMF/FrameDuration") ?? 100);
            }
            if (tone is Color tint)
            {
                for (int p=0; p<pixels.Length; p+=4)
                {
                    int l = (pixels[p]*29 + pixels[p+1]*150 + pixels[p+2]*77) >> 8;
                    l = (l + Math.Max(pixels[p], Math.Max(pixels[p+1],pixels[p+2]))) / 2;
                    int mix = Math.Min(l, 255-l);
                    pixels[p] = (byte)(l + (tint.B-128)*mix/128);
                    pixels[p+1] = (byte)(l + (tint.G-128)*mix/128);
                    pixels[p+2] = (byte)(l + (tint.R-128)*mix/128);
                }
            }
            BitmapSource image = BitmapSource.Create(width,height,96,96,PixelFormats.Bgra32,null,pixels,width*4);
            if (width > 960 || height > 640)
            {
                double scale = Math.Min(960d/width,640d/height);
                image = new TransformedBitmap(image,new ScaleTransform(scale,scale));
                image = new WriteableBitmap(image);
            }
            image.Freeze();
            result[i] = (image, Math.Clamp(delay == 0 ? 100 : delay, 30, 5000));
        }
        return SmoothCoverLoop(result);
    }

    // Blend moving sequences once, off the UI thread. Both sides advance during
    // the overlap, so the loop never holds a still frame or reverses direction.
    private static (BitmapSource Image, int Delay)[] SmoothCoverLoop((BitmapSource Image, int Delay)[] frames)
    {
        if (frames.Length < 6) return frames;
        int n = frames.Length;
        int delay = frames[0].Delay;
        if (delay > 200 || frames.Any(f => Math.Abs(f.Delay - delay) > delay / 2)) return frames;

        int w = frames[0].Image.PixelWidth, h = frames[0].Image.PixelHeight;
        int stride = w * 4;
        var a = new byte[stride * h];
        var b = new byte[a.Length];
        double Difference(int left, int right)
        {
            frames[left].Image.CopyPixels(a, stride, 0);
            frames[right].Image.CopyPixels(b, stride, 0);
            long total = 0;
            for (int p = 0; p < a.Length; p += 68)
                for (int channel = 0; channel < 4; channel++)
                    total += Math.Abs(a[p + channel] - b[p + channel]);
            return total;
        }

        double seam = Difference(n-1, 0);
        // A single fast movement should not hide a jump at the loop boundary.
        double[] samples = [Difference(1,2), Difference(n/4,n/4+1), Difference(n/2-1,n/2),
            Difference(n*3/4-1,n*3/4), Difference(n-2,n-1)];
        Array.Sort(samples);
        double step = Math.Max(1, samples[2]);
        if (seam == 0) return frames[..^1];
        if (seam <= step * 1.2) return frames;
        // Some GIFs start with a single, unusually dark poster frame.
        int start = Difference(0,1) > step * 2.4 && Difference(n-1,1) < seam ? 1 : 0;
        int count = Math.Clamp((int)Math.Ceiling(seam / step), 2,
            Math.Min((n - start) / 3 + 1, Math.Clamp(650 / delay, 2, 10)));
        int last = n - count;
        var loop = frames[(start + count)..];
        for (int j = 0; j < count; j++)
        {
            var tail = frames[last + j];
            var head = frames[start + j];
            tail.Image.CopyPixels(a, stride, 0);
            head.Image.CopyPixels(b, stride, 0);
            double t = (j + 1d) / (count + 1);
            int weight = (int)Math.Round(256 * t * t * (3 - 2 * t));
            for (int p = 0; p < a.Length; p++)
                a[p] = (byte)((a[p] * (256 - weight) + b[p] * weight + 128) >> 8);
            var image = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, a, stride);
            image.Freeze();
            loop[loop.Length - count + j] = (image, (tail.Delay + head.Delay) / 2);
        }
        return loop;
    }

    // Each tab owns a non-interactive surface in the message row. Only the visible
    // surface receives drawings, in local device-independent coordinates.
    private Border? ambientHost;
    private string ambientScene = "";
    private long ambientLast;
    private double ambientTime;
    private readonly DrawingGroup ambientDrawing = new();
    private readonly DrawingBrush ambientPaint = new()
    {
        ViewboxUnits = BrushMappingMode.Absolute, Stretch = Stretch.Fill
    };
    private SolidColorBrush ambientHighlight = Brushes.Transparent;
    private Brush ambientGlow = Brushes.Transparent, ambientSpark = Brushes.Transparent;
    private (Color Color, bool Dark)? ambientLightKey;

    private void AttachAmbience(Grid grid)
    {
        var layer = new Border { IsHitTestVisible = false, ClipToBounds = true };
        Grid.SetRow(layer, 1);
        grid.Children.Add(layer);
        layer.IsVisibleChanged += (_,_) =>
        {
            if (layer.IsVisible)
            {
                ambientHost = layer;
                RefreshAmbience();
            }
            else if (ambientHost == layer)
            {
                layer.Background = null;
                ambientHost = null;
                SyncCoverClock();
            }
        };
        layer.SizeChanged += (_,_) => { if (layer == ambientHost) DrawAmbience(); };
    }

    private void ClearAmbience()
    {
        ambientScene = "";
        ambientTime = 0;
        ambientLast = 0;
        if (ambientHost != null) ambientHost.Background = null;
        SyncCoverClock();
    }

    private void RefreshAmbience()
    {
        var st = AppSettings.Current;
        if (!st.BannerAmbience || currentCardCover is not { } cover || cover.Key.Length == 0)
        {
            ClearAmbience();
            return;
        }
        if (ambientScene != cover.Key) ambientTime = 0;
        ambientScene = cover.Key;
        var tone = CardAccent(cover.Key, st.TintCover);
        ambientHighlight = ChatTheme.MixBrush(tone, ChatTheme.Text, .34);
        var color = tone.Color;
        var clear = Color.FromArgb(0,color.R,color.G,color.B);
        if (ambientLightKey != (color,ChatTheme.IsDark))
        {
            ambientGlow = ChatTheme.SmoothLight(color,ChatTheme.IsDark ? .104 : .054,.5,1.02,.5,.98);
            ambientLightKey = (color,ChatTheme.IsDark);
        }
        ambientSpark = new RadialGradientBrush(Color.FromArgb(128,color.R,color.G,color.B),clear);
        ambientPaint.Drawing = ambientDrawing;
        if (ambientHost != null) ambientHost.Background = ambientPaint;
        DrawAmbience();
        SyncCoverClock();
    }

    private bool AnimateAmbience => ambientScene.Length != 0 && ambientHost is { IsVisible: true }
        && AppSettings.Current.AnimateCover && AppSettings.Current.BannerAmbience;

    private void AdvanceAmbience(long now)
    {
        if (!AnimateAmbience || now - ambientLast < 62) return;
        if (ambientLast != 0) ambientTime += Math.Min(80, now - ambientLast) / 1000d;
        ambientLast = now;
        DrawAmbience();
    }

    private void DrawAmbience()
    {
        if (ambientScene.Length == 0 || ambientHost is not { ActualWidth: > 1, ActualHeight: > 1 } host) return;
        double w = host.ActualWidth, h = host.ActualHeight, t = ambientTime;
        bool calm = ambientScene is "Gölgeler" or "Yolculuk";
        if (calm) t *= .55;
        var bounds = new Rect(0,0,w,h);
        if (ambientPaint.Viewbox != bounds) ambientPaint.Viewbox = bounds;
        using var dc = ambientDrawing.Open();
        double depth = Math.Min(350, h*.67);
        // Keep one dithered light field. Stacking a low-opacity mask over it
        // quantized the lower gradient again, especially on monochrome themes.
        double glowPhase = ambientTime * (calm ? .32 : .39);
        double center = w * (.69 + .135 * Math.Sin(glowPhase));
        double width = w * (1.36 + .075 * Math.Cos(glowPhase * .8));
        double height = depth * (.93 + .07 * Math.Sin(glowPhase * 1.4));
        dc.PushClip(new RectangleGeometry(bounds));
        dc.DrawRectangle(ambientGlow, null, new Rect(center-width/2, h-height, width, height));
        bool falling = ambientScene is "Kızıl Orman" or "Dallar" or "Ay Çiçekleri" or "Buz Gecesi";
        int count = Math.Clamp((int)(w*h/(falling ? 29000 : 57000)),6,falling ? 24 : 13);
        static double Fraction(double v) => v - Math.Floor(v);
        for (int i=0;i<count;i++)
        {
            double seed = Fraction(i*.618034+.17);
            double phase = i*2.4 + t*(.48+.35*seed);
            double x, y, fade;
            if (falling)
            {
                double progress = Fraction(i*.38197 + .13 + t*(9+seed*14)/h);
                x = w*Fraction(.09+i*.56984) + 18*Math.Sin(phase*.67);
                y = progress*h;
                fade = Math.Min(1,Math.Min(progress,1-progress)*9);
            }
            else
            {
                // Keep the twinkle slow, but let each mote travel independently.
                // Fade to zero before wrapping to the opposite edge.
                double speed = (calm ? 9 : 11) + 8*seed;
                double drift = Fraction(.09+i*.56984 + ambientTime*speed/w);
                double sway = ambientTime*(.34+.17*seed) + i*2.17;
                x = w*drift;
                y = h - depth*(.12+.54*Fraction(i*.75488+.09)
                    + .061*Math.Sin(sway) + .028*Math.Cos(sway*.61+i));
                double edge = Math.Min(1,Math.Min(drift,1-drift)*14);
                fade = edge*edge*(3-2*edge);
            }
            double pulse = .5+.5*Math.Cos(phase);
            double radius = .65 + seed*.7 + pulse*.26;
            var point = new Point(x,y);
            dc.PushOpacity((ChatTheme.IsDark ? .48 : .31)*fade*(.18+.82*pulse*pulse));
            dc.DrawEllipse(ambientSpark,null,point,radius*4,radius*4);
            dc.DrawEllipse(ambientHighlight,null,point,radius,radius);
            dc.Pop();
        }
        dc.Pop();
    }

    private void SyncCoverClock()
    {
        // Windows window-transition effects are independent of media playback.
        bool run = (playingCovers.Count > 0 || AnimateAmbience) && IsVisible && WindowState != WindowState.Minimized &&
            !AppSettings.Current.ReduceMotion;
        if (!run) { ambientLast = 0; coverClock.Stop(); return; }
        if (coverClock.IsEnabled) return;
        coverClock.Tick -= AdvanceCovers;
        coverClock.Tick += AdvanceCovers;
        coverClock.Interval = TimeSpan.FromMilliseconds(20);
        coverClock.Start();
    }

    private void AdvanceCovers(object? sender, EventArgs e)
    {
        long now = Environment.TickCount64;
        AdvanceAmbience(now);
        foreach (var (host, state) in playingCovers.ToArray())
        {
            if (!host.IsVisible || now < state.Next || host.Background is not ImageBrush paint) continue;
            int i = (state.Index + 1) % state.Frames.Length;
            paint.ImageSource = state.Frames[i].Image;
            int delay = state.Frames[i].Delay;
            playingCovers[host] = (i, Math.Max(state.Next + delay, now + delay / 2), state.Frames);
        }
    }

    private static void PositionCover(Border host, double position)
    {
        if (host.Background is not ImageBrush { ImageSource: BitmapSource src } paint ||
            host.ActualWidth <= 0 || host.ActualHeight <= 0) return;
        double ratio = host.ActualWidth * src.PixelHeight / (host.ActualHeight * src.PixelWidth);
        double h = Math.Min(1, 1/ratio), w = Math.Min(1, ratio);
        paint.Viewbox = new Rect((1-w)/2, (1-h)*Math.Clamp(position,0,1),w,h);
    }

    private void ReleaseCover(object sender, RoutedEventArgs args)
    {
        var host = (Border)sender;
        if (host == CardCover) { currentCardCover = null; ClearAmbience(); }
        host.Tag = null;
        host.Background = null;
        playingCovers.Remove(host);
        SyncCoverClock();
    }

    private async void DisplayCover(Border host, string key, bool animated, bool tinted, Func<double> position,
        Action<bool>? ready = null)
    {
        host.Unloaded -= ReleaseCover;
        host.Unloaded += ReleaseCover;
        playingCovers.Remove(host);
        SyncCoverClock();
        object token = new();
        host.Tag = token;
        if (string.IsNullOrEmpty(key)) { host.Background = null; return; }
        var preset = CoverChoices.FirstOrDefault(c => c.Title == key);
        string source = preset.File ?? key;
        Color? tint = tinted ? ((SolidColorBrush)ChatTheme.Accent).Color :
            ThemeLibrary.Presets.FirstOrDefault(p => p.Id == preset.Palette) is { } palette
                ? ChatTheme.Make(palette.AccentHex).Color : null;
        string cacheKey = $"{source}|{animated}|{tint}";
        try
        {
            (BitmapSource Image, int Delay)[]? frames = null;
            await coverDecodeGate.WaitAsync();
            try
            {
                if (host.Tag != token) return;
                if (preset.File != null && coverCache.TryGetValue(cacheKey,out var cached)) cached.TryGetTarget(out frames);
                if (frames == null)
                {
                    frames = await Task.Run(() => DecodeCover(source, !animated, tint));
                    if (preset.File != null) coverCache[cacheKey] = new(frames);
                }
            }
            finally { coverDecodeGate.Release(); }
            if (host.Tag != token) return;
            RenderOptions.SetBitmapScalingMode(host, BitmapScalingMode.HighQuality);
            host.Background = new ImageBrush(frames[0].Image) { Stretch = Stretch.Fill, ViewboxUnits = BrushMappingMode.RelativeToBoundingBox };
            PositionCover(host, position());
            if (frames.Length > 1)
            {
                playingCovers[host] = (0, Environment.TickCount64 + frames[0].Delay, frames);
                SyncCoverClock();
            }
            ready?.Invoke(true);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex.Message);
            if (host.Tag != token) return;
            host.Background = null;
            ready?.Invoke(false);
        }
    }

    private void RefreshCardCover()
    {
        var st = AppSettings.Current;
        var visible = VisibleCover(st.ProfileCover ?? "");
        var options = (visible, st.AnimateCover, st.TintCover, st.CoverPosition, st.TintCover ? ChatTheme.Accent : Brushes.Transparent);
        if (!IsLoaded) return;
        if (currentCardCover == options)
        {
            RefreshAmbience();
            return;
        }
        ClearAmbience();
        CardCover.Background = null;
        currentCardCover = options;
        if (string.IsNullOrEmpty(visible)) CardCover.Visibility = Visibility.Collapsed;
        DisplayCover(CardCover, visible, st.AnimateCover, st.TintCover, () => st.CoverPosition,
            ok =>
            {
                CardCover.Visibility = ok ? Visibility.Visible : Visibility.Collapsed;
                if (ok) RefreshAmbience(); else ClearAmbience();
            });
    }

    private FrameworkElement BuildAvatarEditor(Popup? popup, Action<string>? feedback = null)
    {
        bool inline = popup == null, admin = isAdminAuthenticated;
        var st = AppSettings.Current;
        string name = username, emoji = myAvatarEmoji, hex = myAvatarColorHex;
        string? special = MySpecialColorHex, path = string.IsNullOrWhiteSpace(customAvatarPath) ? null : customAvatarPath;
        int frame = VisibleFrame(st.AvatarFrame), card = st.ProfileCardStyle;
        var original = (path, emoji, hex, special, name, frame, card);
        var coverKey = VisibleCover(st.ProfileCover ?? "");
        bool motion = st.AnimateCover, tintCover = st.TintCover, pending = false;
        string lastValidCover = coverKey;
        double crop = st.CoverPosition;
        var originalCover = (coverKey, motion, tintCover, crop);
        var body = new StackPanel();
        if (!inline) KeyboardNavigation.SetTabNavigation(body, KeyboardNavigationMode.Cycle);
        body.PreviewKeyDown += (_, e) =>
        {
            if (popup == null || e.Key != Key.Escape) return;
            e.Handled = true;
            popup.IsOpen = false;
        };

        TextBlock Label(string text, double size, bool muted = false) => new()
        {
            Text = text, FontSize = size, Foreground = muted ? ChatTheme.TextMuted : ChatTheme.Text,
            FontWeight = muted ? FontWeights.Normal : FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center
        };
        Button ActionButton(string text) => new()
        {
            Content = text, Height = 34, Cursor = Cursors.Hand, FontWeight = FontWeights.SemiBold,
            Background = ChatTheme.CardBg, Foreground = ChatTheme.Text, BorderBrush = ChatTheme.BorderStrong,
            BorderThickness = new Thickness(1), Style = ControlStyles.RoundedButtonStyle(9)
        };

        var header = new DockPanel();
        var close = ActionButton("Kapat");
        close.Content = RoomIcon("M5,5 L19,19 M19,5 L5,19", 12, "LeftTextBrush");
        close.ToolTip = "Kapat (Esc)";
        System.Windows.Automation.AutomationProperties.SetName(close, "Kapat");
        close.Width = close.Height = 28;
        close.Padding = new Thickness(0);
        close.BorderThickness = new Thickness(0);
        close.Click += (_, _) => { if (popup != null) popup.IsOpen = false; };
        DockPanel.SetDock(close, Dock.Right);
        header.Children.Add(close);
        header.Children.Add(Label(admin ? "Yönetici profili" : "Profil fotoğrafı", 16));
        if (!inline) body.Children.Add(header);

        var profile = new DockPanel();
        var glyph = new TextBlock { FontSize = 25, FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var portrait = new Border { Width = 60, Height = 60, CornerRadius = new CornerRadius(30),
            Child = glyph, Margin = new Thickness(0, 0, 14, 0) };
        portrait.Margin = new Thickness(0);
        var halo = new Border { Child = portrait, CornerRadius = new CornerRadius(37), Margin = new Thickness(0,0,15,0),
            Padding = new Thickness(2), BorderThickness = new Thickness(3), VerticalAlignment = VerticalAlignment.Center };
        profile.Children.Add(halo);
        var identity = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var previewName = Label(name, 16);
        previewName.ToolTip = name;
        identity.Children.Add(previewName);
        var state = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
        state.Children.Add(new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4),
            Background = networkReady ? ChatTheme.PositiveBrush : ChatTheme.TextMuted, Margin = new Thickness(0, 0, 6, 0) });
        var status = UserStatusText.Text;
        var detail = Label(status, 12, true);
        detail.ToolTip = status;
        detail.TextWrapping = TextWrapping.Wrap;
        detail.MaxHeight = 48;
        state.Children.Add(detail);
        identity.Children.Add(state);
        profile.Children.Add(identity);
        var banner = new Border { Child = profile, CornerRadius = new CornerRadius(14),
            BorderThickness = new Thickness(1), BorderBrush = ChatTheme.BorderStrong,
            Padding = new Thickness(14,10,14,10), Margin = new Thickness(0, inline ? 0 : 12, 0, 14) };
        body.Children.Add(banner);
        var editName = new TextBox { Text = name, MaxLength = Math.Max(32, name.Length) };
        if (inline)
        {
            var line = new DockPanel { Margin = new Thickness(0,0,0,14) };
            var caption = Label("Görünen ad", 13);
            caption.Width = 123;
            line.Children.Add(caption);
            System.Windows.Automation.AutomationProperties.SetName(editName, "Görünen ad");
            line.Children.Add(MakeInputBox(editName, 36, 14));
            body.Children.Add(line);
        }

        body.Children.Add(Label("Hazır avatarlar", 13));
        var choices = new UniformGrid { Rows = 1, Columns = AvatarPresets.Length, Margin = new Thickness(0, 8, 0, 14) };
        body.Children.Add(choices);
        var photo = ActionButton("Fotoğraf seç");
        photo.Content = BuildRoomActionContent("Fotoğraf seç", "M3,4 H21 V20 H3 Z M3,16 L9,10 L14,15 L17,12 L21,16", "LeftTextBrush");
        photo.ToolTip = "PNG, JPG veya WebP · Kare görsel önerilir";
        if (!inline) body.Children.Add(photo);
        var error = Label("Görsel açılamadı. Başka bir dosya seç.", 12);
        error.Visibility = Visibility.Collapsed;
        error.Margin = new Thickness(0, 6, 0, 0);
        body.Children.Add(error);

        var footer = new DockPanel { Margin = new Thickness(0, 14, 0, 0) };
        var reset = ActionButton("Baş harfe dön");
        reset.BorderThickness = new Thickness(0);
        reset.Background = Brushes.Transparent;
        var save = ActionButton(inline ? "Kaydet" : "Uygula");
        save.Width = 108;
        save.BorderThickness = new Thickness(0);
        save.Background = ChatTheme.AccentBrush;
        save.Foreground = ChatTheme.AccentForeground;
        DockPanel.SetDock(save, Dock.Right);
        footer.Children.Add(save);
        if (inline)
        {
            photo.Width = 146;
            photo.Margin = new Thickness(0,0,10,0);
            DockPanel.SetDock(photo, Dock.Right);
            footer.Children.Add(photo);
        }
        reset.HorizontalAlignment = HorizontalAlignment.Left;
        footer.Children.Add(reset);
        var palette = new UniformGrid { Rows = 1, Columns = AdminColorPresets.Length, Margin = new Thickness(0, 6, 0, 0) };
        if (admin)
        {
            var heading = Label("İsim rengi", 13);
            heading.Margin = new Thickness(0, 14, 0, 0);
            body.Children.Add(heading);
            body.Children.Add(palette);
            foreach (var preset in AdminColorPresets)
            {
                var color = ActionButton("");
                color.Width = color.Height = 27;
                color.Padding = color.BorderThickness = new Thickness(0);
                color.Style = ControlStyles.RoundedButtonStyle(14);
                color.Background = BrushFromHex(preset.Hex);
                color.Foreground = ChatTheme.ContrastForeground(color.Background);
                color.ToolTip = preset.Label;
                System.Windows.Automation.AutomationProperties.SetName(color, preset.Label);
                color.Click += (_, _) =>
                {
                    special = preset.Hex;
                    Preview(path, emoji, hex, true);
                };
                palette.Children.Add(color);
            }
        }

        var cover = new Border { CornerRadius = new CornerRadius(13,13,0,0), Height = inline ? 130 : 79,
            Visibility = Visibility.Collapsed, Background = ChatTheme.PanelBg,
            OpacityMask = new LinearGradientBrush(new GradientStopCollection {
                new GradientStop(Brushes.White.Color,0.68), new GradientStop(Color.FromArgb(130,255,255,255),1)
            },90) };
        cover.SizeChanged += (_,_) => PositionCover(cover,crop);
        var top = new StackPanel();
        banner.Padding = new Thickness(0);
        banner.Child = top;
        top.Children.Add(cover);
        top.Children.Add(profile);
        profile.Margin = new Thickness(14,10,14,10);
        var gallery = new StackPanel { Visibility = Visibility.Collapsed };
        var tools = new DockPanel { Margin = new Thickness(0,0,0,8) };
        var browse = ActionButton("Banner seç");
        browse.Width = 118;
        var description = Label("Profil bannerı",13);
        var slider = new Slider { Minimum = 0, Maximum = 1, Value = crop, VerticalAlignment = VerticalAlignment.Center };
        var tiles = new UniformGrid { Columns = 4, Rows = 2 };
        var notice = Label("",12,true);
        notice.Visibility = Visibility.Collapsed;
        void FitCover(bool enabled)
        {
            cover.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
            profile.Margin = new Thickness(14, enabled ? -29 : 10, 14, 10);
            identity.Margin = new Thickness(0,enabled ? 32 : 0,0,0);
            halo.Background = enabled ? ChatTheme.CardBg : Brushes.Transparent;
            slider.IsEnabled = enabled;
        }
        void ShowCover()
        {
            bool active = !string.IsNullOrEmpty(coverKey);
            pending = active;
            notice.Visibility = Visibility.Collapsed;
            FitCover(active);
            description.Text = active ? (CoverChoices.Any(c=>c.Title == coverKey) ? coverKey : "Özel banner") : "Profil bannerı";
            for(int j=0;j<tiles.Children.Count;j++)
            {
                var tile = (Button)tiles.Children[j];
                tile.BorderBrush = CoverChoices[j].Title == coverKey ? ChatTheme.Accent : Brushes.Transparent;
            }
            RefreshPreview();
            DisplayCover(cover,coverKey,motion,tintCover,()=>crop,ok=>
            {
                pending = !ok;
                FitCover(ok);
                if (ok) lastValidCover = coverKey;
                else
                {
                    pending = false;
                    if (coverKey != lastValidCover)
                    {
                        coverKey = lastValidCover;
                        ShowCover();
                    }
                    notice.Text = "Banner açılamadı. Dosyayı ve biçim desteğini kontrol et.";
                    notice.Visibility = Visibility.Visible;
                }
                RefreshPreview();
            });
        }
        if (inline)
        {
            DockPanel.SetDock(browse,Dock.Right);
            tools.Children.Add(browse);
            tools.Children.Add(description);
            int insertAt = body.Children.IndexOf(banner) + 1;
            body.Children.Insert(insertAt,tools);
            body.Children.Insert(insertAt+1,notice);
            body.Children.Insert(insertAt+2,gallery);
            browse.Click += (_,_) =>
            {
                bool expand = gallery.Visibility != Visibility.Visible;
                gallery.Visibility = expand ? Visibility.Visible : Visibility.Collapsed;
                browse.Content = expand ? "Galeriyi kapat" : "Banner seç";
            };
            gallery.Children.Add(tiles);
            foreach (var preset in CoverChoices)
            {
                var thumb = new Border { CornerRadius = new CornerRadius(7), Height = 55 };
                bool available = true;
                bool Allowed() => HasProfileAccess || StandardCover(preset.Title);
                var tileContent = new StackPanel();
                tileContent.Children.Add(thumb);
                var caption = Label(preset.Title,12);
                caption.HorizontalAlignment = HorizontalAlignment.Center;
                caption.Margin = new Thickness(0,3,0,2);
                tileContent.Children.Add(caption);
                var tile = ActionButton("");
                tile.Content = tileContent;
                tile.Height = 86;
                tile.Margin = new Thickness(2);
                tile.Padding = new Thickness(2);
                tile.BorderThickness = new Thickness(2);
                tile.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                System.Windows.Automation.AutomationProperties.SetName(tile,preset.Title);
                tiles.Children.Add(tile);
                double focus = preset.File == "moonlit-sky-6.gif" ? .25 : .5;
                thumb.SizeChanged += (_,_) => PositionCover(thumb,focus);
                void UpdateTile()
                {
                    bool allowed = Allowed();
                    tile.IsEnabled = available && allowed;
                    tile.Opacity = allowed ? 1 : .65;
                    caption.Text = allowed ? preset.Title : "Özel · " + preset.Title;
                    caption.Foreground = allowed ? ChatTheme.Text : ChatTheme.Gold;
                    ToolTipService.SetShowOnDisabled(tile, true);
                    tile.ToolTip = !allowed ? "Yöneticiden özel profil izni iste." : available ? preset.Title : "Bu biçim Windows tarafından desteklenmiyor.";
                }
                UpdateTile();
                tile.Loaded += (_,_) => { ProfileAccessChanged += UpdateTile; UpdateTile(); };
                tile.Unloaded += (_,_) => ProfileAccessChanged -= UpdateTile;
                void LoadTile(bool play) => DisplayCover(thumb,preset.Title,play && motion,tintCover,()=>focus,
                    ok=> { available = ok; UpdateTile(); });
                tile.IsVisibleChanged += (_,_) =>
                {
                    if (tile.IsVisible) LoadTile(false);
                    else ReleaseCover(thumb,new RoutedEventArgs());
                };
                tile.MouseEnter += (_,_) => { if (motion && !st.ReduceMotion) LoadTile(true); };
                tile.MouseLeave += (_,_) => { if (tile.IsVisible && motion) LoadTile(false); };
                tile.Click += (_,_) => { if (!Allowed()) return; coverKey = preset.Title; crop = slider.Value = focus; ShowCover(); };
            }
            var controls = new DockPanel { Margin = new Thickness(0,10,0,12) };
            var upload = ActionButton("Görsel yükle");
            upload.Width = 116;
            upload.ToolTip = "Yerel GIF, WebP, JPG veya PNG • en fazla 16 MB";
            void UpdateUpload()
            {
                upload.IsEnabled = HasProfileAccess;
                upload.Opacity = HasProfileAccess ? 1 : .5;
                ToolTipService.SetShowOnDisabled(upload,true);
                upload.ToolTip = HasProfileAccess ? "Yerel GIF, WebP, JPG veya PNG • en fazla 16 MB" : "Özel profil izni gerekli.";
            }
            UpdateUpload();
            upload.Loaded += (_,_) => { ProfileAccessChanged += UpdateUpload; UpdateUpload(); };
            upload.Unloaded += (_,_) => ProfileAccessChanged -= UpdateUpload;
            upload.Click += (_,_) =>
            {
                var picker = new OpenFileDialog { Filter = "Banner|*.gif;*.webp;*.jpg;*.jpeg;*.png" };
                if (picker.ShowDialog(this) == true && HasProfileAccess)
                {
                    coverKey = picker.FileName;
                    crop = slider.Value = .5;
                    ShowCover();
                }
            };
            var remove = ActionButton("Kaldır");
            remove.Width = 75;
            remove.Margin = new Thickness(6,0,16,0);
            remove.Click += (_,_) => { coverKey = ""; ShowCover(); };
            controls.Children.Add(upload);
            controls.Children.Add(remove);
            controls.Children.Add(Label("Konum   ",12,true));
            slider.ValueChanged += (_,_) => { crop = slider.Value; PositionCover(cover,crop); RefreshPreview(); };
            System.Windows.Automation.AutomationProperties.SetName(slider,"Banner konumu");
            controls.Children.Add(slider);
            gallery.Children.Add(controls);
            var toggles = new UniformGrid { Rows = 1, Columns = 2, Margin = new Thickness(0,0,0,15) };
            void ToggleCover(string label, bool initial, Action<bool> update)
            {
                var line = new DockPanel { Margin = new Thickness(0,0,16,0) };
                var control = ToggleSwitch.Create(initial);
                System.Windows.Automation.AutomationProperties.SetName(control,label);
                DockPanel.SetDock(control,Dock.Right);
                line.Children.Add(control);
                line.Children.Add(Label(label,13));
                control.Click += (_,_) =>
                {
                    update(control.IsChecked == true);
                    ShowCover();
                    foreach(Button tile in tiles.Children)
                        if(tile.IsVisible && tile.Content is StackPanel stack && stack.Children[0] is Border thumb)
                        {
                            var option = CoverChoices[tiles.Children.IndexOf(tile)];
                            DisplayCover(thumb, option.Title, false, tintCover, () => option.File == "moonlit-sky-6.gif" ? .25 : .5);
                        }
                };
                toggles.Children.Add(line);
            }
            ToggleCover(st.ReduceMotion ? "Hareket (azaltıldı)" : "Animasyon",motion,v=>motion=v);
            ToggleCover("Tema rengine uyarla",tintCover,v=>tintCover=v);
            gallery.Children.Add(toggles);
        }

        void RefreshPreview()
        {
            banner.Background = ProfileSurface(card, admin ? CardAccent(coverKey, tintCover) : null);
            halo.BorderBrush = ProfileRing(frame,coverKey,tintCover);
            previewName.Text = name.Length == 0 ? "Adını gir" : name;
            previewName.ToolTip = previewName.Text;
            if (path == null && emoji.Length == 0)
                glyph.Text = GetAvatarVisual(name, true, special, null, "", hex).Label;
            save.IsEnabled = !pending && name.Length > 0 && (original != (path, emoji, hex, special, name, frame, card)
                || originalCover != (coverKey,motion,tintCover,crop));
            save.Opacity = save.IsEnabled ? 1 : .52;
        }
        if (inline)
        {
            editName.TextChanged += (_, _) => { name = editName.Text.Trim(); RefreshPreview(); feedback?.Invoke(""); };
            void Styles(string title, string[] names, int selected, Action<int> set)
            {
                var line = new DockPanel { Margin = new Thickness(0,6,0,0) };
                var label = Label(title, 13);
                label.Width = 123;
                line.Children.Add(label);
                var group = new UniformGrid { Rows = 1 };
                void Highlight(int current)
                {
                    for (int j = 0; j < group.Children.Count; j++)
                    {
                        var item = (Button)group.Children[j];
                        item.Background = current == j ? ChatTheme.BgActiveRoomBrush : Brushes.Transparent;
                        item.BorderBrush = current == j ? ChatTheme.Accent : ChatTheme.BorderStrong;
                        item.Foreground = current == j ? ChatTheme.AccentTextBrush : ChatTheme.Text;
                        System.Windows.Automation.AutomationProperties.SetItemStatus(item, current == j ? "Seçili" : "");
                    }
                }
                for (int j = 0; j < names.Length; j++)
                {
                    int i = j;
                    var button = ActionButton(names[i]);
                    button.Margin = new Thickness(2,0,2,0);
                    button.Click += (_, _) => { set(i); Highlight(i); RefreshPreview(); feedback?.Invoke(""); };
                    group.Children.Add(button);
                }
                Highlight(selected);
                line.Children.Add(group);
                body.Children.Add(line);
            }
            var frameLabel = Label("Avatar çerçevesi",13);
            var frameOptions = new UniformGrid { Rows = 1, Columns = 13, Margin = new Thickness(0,6,0,8) };
            string[] frameNames = ["Yok","Tema","Kutup ışığı","Altın","Bannerla eşleştir", .. AvatarPresets.Select(p => p.Name)];
            void ShowFrames()
            {
                frameLabel.Text = "Avatar çerçevesi   ·   " + frameNames[frame] + (HasProfileAccess ? "" : "     ·     Özel çerçeveler için yönetici izni gerekli");
                for(int j = 0; j < frameOptions.Children.Count; j++)
                {
                    var option = (Button)frameOptions.Children[j];
                    option.IsEnabled = VisibleFrame(j) == j;
                    option.Opacity = option.IsEnabled ? 1 : .36;
                    option.ToolTip = frameNames[j] + (option.IsEnabled ? "" : " · Özel profil izni gerekli");
                    ToolTipService.SetShowOnDisabled(option,true);
                    option.Background = j == frame ? ChatTheme.BgActiveRoomBrush : Brushes.Transparent;
                    option.BorderBrush = j == frame ? ChatTheme.Accent : Brushes.Transparent;
                    System.Windows.Automation.AutomationProperties.SetItemStatus(option,j == frame ? "Seçili" : "");
                }
            }
            for (int j=0; j<frameNames.Length; j++)
            {
                int idx = j;
                var option = ActionButton("");
                option.Height = 38;
                option.Padding = new Thickness(0);
                option.Margin = new Thickness(1);
                option.ToolTip = frameNames[j];
                System.Windows.Automation.AutomationProperties.SetName(option,"Çerçeve • " + frameNames[j]);
                option.Content = j == 0 ? RoomIcon("M3,3 L17,17 M17,3 L3,17",13,"LeftMutedBrush")
                    : j == MatchCoverFrame ? RoomIcon("M9,14 L15,8 M7,10 L4,13 A5,5 0 0 0 11,20 L14,17 M10,7 L13,4 A5,5 0 0 1 20,11 L17,14",18,"LeftTextBrush")
                    : new Border { Width = 25, Height = 25, CornerRadius = new CornerRadius(13),
                        BorderThickness = new Thickness(3.5), BorderBrush = ProfileRing(idx, coverKey,tintCover) };
                option.Click += (_,_) => { frame=VisibleFrame(idx); ShowFrames(); RefreshPreview(); feedback?.Invoke(""); };
                frameOptions.Children.Add(option);
            }
            ShowFrames();
            void SyncAccess()
            {
                frame = VisibleFrame(frame);
                lastValidCover = VisibleCover(lastValidCover);
                coverKey = VisibleCover(coverKey);
                ShowFrames();
                ShowCover();
            }
            body.Loaded += (_,_) => ProfileAccessChanged += SyncAccess;
            body.Unloaded += (_,_) => ProfileAccessChanged -= SyncAccess;
            body.Children.Add(frameLabel);
            body.Children.Add(frameOptions);
            Styles("Sol alt kart", ["Klasik", "Sade", "Geçişli"], card, v => card = v);
        }
        if (inline)
        {
            footer.Children.Remove(save);
            save.Margin = new Thickness(8,0,0,0);
            DockPanel.SetDock(save,Dock.Right);
            tools.Children.Insert(0,save);
        }
        body.Children.Add(footer);

        void Preview(string? file, string symbol, string color, bool initial = false)
        {
            var visual = GetAvatarVisual(name, true, special, file, symbol, color);
            bool invalid = file != null && visual.Fill is not ImageBrush;
            error.Visibility = invalid ? Visibility.Visible : Visibility.Collapsed;
            if (invalid && !initial) return;
            (path, emoji, hex) = (file, symbol, color);
            portrait.Background = visual.Fill;
            glyph.Text = visual.Label;
            glyph.Foreground = visual.LabelBrush;
            glyph.FontFamily = new FontFamily(symbol.Length > 0 ? "Segoe UI Emoji" : "Segoe UI");
            for (int i = 0; i < choices.Children.Count; i++)
                ((Border)choices.Children[i]).BorderBrush = file == AvatarPresets[i].Id
                    ? ChatTheme.AccentBrush : Brushes.Transparent;
            reset.IsEnabled = file != null || symbol.Length > 0 || color.Length > 0;
            reset.Opacity = reset.IsEnabled ? 1 : .55;
            if (admin && special != null)
            {
                previewName.Foreground = ChatTheme.ReadableText(BrushFromHex(special),
                    ChatTheme.MixBrush(ChatTheme.CardBg, ChatTheme.AccentBrush, .14));
                for (int i = 0; i < palette.Children.Count; i++)
                {
                    var swatch = (Button)palette.Children[i];
                    bool selected = AdminColorPresets[i].Hex.Equals(special, StringComparison.OrdinalIgnoreCase);
                    swatch.Content = selected ? "✓" : "";
                    System.Windows.Automation.AutomationProperties.SetItemStatus(swatch, selected ? "Seçili" : "");
                }
            }
            RefreshPreview();
        }

        foreach (var preset in AvatarPresets)
        {
            int size = inline ? 48 : 30;
            var choice = ActionButton("");
            choice.Width = choice.Height = size;
            choice.Padding = choice.BorderThickness = new Thickness(0);
            choice.Style = ControlStyles.RoundedButtonStyle(size/2);
            choice.Background = new ImageBrush(ProfilePicture(preset.Id)) { Stretch = Stretch.UniformToFill };
            RenderOptions.SetBitmapScalingMode(choice, BitmapScalingMode.HighQuality);
            choice.ToolTip = preset.Name;
            System.Windows.Automation.AutomationProperties.SetName(choice,preset.Name);
            choice.Click += (_, _) => { Preview(preset.Id, "", ""); feedback?.Invoke(""); };
            choices.Children.Add(new Border { Width = size+8, Height = size+8, Child = choice,
                CornerRadius = new CornerRadius(size/2+4), BorderThickness = new Thickness(2) });
        }
        reset.Click += (_, _) => Preview(null, "", "");
        photo.Click += (_, _) =>
        {
            var dialog = new OpenFileDialog { Filter = "Görseller|*.png;*.jpg;*.jpeg;*.webp|Tüm dosyalar|*.*" };
            if (popup != null) popup.StaysOpen = true;
            try
            {
                if (dialog.ShowDialog(this) == true) Preview(dialog.FileName, "", "");
            }
            finally
            {
                if (popup != null) popup.StaysOpen = false;
                if (popup == null || popup.IsOpen) photo.Focus();
            }
        };
        save.Click += async (_, _) =>
        {
            if (popup != null) popup.IsOpen = false;
            if (inline)
            {
                if (VisibleFrame(frame) != frame || VisibleCover(coverKey) != coverKey)
                {
                    feedback?.Invoke("Özel profil iznin sona erdi.");
                    return;
                }
                if (name != username && SelectProfile(name.Trim(), false) is { } error)
                {
                    feedback?.Invoke(error);
                    return;
                }
                if (HasProfileAccess || frame != 0 || st.AvatarFrame <= 1) st.AvatarFrame = frame;
                st.ProfileCardStyle = card;
                if (HasProfileAccess || coverKey != "" || StandardCover(st.ProfileCover ?? "")) st.ProfileCover = coverKey;
                st.AnimateCover = motion;
                st.TintCover = tintCover;
                st.CoverPosition = crop;

            }
            var committed = (path, emoji, hex, special, name, frame, card);
            var savedCover = (coverKey,motion,tintCover,crop);
            save.IsEnabled = false;
            await SaveProfileAsync(path, emoji, hex, special);
            if (!AppSettings.SaveFailed) { original = committed; originalCover = savedCover; }
            RefreshPreview();
            feedback?.Invoke(AppSettings.SaveFailed ? "Profil diske kaydedilemedi." : "Profil kaydedildi");
        };
        Preview(path, emoji, hex, true);
        ShowCover();
        if (!inline) body.Loaded += (_, _) => close.Focus();
        return body;
    }

    private void EnsureAvatarPopup()
    {
        if (avatarPopup != null || UserBar == null)
            return;

        avatarPopupCard = new Border
        {
            CornerRadius = new CornerRadius(16),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(16),
            Width = 354,
            Margin = new Thickness(8, 8, 8, 6),
            Background = ChatTheme.CardBg,
            BorderBrush = ChatTheme.BorderStrong
        };

        avatarPopup = new Popup
        {
            PlacementTarget = UserBar,
            HorizontalOffset = -8,
            Placement = PlacementMode.Top,
            StaysOpen = false,
            AllowsTransparency = true,
            PopupAnimation = SystemParameters.ClientAreaAnimation ? PopupAnimation.Fade : PopupAnimation.None,
            Child = avatarPopupCard
        };

        LocationChanged += (_, _) =>
        {
            if (avatarPopup is { IsOpen: true })
                avatarPopup.IsOpen = false;
        };
    }

    private void ToggleInlineAvatarPanel()
    {
        EnsureAvatarPopup();
        if (avatarPopup == null)
            return;

        if (avatarPopup.IsOpen)
        {
            avatarPopup.IsOpen = false;
            return;
        }

        RebuildInlineAvatarContent();
        avatarPopup.IsOpen = true;
    }

    private void OpenDirectMessages(object sender, RoutedEventArgs e)
    {
        if (DirectSidebar.Visibility == Visibility.Visible)
        {
            BackToRooms(sender, e);
            return;
        }
        if (directHome == null)
        {
            var prompt = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(20), MaxWidth = 330 };
            prompt.Children.Add(RoomIcon("M3,3 H21 V16 H11 L6,21 V16 H3 Z M7,9 H8 M11,9 H12 M15,9 H16", 34, "LeftMutedBrush"));
            var title = new TextBlock { Text = "Özel mesajlar", FontSize = 20, FontWeight = FontWeights.SemiBold,
                TextAlignment = TextAlignment.Center, Margin = new Thickness(0,14,0,6) };
            title.SetResourceReference(TextBlock.ForegroundProperty, "LeftTextBrush");
            prompt.Children.Add(title);
            var hint = new TextBlock { Text = "Soldan bir konuşma seç veya çevrimiçi birine tıklayıp mesaj gönder.",
                TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap };
            hint.SetResourceReference(TextBlock.ForegroundProperty, "LeftMutedBrush");
            prompt.Children.Add(hint);
            directHome = new TabItem { Header = "Özel mesajlar", Content = prompt };
            ChatTabs.Items.Add(directHome);
        }
        ChatTabs.SelectedItem = directHome;
    }

    private void BackToRooms(object sender, RoutedEventArgs e)
    {
        ChatTabs.SelectedItem = lastRoomTab != null && ChatTabs.Items.Contains(lastRoomTab)
            ? lastRoomTab : generalSession?.Tab;
    }

    private void UpdateDirectUnread()
    {
        var count = sessions.Values.Where(s => s.TargetPeerId != null).Sum(s => s.UnreadCount);
        DirectUnreadBadge.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
        DirectUnreadText.Text = count > 99 ? "99+" : count.ToString();
        string hint = DirectSidebar.Visibility == Visibility.Visible ? "Odalara dön" : "Özel mesajlar";
        if (count > 0) hint += $" · {count} okunmamış mesaj";
        DirectMessagesButton.ToolTip = hint;
        System.Windows.Automation.AutomationProperties.SetName(DirectMessagesButton, hint);
    }

    private void ChatTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!ReferenceEquals(e.OriginalSource, ChatTabs))
            return;

        if (ChatTabs.SelectedItem is TabItem selectedTab)
        {
            var session = sessions.Values.FirstOrDefault(s => ReferenceEquals(s.Tab, selectedTab));
            bool direct = selectedTab == directHome || session?.TargetPeerId != null;
            if (!direct && session != null) lastRoomTab = selectedTab;
            DirectShortcut.Visibility = RoomsHeading.Visibility = GeneralChatCard.Visibility = direct ? Visibility.Collapsed : Visibility.Visible;
            RoomScroller.Visibility = RoomsHeading.Visibility;
            DirectSidebar.Visibility = direct ? Visibility.Visible : Visibility.Collapsed;
            if (session != null)
            {
                session.UnreadCount = 0;
                UpdateUnreadBadge(session);
            }
        }

        HideMessageCopyPopup();
        RefreshRoomsList();
        UpdateActiveChannelHighlight();
    }

    private bool IsGeneralChannelActive() =>
        generalSession != null && ReferenceEquals(ChatTabs.SelectedItem, generalSession.Tab);

    private void UpdateActiveChannelHighlight()
    {
        bool active = IsGeneralChannelActive();
        GeneralChatAccent.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
        GeneralChatCard.Background = active
            ? ChatTheme.BgActiveRoomBrush
            : Brushes.Transparent;
    }

    private static void ApplyThemeResources(ResourceDictionary resources)
    {
        ApplyConversationPreferences(resources);
        resources["DirectUnreadBackground"] = ChatTheme.Danger;
        resources["DirectUnreadForeground"] = ChatTheme.ReadableText(ChatTheme.Text, ChatTheme.Danger);
        resources["ComposerBackgroundBrush"] = ChatTheme.InputBg;
        resources["ComposerBorderBrush"] = ChatTheme.InputBorder;
        resources["ComposerHoverBorderBrush"] = ChatTheme.BorderStrong;
        resources["ComposerFooterBrush"] = ChatTheme.PanelBg;
        resources["ComposerFooterBorderBrush"] = ChatTheme.Border;
        resources["LeftTextBrush"] = ChatTheme.Text;
        resources["LeftDimBrush"] = ChatTheme.TextDim;
        resources["LeftMutedBrush"] = ChatTheme.TextMuted;
        resources["TextMutedBrush"] = ChatTheme.TextMuted;
        resources["BgHoverBrush"] = ChatTheme.MenuBgHover;
        resources["LeftItemHoverBrush"] = ChatTheme.MixBrush(ChatTheme.PanelBg, ChatTheme.AccentBrush, ChatTheme.IsDark ? 0.12 : 0.08);
        resources["LeftItemSelectedBrush"] = ChatTheme.BgActiveRoomBrush;
        resources["BgActiveRoomBrush"] = ChatTheme.BgActiveRoomBrush;
        resources["RoomMemberOnlineBrush"] = ChatTheme.PositiveBrush;
        resources["SurfaceBorderBrush"] = ChatTheme.Border;
        resources["RoomPanelBackgroundBrush"] = ChatTheme.PanelBg2;
        resources["RoomHeaderBackgroundBrush"] = ChatTheme.PanelBg;
        resources["RoomPanelBorderBrush"] = ChatTheme.Border;
        resources["RoomOwnerRoleBrush"] = ChatTheme.GoldTextBrush;
        resources["RoomDangerBackgroundBrush"] = Tint(ChatTheme.Danger, ChatTheme.IsDark ? 0.16 : 0.10);
        resources["RoomDangerBorderBrush"] = Tint(ChatTheme.Danger, 0.48);
        resources["RoomDangerForegroundBrush"] = ChatTheme.IsDark ? ChatTheme.Danger : ChatTheme.DangerBg;
        resources["AccentBrushRes"] = AppTheme.AccentBrush;
        resources["FileCardBackgroundBrush"] = ChatTheme.CardBg;
        resources["MessageClockBrush"] = ChatTheme.ReadableText(ChatTheme.TextMuted, ChatTheme.CardBg);
        resources["FileCardBorderBrush"] = ChatTheme.BorderStrong;
        resources["FileCardIconBackgroundBrush"] = ChatTheme.MixBrush(ChatTheme.CardBg, ChatTheme.AccentBrush, ChatTheme.IsDark ? 0.13 : 0.08);
        resources["FileDownloadOverlayBrush"] = ChatTheme.WindowBg;
        resources["ImageActionBackgroundBrush"] = Tint(ChatTheme.CardBg, 0.92);
        resources["FileDropVeilBrush"] = Tint(ChatTheme.WindowBg, ChatTheme.IsDark ? 0.76 : 0.78);
        resources["FileDropIconBrush"] = Tint(AppTheme.AccentBrush, ChatTheme.IsDark ? 0.22 : 0.14);
        resources["FileDropOutlineBrush"] = ChatTheme.IsDark
            ? ChatTheme.ShadeBrush(AppTheme.AccentHex, 0.25)
            : ChatTheme.ShadeBrush(AppTheme.AccentHex, -0.22);
        resources["AccentForegroundBrush"] = ChatTheme.AccentForeground;
        resources["AccentTextBrush"] = ChatTheme.AccentTextBrush;
        resources["CodeCommentBrush"] = ChatTheme.TextMuted;
        resources["CodeStringBrush"] = ChatTheme.ReadableText(ChatTheme.PositiveBrush, ChatTheme.PanelBg2);
        resources["CodeNumberBrush"] = ChatTheme.ReadableText(ChatTheme.GoldTextBrush, ChatTheme.PanelBg2);
        resources["FileDownloadAccentForegroundBrush"] = ChatTheme.AccentForeground;
        resources["RoomAccentForegroundBrush"] = ChatTheme.AccentForeground;
        resources["TabBgBrush"] = ChatTheme.PanelBg;
        resources["TabSelectedBgBrush"] = ChatTheme.CardBg;
        resources["TabFgBrush"] = ChatTheme.TextMuted;
        resources["TabSelectedFgBrush"] = ChatTheme.Text;

    }

    private void ApplyLeftPanelTheme()
    {
        ApplyThemeResources(Resources);

        LeftPanelBorder.Background = Brushes.Transparent;
        if (LeftPanelBg != null) LeftPanelBg.Background = ChatTheme.PanelBg;
        if (ChatBgRight != null) ChatBgRight.Background = ChatTheme.WindowBg;
        ChatTabs.Background = Brushes.Transparent;
        UserBar.Background = ChatTheme.CardBg;
        UserBar.BorderBrush = ChatTheme.Border;
        // Apply the halo only to the background shape. A WPF Effect on UserBar
        // flattens its text and controls into the effect's intermediate bitmap.
        UserBar.Effect = null;
        UserBarGlow.Background = ChatTheme.CardBg;
        UserBarGlow.Effect = ChatTheme.AccentCardGlow;
        StatusHintText.Foreground = ChatTheme.TextMuted;

        if (ActiveUsersContainer != null)
        {
            ActiveUsersContainer.Background = ChatTheme.CardBg;
            ActiveUsersContainer.BorderBrush = ChatTheme.Border;
        }

        if (ActiveUsersTitleText != null)
            ActiveUsersTitleText.Foreground = ChatTheme.TextMuted;

        Brush btnBg = ChatTheme.InputBg;
        Brush btnFg = ChatTheme.Text;
        Brush btnBorder = ChatTheme.Border;

        if (topThemeBar != null)
        {
            topThemeBar.Background = ChatTheme.CardBg;
            topThemeBar.BorderBrush = ChatTheme.IsDark ? ChatTheme.AccentCardBorder : ChatTheme.Border;
            topThemeBar.Effect = null;
        }
        if (topThemeLabel != null)
            topThemeLabel.Foreground = ChatTheme.Text;
        if (topThemePickerBtn != null)
        {
            topThemePickerBtn.Background = AppTheme.AccentBrush;
            topThemePickerBtn.Foreground = ChatTheme.AccentForeground;
        }
        if (underThemeCreateRoomBtn != null)
        {
            underThemeCreateRoomBtn.Background = AppTheme.AccentBrush;
            underThemeCreateRoomBtn.Foreground = ChatTheme.AccentForeground;
        }

        foreach (var b in new[] { ChangeNameBtn, SoundBtn, CreateRoomButton, AdminBtn })
        {
            b.Background = btnBg;
            b.Foreground = btnFg;
            b.BorderBrush = btnBorder;
            b.FontSize = 15;
            b.FontFamily = new FontFamily("Segoe UI Emoji, Segoe UI");
            b.Padding = new Thickness(0);
            b.HorizontalContentAlignment = HorizontalAlignment.Center;
            b.VerticalContentAlignment = VerticalAlignment.Center;
            b.Width = 30;
            b.Height = 30;
        }

        UpdateActiveChannelHighlight();
        RefreshProfileCard();
        ApplyThemeGlow();
        if (inlineAvatarPanel != null && inlineAvatarPanel.Visibility == Visibility.Visible)
            RebuildInlineAvatarContent();
        if (avatarPopup is { IsOpen: true })
            RebuildInlineAvatarContent();
        if (themePopup is { IsOpen: true })
            RebuildThemePopupContent();
    }

    /// <summary>
    /// A soft, non-interactive accent wash behind the dark theme's content.
    /// The light mode keeps its existing theme-specific overlay.
    /// </summary>
    private void ApplyThemeGlow()
    {
        bool useRadialGlow = ChatTheme.IsDark ||
            string.Equals(AppSettings.Current.ThemeId, "discord-gece", StringComparison.OrdinalIgnoreCase);

        if (DiscordGeceGlowLeft == null || DiscordGeceGlowChat == null)
            return;

        // On initial load as well as on theme switches, avoid stacking gradients.
        if (ChatTheme.IsDark)
        {
            if (LeftPanelSoftTopGlow != null) LeftPanelSoftTopGlow.Visibility = Visibility.Collapsed;
            if (ChatSoftTopGlow != null) ChatSoftTopGlow.Visibility = Visibility.Collapsed;
        }

        var visibility = useRadialGlow ? Visibility.Visible : Visibility.Collapsed;
        var glow = useRadialGlow ? ChatTheme.GlowBrush : Brushes.Transparent;
        DiscordGeceGlowLeft.Visibility = visibility;
        DiscordGeceGlowChat.Visibility = visibility;
        DiscordGeceGlowLeft.Background = glow;
        DiscordGeceGlowChat.Background = glow;

        // XAML already places these between the background and content.
        // Preserve the existing light-mode layer order.
        int zIndex = ChatTheme.IsDark ? 0 : 1;
        Panel.SetZIndex(DiscordGeceGlowLeft, zIndex);
        Panel.SetZIndex(DiscordGeceGlowChat, zIndex);
    }

    private void CreateRoomButton_Click(object sender, RoutedEventArgs e) => OpenCreateRoomDialog();

    private void AdminBtn_Click(object sender, RoutedEventArgs e) => OpenAdminLoginDialog(this);

    private void SoundBtn_Click(object sender, RoutedEventArgs e)
    {
        notificationsEnabled = !notificationsEnabled;
        SoundBtn.Content = notificationsEnabled ? "🔔" : "🔕";
        AppSettings.Current.NotificationsEnabled = notificationsEnabled;
        AppSettings.Save();
    }

    private void RefreshProfileCard()
    {
        Title = "CHAT - " + MyDisplayName;
        updateTrayLabel?.Invoke();

        if (CurrentUserText == null || UserBar == null)
            return;

        bool admin = isAdminAuthenticated;
        bool granted = !admin && ActiveGrantPerms != AdminPerms.None;

        string? special = admin
            ? adminNameColorHex
            : granted && !string.IsNullOrWhiteSpace(myGrantedColorHex) ? myGrantedColorHex : null;

        var settings = AppSettings.Current;
        var accent = CardAccent(VisibleCover(settings.ProfileCover ?? ""), settings.TintCover);
        Brush profileSurface = ProfileSurface(settings.ProfileCardStyle, admin ? accent : null);
        RefreshCardCover();
        var textSurface = profileSurface is LinearGradientBrush gradient ? new SolidColorBrush(gradient.GradientStops[0].Color) : profileSurface;
        if (lastProfileAccess != HasProfileAccess)
        {
            lastProfileAccess = HasProfileAccess;
            ProfileAccessChanged?.Invoke();
            foreach (var chat in sessions.Values)
                SyncSessionAvatars(chat, chat.Messages.Where(m => m.IsMine));
        }
        int visibleFrame = VisibleFrame(AppSettings.Current.AvatarFrame);
        UserAvatarFrame.BorderBrush = ProfileRing(visibleFrame,VisibleCover(AppSettings.Current.ProfileCover),AppSettings.Current.TintCover);
        UserAvatarFrame.BorderThickness = new Thickness(visibleFrame == 0 ? 0 : 2);
        UserAvatarFrame.Padding = new Thickness(visibleFrame == 0 ? 0 : 1);
        CurrentUserText.Text = username;
        var ink = ChatTheme.MixBrush(accent, ChatTheme.Text, .36);
        CurrentUserText.Foreground = ChatTheme.ReadableText(admin ? ink : special != null ? BrushFromHex(special) : ChatTheme.Text, textSurface);

        var av = ResolveAvatarVisual(username, isMine: true, specialColorHex: special);
        if (admin && av.Label.Length > 0 && string.IsNullOrEmpty(myAvatarColorHex))
            av = (accent, av.Label, ChatTheme.ContrastForeground(accent));
        UserAvatar.Background = av.Fill;
        UserInitial.Text = av.Label;
        UserInitial.Foreground = av.LabelBrush;

        if (admin)
        {
            UserBadge.Visibility = Visibility.Visible;
            UserBadge.Background = ChatTheme.MixBrush(textSurface, accent, .17);
            UserBadgeText.Text = "YÖNETİCİ";
            UserBadgeText.Foreground = ChatTheme.ReadableText(accent, UserBadge.Background);
        }
        else if (granted)
        {
            UserBadge.Visibility = Visibility.Visible;
            UserBadge.Background = Tint(BrushFromHex(myGrantedColorHex), 0.22);
            UserBadgeText.Text = "YETKİLİ";
            UserBadgeText.Foreground = ChatTheme.ReadableText(BrushFromHex(myGrantedColorHex), ChatTheme.CardBg);
        }
        else
        {
            UserBadge.Visibility = Visibility.Collapsed;
        }

        string status = admin
            ? "Tüm yetkiler açık"
            : granted
                ? $"Yetki: {PermLabels.Describe(ActiveGrantPerms)} ({myGrantedByName})"
                : networkReady ? "Çevrimiçi" : "Çevrimdışı";
        UserStatusText.Text = status;
        UserStatusText.ToolTip = status;
        UserStatusText.Foreground = ChatTheme.ReadableText(admin ? ink : ChatTheme.TextMuted, textSurface);
        StatusHintText.Foreground = ChatTheme.ReadableText(ChatTheme.TextMuted, textSurface);

        // Keep moving highlights and shadows behind the small name label subdued.
        if (CardCover.OpacityMask is LinearGradientBrush mask && mask.GradientStops.Count >= 3)
        {
            var fade = mask.Clone();
            fade.GradientStops[1].Color = Color.FromArgb(admin ? (byte)148 : (byte)217, 255, 255, 255);
            fade.GradientStops[2].Color = Color.FromArgb(admin ? (byte)71 : (byte)104, 255, 255, 255);
            CardCover.OpacityMask = fade;
        }
        UserBar.Background = profileSurface;
        UserBarGlow.Background = profileSurface;
        var glow = ChatTheme.AccentCardGlow;
        if (admin && ChatTheme.IsDark)
        {
            glow = glow.Clone();
            glow.Color = accent.Color;
            glow.Opacity = .21;
        }
        UserBarGlow.Effect = settings.ProfileCardStyle == 1 ? null : glow;
        UserBar.BorderBrush = admin ? AdminCardBorder(accent, textSurface)
            : ChatTheme.IsDark ? ChatTheme.MixBrush(ChatTheme.Border, ChatTheme.AccentBrush, 0.15) : ChatTheme.Border;
        UserBar.Padding = new Thickness(8, 7, 8, 7);

        AdminBtn.Content = "🛡️";


        UserStatusText.Visibility = admin || granted ? Visibility.Collapsed : Visibility.Visible;
        UserBadge.ToolTip = status;
        AdminBtn.ToolTip = admin ? "Yönetici oturumunu kapat" : "Yönetici girişi (Ctrl+Alt+Y)";
        System.Windows.Automation.AutomationProperties.SetName(AdminBtn, (string)AdminBtn.ToolTip);
        AdminBtn.Foreground = admin ? ChatTheme.ReadableText(accent, AdminBtn.Background) : ChatTheme.Text;
        UserBar.ToolTip = admin ? "Profilini ve isim rengini düzenle" : "Profilini düzenle";
    }

    // =====================================================================
    //  TEMA UYUMLU SAĞ TIK MENÜLERİ (TAM OPAK KONTROL ŞABLONLU)
    // =====================================================================

    private static Brush OpaqueMenuBackground() =>
        ChatTheme.MenuBg;

    private static Brush OpaqueMenuHoverBackground() =>
        ChatTheme.MenuBgHover;

    private static ControlTemplate BuildOpaqueContextMenuTemplate()
    {
        var template = new ControlTemplate(typeof(ContextMenu));
        var borderFactory = new FrameworkElementFactory(typeof(Border));
        borderFactory.SetBinding(Border.BackgroundProperty,
            new System.Windows.Data.Binding(nameof(Control.Background))
            {
                RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent)
            });
        borderFactory.SetBinding(Border.BorderBrushProperty,
            new System.Windows.Data.Binding(nameof(Control.BorderBrush))
            {
                RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent)
            });
        borderFactory.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        borderFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(10));
        borderFactory.SetValue(Border.PaddingProperty, new Thickness(5));
        borderFactory.SetValue(UIElement.OpacityProperty, 1.0);

        var itemsHostFactory = new FrameworkElementFactory(typeof(StackPanel));
        itemsHostFactory.SetValue(Panel.IsItemsHostProperty, true);
        itemsHostFactory.SetValue(KeyboardNavigation.DirectionalNavigationProperty, KeyboardNavigationMode.Cycle);

        borderFactory.AppendChild(itemsHostFactory);
        template.VisualTree = borderFactory;
        return template;
    }

    private static ControlTemplate BuildOpaqueMenuItemTemplate()
    {
        var template = new ControlTemplate(typeof(MenuItem));
        var borderFactory = new FrameworkElementFactory(typeof(Border));
        borderFactory.Name = "ItemBorder";
        borderFactory.SetValue(Border.BackgroundProperty, OpaqueMenuBackground());
        borderFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(7));
        borderFactory.SetValue(Border.PaddingProperty, new Thickness(11, 8, 11, 8));
        borderFactory.SetValue(UIElement.OpacityProperty, 1.0);

        var presenterFactory = new FrameworkElementFactory(typeof(ContentPresenter));
        presenterFactory.SetBinding(ContentPresenter.ContentProperty,
            new System.Windows.Data.Binding(nameof(MenuItem.Header))
            {
                RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent)
            });
        presenterFactory.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);

        borderFactory.AppendChild(presenterFactory);

        var hoverTrigger = new Trigger
        {
            Property = MenuItem.IsHighlightedProperty,
            Value = true
        };
        hoverTrigger.Setters.Add(new Setter(Border.BackgroundProperty, OpaqueMenuHoverBackground(), "ItemBorder"));
        template.Triggers.Add(hoverTrigger);

        var disabledTrigger = new Trigger
        {
            Property = UIElement.IsEnabledProperty,
            Value = false
        };
        disabledTrigger.Setters.Add(new Setter(Border.OpacityProperty, 0.5, "ItemBorder"));
        template.Triggers.Add(disabledTrigger);

        template.VisualTree = borderFactory;
        return template;
    }

    private static ControlTemplate BuildOpaqueSeparatorTemplate()
    {
        var template = new ControlTemplate(typeof(Separator));
        var borderFactory = new FrameworkElementFactory(typeof(Border));
        borderFactory.SetValue(Border.BackgroundProperty, OpaqueMenuBackground());
        borderFactory.SetValue(Border.PaddingProperty, new Thickness(6, 4, 6, 4));
        borderFactory.SetValue(UIElement.OpacityProperty, 1.0);

        var lineFactory = new FrameworkElementFactory(typeof(Border));
        lineFactory.SetValue(FrameworkElement.HeightProperty, 1.0);
        lineFactory.SetValue(Border.BackgroundProperty, ChatTheme.BorderStrong);
        borderFactory.AppendChild(lineFactory);

        template.VisualTree = borderFactory;
        return template;
    }

    private static ContextMenu CreateDarkContextMenu()
    {
        Brush bg = OpaqueMenuBackground();
        return new ContextMenu
        {
            Template = BuildOpaqueContextMenuTemplate(),
            FontFamily = new FontFamily("Segoe UI"),
            SnapsToDevicePixels = true,
            UseLayoutRounding = true,
            Background = bg,
            BorderBrush = ChatTheme.BorderStrong,
            BorderThickness = new Thickness(1),
            Opacity = 1.0,
            HasDropShadow = false
        };
    }

    private static MenuItem DarkMenuItem(string header, Brush? foreground = null)
    {
        var textBlock = new TextBlock
        {
            Text = header,
            Foreground = foreground ?? ChatTheme.Text,
            FontSize = 13,
            VerticalAlignment = VerticalAlignment.Center
        };

        return new MenuItem
        {
            Template = BuildOpaqueMenuItemTemplate(),
            Header = textBlock,
            Background = OpaqueMenuBackground(),
            Foreground = foreground ?? ChatTheme.Text,
            Opacity = 1.0
        };
    }

    private static Separator DarkSeparator()
    {
        return new Separator
        {
            Template = BuildOpaqueSeparatorTemplate(),
            Background = OpaqueMenuBackground(),
            BorderBrush = ChatTheme.BorderStrong,
            Opacity = 1.0
        };
    }

    private static MenuItem MakeShortcutItem(string header, string shortcut, Action action)
    {
        var grid = new Grid { MinWidth = 190 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var leftText = new TextBlock
        {
            Text = header,
            Foreground = ChatTheme.Text,
            FontSize = 13,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(leftText, 0);

        var rightShortcut = new TextBlock
        {
            Text = shortcut,
            Foreground = ChatTheme.TextMuted,
            FontSize = 12,
            Margin = new Thickness(24, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(rightShortcut, 1);

        grid.Children.Add(leftText);
        grid.Children.Add(rightShortcut);

        var item = DarkMenuItem("");
        item.Header = grid;
        item.Click += (_, _) => action();
        return item;
    }

    private ContextMenu CreateInputContextMenu(TextBox targetBox)
    {
        var menu = CreateDarkContextMenu();
        menu.Items.Add(MakeShortcutItem("✂️  Kes", "Ctrl+X", () => { targetBox.Focus(); targetBox.Cut(); }));
        menu.Items.Add(MakeShortcutItem("📋  Kopyala", "Ctrl+C", () => { targetBox.Focus(); targetBox.Copy(); }));
        menu.Items.Add(MakeShortcutItem("📄  Yapıştır", "Ctrl+V", () => { targetBox.Focus(); targetBox.Paste(); }));
        menu.Items.Add(DarkSeparator());
        menu.Items.Add(MakeShortcutItem("▦  Tümünü Seç", "Ctrl+A", () => { targetBox.Focus(); targetBox.SelectAll(); }));
        menu.Items.Add(DarkSeparator());
        menu.Items.Add(MakeShortcutItem("🗑️  Temizle", "Esc", () => { targetBox.Clear(); targetBox.Focus(); }));
        return menu;
    }

    private void AddGrantActions(ContextMenu menu, Func<string?> getTarget)
    {
        string? targetId = null;
        var separator = DarkSeparator();
        var give = DarkMenuItem("Yetki Ver");
        var revoke = DarkMenuItem("Yetkiyi kaldır", ChatTheme.Danger);
        menu.Items.Add(separator);
        menu.Items.Add(give);
        menu.Items.Add(revoke);
        menu.Opened += (_, _) =>
        {
            targetId = getTarget();
            bool allowed = isAdminAuthenticated && targetId != null && targetId != myId &&
                peers.TryGetValue(targetId, out var peer) && !peer.IsAdmin;
            bool existing = allowed && grants.TryGetValue(targetId!, out var grant) && grant.ExpiresUtc > DateTime.UtcNow;
            ((TextBlock)give.Header).Text = existing ? "Yetkileri düzenle" : "Yetki Ver";
            separator.Visibility = give.Visibility = allowed ? Visibility.Visible : Visibility.Collapsed;
            revoke.Visibility = existing ? Visibility.Visible : Visibility.Collapsed;
        };
        give.Click += (_, _) =>
        {
            if (targetId is { } id) OpenGrantDialog(id);
        };
        revoke.Click += async (_, _) =>
        {
            if (targetId is { } id && id != myId && isAdminAuthenticated &&
                PromptAdminPassword("Yetkiyi geri almak için yönetici şifresi gerekir."))
                await RevokeGrantAsync(id);
        };
    }

    private ContextMenu CreateUsersContextMenu()
    {
        var menu = CreateDarkContextMenu();
        PeerListItem? target = null;

        var messageItem = DarkMenuItem("Mesaj gönder");
        messageItem.Click += (_, _) =>
        {
            if (target != null && target.PeerId != myId) OpenDirectMessage(target.PeerId);
        };
        var shareItem = DarkMenuItem("Ekran paylaş");
        shareItem.Click += async (_, _) =>
        {
            if (target is not { PeerId: var id } || id == myId || !peers.ContainsKey(id)) return;
            OpenDirectMessage(id);
            if (sessions.TryGetValue($"dm_{id}", out var dm) && dm.PrivateStreamId == null)
                await InvitePrivateAsync(dm);
        };
        var muteUserItem = DarkMenuItem("🔇  Sustur / Susturmayı Kaldır");
        muteUserItem.Click += async (_, _) =>
        {
            if (target == null || target.PeerId == myId)
                return;

            bool isMuted = IsUserGloballyMuted(target.PeerId);
            await BroadcastGlobalMuteAsync(target.PeerId, target.DisplayText, !isMuted);
        };

        var kickUserItem = DarkMenuItem("👢  Sunucudan At", ChatTheme.Danger);
        kickUserItem.Click += async (_, _) =>
        {
            if (target == null || target.PeerId == myId)
                return;

            bool isKicked = IsUserGloballyKicked(target.PeerId);
            await BroadcastGlobalKickAsync(target.PeerId, target.DisplayText, isKicked);
        };

        menu.Opened += (_, _) =>
        {
            target = rightClickedUser ?? UserFromMenuTarget(menu) ?? (UsersList.SelectedItem as PeerListItem);

            bool self = target == null || target.PeerId == myId;
            shareItem.Visibility = messageItem.Visibility = self ? Visibility.Collapsed : Visibility.Visible;
            bool canMute = !self && (isAdminAuthenticated || CanDo(AdminPerms.Mute));
            bool canKick = !self && (isAdminAuthenticated || CanDo(AdminPerms.Kick));
            rightClickedUser = null;

            muteUserItem.Visibility = canMute ? Visibility.Visible : Visibility.Collapsed;
            muteUserItem.IsEnabled = canMute;

            kickUserItem.Visibility = canKick ? Visibility.Visible : Visibility.Collapsed;
            kickUserItem.IsEnabled = canKick;

            if (self)
                menu.IsOpen = false;
        };

        menu.Items.Add(messageItem);
        menu.Items.Add(shareItem);
        menu.Items.Add(muteUserItem);
        menu.Items.Add(kickUserItem);
        AddGrantActions(menu, () => target?.PeerId);
        return menu;
    }

    private PeerListItem? UserFromMenuTarget(ContextMenu menu)
    {
        if (menu.PlacementTarget is FrameworkElement fe)
        {
            var item = FindAncestor<ListBoxItem>(fe);
            if (item?.DataContext is PeerListItem p)
                return p;
        }
        return null;
    }

    private static T? FindAncestor<T>(DependencyObject? node) where T : DependencyObject
    {
        while (node != null)
        {
            if (node is T typed)
                return typed;
            node = VisualTreeHelper.GetParent(node);
        }
        return null;
    }

    private void HandleGrantPacket(NetworkPacket packet)
    {
        if (packet.TargetId == myId)
        {
            myGrantedPerms = (AdminPerms)packet.PermsValue & (AdminPerms.Admin | AdminPerms.Profile);
            myGrantedColorHex = string.IsNullOrWhiteSpace(packet.AdminColorHex2) ? "#FFD54F" : packet.AdminColorHex2!;
            myGrantedByName = string.IsNullOrWhiteSpace(packet.Name) ? "Yönetici" : packet.Name!;
            int sec = packet.ExpiresInSec ?? 0;
            myGrantExpiresUtc = sec <= 0 ? DateTime.UtcNow.AddYears(10) : DateTime.UtcNow.AddSeconds(sec);

            AddSystemMessage(generalSession, $"🛡️ {myGrantedByName} sana yetki verdi: {PermLabels.Describe(myGrantedPerms)}.");
            RefreshProfileCard();
            RefreshUsers();
            RefreshAllRoomMemberLists();
            return;
        }

        if (!string.IsNullOrWhiteSpace(packet.TargetId))
        {
            int sec = packet.ExpiresInSec ?? 0;
            grants[packet.TargetId!] = new AdminGrant
            {
                UserId = packet.TargetId!,
                Name = packet.Text ?? "Kullanıcı",
                Perms = (AdminPerms)packet.PermsValue,
                ColorHex = string.IsNullOrWhiteSpace(packet.AdminColorHex2) ? "#FFD54F" : packet.AdminColorHex2!,
                ExpiresUtc = sec <= 0 ? DateTime.UtcNow.AddYears(10) : DateTime.UtcNow.AddSeconds(sec)
            };
            RefreshUsers();
            RefreshAllRoomMemberLists();
        }
    }

    private void HandleRevokePacket(NetworkPacket packet)
    {
        if (packet.TargetId == myId)
        {
            myGrantedPerms = AdminPerms.None;
            myGrantedColorHex = "";
            myGrantExpiresUtc = DateTime.MinValue;
            AddSystemMessage(generalSession, "🚫 Yetkilerin geri alındı.");
            RefreshProfileCard();
        }
        else if (!string.IsNullOrWhiteSpace(packet.TargetId))
        {
            grants.Remove(packet.TargetId!);
        }

        RefreshUsers();
        RefreshAllRoomMemberLists();
    }

    // =====================================================================
    //  İSİM GİRİŞİ
    // =====================================================================

    private void AskUsername(bool isStartup)
    {
        if (askingName)
            return;

        askingName = true;
        try
        {
            var dialog = DialogKit.CreateWindow("CHAT - " + (isStartup ? "Hoş geldin" : "İsim değiştir"), 390, isStartup ? null : this);
            dialog.ShowInTaskbar = isStartup;
            dialog.Icon = Icon;
            var root = DialogKit.CreateCard(24);
            var stack = new StackPanel();
            var brand = new Border
            {
                Width = 48, Height = 48, CornerRadius = new CornerRadius(15),
                Background = ChatTheme.Accent, HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 12)
            };
            var logo = RoomIcon("M3,3 H21 V16 H11 L6,21 V16 H3 Z M7,9 H8 M11,9 H12 M15,9 H16", 27, "AccentForegroundBrush");
            logo.Stroke = ChatTheme.AccentForeground;
            brand.Child = logo;
            stack.Children.Add(brand);
            var shield = RoomIcon("M12,2 L21,6 V11 Q21,18 12,23 Q3,18 3,11 V6 Z M8,12 L11,15 L16,9", 26, "AccentForegroundBrush");
            shield.Stroke = ChatTheme.AccentForeground;
            var heading = new TextBlock
            {
                Foreground = ChatTheme.Text, FontSize = 23, FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0,0,0,5)
            };
            var description = new TextBlock
            {
                Foreground = ChatTheme.TextMuted, FontSize = 13, TextAlignment = TextAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0,0,0,18)
            };
            var label = new TextBlock
            {
                Foreground = ChatTheme.Text, FontSize = 12,
                FontWeight = FontWeights.SemiBold, Margin = new Thickness(0,0,0,6)
            };
            stack.Children.Add(heading);
            stack.Children.Add(description);
            stack.Children.Add(label);
            var input = new TextBox { Text = username };
            var nameField = MakeInputBox(input,42,14);
            var password = DialogKit.PasswordBox();
            var passwordField = MakePasswordBox(password,42,14);
            stack.Children.Add(nameField);
            stack.Children.Add(passwordField);
            System.Windows.Automation.AutomationProperties.SetName(password, "Yönetici şifresi");
            dialog.Closed += (_,_) => password.Clear();
            System.Windows.Automation.AutomationProperties.SetName(input, "Kullanıcı adı");
            dialog.Loaded += (_, _) => { input.Focus(); input.SelectAll(); };

            var okButton = new Button
            {
                Content = isStartup ? "Sohbete katıl" : "Kaydet",
                Height = 40, Margin = new Thickness(0, 16, 0, 0),
                Background = AppTheme.AccentBrush, Foreground = ChatTheme.AccentForeground,
                FontSize = 13, FontWeight = FontWeights.SemiBold,
                BorderThickness = new Thickness(0), Cursor = Cursors.Hand,
                Style = ControlStyles.RoundedButtonStyle(10)
            };

            var changeMode = new Button
            {
                Height = 36, Margin = new Thickness(0,9,0,0), FontSize = 13,
                Background = ChatTheme.CardBg, Foreground = ChatTheme.Text,
                BorderBrush = ChatTheme.InputBorder, BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand, Style = ControlStyles.RoundedButtonStyle(10),
                Visibility = isStartup ? Visibility.Visible : Visibility.Collapsed
            };
            var modeRow = new StackPanel { Orientation = Orientation.Horizontal };
            var modeIcon = RoomIcon("M12,2 L21,6 V11 Q21,18 12,23 Q3,18 3,11 V6 Z M8,12 L11,15 L16,9", 15, "LeftTextBrush");
            modeIcon.Stroke = ChatTheme.Text;
            modeIcon.Margin = new Thickness(0,0,8,0);
            var modeText = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
            modeRow.Children.Add(modeIcon);
            modeRow.Children.Add(modeText);
            changeMode.Content = modeRow;
            bool adminMode = false;
            void SetMode(bool admin)
            {
                adminMode = admin;
                password.Clear();
                brand.Child = admin ? shield : logo;
                heading.Text = admin ? "Yönetici girişi" : isStartup ? "Hoş geldin!" : "İsmini değiştir";
                description.Text = admin ? $"{input.Text.Trim()} olarak giriş yap" :
                    isStartup ? "Farklı bir ad ayrı bir yerel profil açar." : "Sohbette yeni adınla görün.";
                label.Text = admin ? "Yönetici şifresi" : "Kullanıcı adı";
                label.Foreground = ChatTheme.Text;
                passwordField.BorderBrush = ChatTheme.InputBorder;
                nameField.Visibility = admin ? Visibility.Collapsed : Visibility.Visible;
                passwordField.Visibility = admin ? Visibility.Visible : Visibility.Collapsed;
                okButton.Content = admin ? "Yönetici olarak katıl" : isStartup ? "Sohbete katıl" : "Kaydet";
                modeIcon.Visibility = admin ? Visibility.Collapsed : Visibility.Visible;
                modeText.Text = admin ? "←   Geri dön" : "Yönetici girişi";
                changeMode.ToolTip = admin ? "Geri dön (Esc)" : "Yönetici girişi (Ctrl+Alt+Y)";
                System.Windows.Automation.AutomationProperties.SetName(changeMode, modeText.Text);
                if (admin) password.Focus();
                else input.Focus();
            }
            SetMode(false);
            void EnterAdmin()
            {
                if (string.IsNullOrWhiteSpace(input.Text))
                {
                    label.Text = "Önce kullanıcı adını gir.";
                    label.Foreground = ChatTheme.ReadableText(ChatTheme.Danger,ChatTheme.PanelBg);
                    input.Focus();
                    return;
                }
                SetMode(true);
            }
            changeMode.Click += (_,_) => { if (adminMode) SetMode(false); else EnterAdmin(); };
            input.TextChanged += (_,_) => { label.Text = "Kullanıcı adı"; label.Foreground = ChatTheme.Text; };
            password.PasswordChanged += (_,_) =>
            {
                label.Text = "Yönetici şifresi";
                label.Foreground = ChatTheme.Text;
                passwordField.BorderBrush = ChatTheme.InputBorder;
            };
            dialog.PreviewKeyDown += (_, e) =>
            {
                if (!isStartup) return;
                var key = e.Key == Key.System ? e.SystemKey : e.Key;
                if (adminMode && key == Key.Escape) { e.Handled = true; SetMode(false); }
                else if (key == Key.Y && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Alt))
                {
                    e.Handled = true;
                    if (!adminMode) EnterAdmin();
                }
            };

            void Commit()
            {
                if (adminMode)
                {
                    bool valid = VerifyAdminSecret(password.Password);
                    password.Clear();
                    if (!valid)
                    {
                        label.Text = "Şifre yanlış. Tekrar dene.";
                        label.Foreground = passwordField.BorderBrush = ChatTheme.ReadableText(ChatTheme.Danger,ChatTheme.PanelBg);
                        password.Focus();
                        return;
                    }
                }
                if (SelectProfile(input.Text.Trim(), isStartup) is { } error)
                {
                    if (isStartup) ReleaseProfile();
                    if (adminMode) SetMode(false);
                    label.Text = error;
                    label.Foreground = ChatTheme.ReadableText(ChatTheme.Danger,ChatTheme.PanelBg);
                    input.Focus();
                    input.SelectAll();
                    return;
                }
                if (adminMode) isAdminAuthenticated = true;
                dialog.DialogResult = true;
            }

            okButton.Click += (_, _) => Commit();
            okButton.IsDefault = true;
            stack.Children.Add(okButton);
            stack.Children.Add(changeMode);
            root.Child = stack;
            dialog.Content = root;
            dialog.ShowDialog();
        }
        finally
        {
            askingName = false;
        }

        if (isStartup)
            return;

        RefreshProfileCard();
        ApplyAvatarToAllMyMessages();
        RefreshUsers();
        RefreshAllRoomMemberLists();
        _ = AnnouncePresenceAsync();
    }

    private void ChangeName_Click(object sender, RoutedEventArgs e) => AskUsername(isStartup: false);
}
