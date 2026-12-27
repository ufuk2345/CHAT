using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace AtolyeChat;

/// <summary>
/// Kullanıcı ayarları: tema kimliği, koyu/açık mod, özel tema renkleri,
/// satranç tahta ve taş seti. Dosya: &lt;uygulama klasörü&gt;\ayarlar.json
/// </summary>
public static class AppSettings
{
    public sealed class Data
    {
        public string ThemeId { get; set; } = "discord-gece";
        public bool Dark { get; set; } = true;
        public bool TourOffered { get; set; }
        public string? CustomAccent { get; set; }
        public string? CustomBackground { get; set; }
        public string ChessBoard { get; set; } = "walnut";
        public string ChessPieces { get; set; } = "neo_wood";
        public bool NotificationBalloon { get; set; } = true;
        public bool NotificationSound { get; set; } = true;
        public bool ShareTyping { get; set; } = true;
        public bool EnterSends { get; set; } = true;
        public string? ReactionIdentity { get; set; }
        public int ChatFontSize { get; set; } = 14;
        public int ChatSpacing { get; set; } = 1;
        public bool QuickMessageActions { get; set; } = true;
        public bool TranslucentPanels { get; set; } = true;
        public bool NotificationsEnabled { get; set; } = true;
        public bool CloseToTray { get; set; } = true;
        public bool BannerAmbience { get; set; } = true;
        public bool ReduceMotion { get; set; }
        public string AvatarPath { get; set; } = "";
        public bool ShareAvatar { get; set; }
        public bool SharePresetAvatar { get; set; } = true;
        public string AvatarEmoji { get; set; } = "";
        public string AvatarColor { get; set; } = "";
        public string DisplayName { get; set; } = "";
        public int AvatarFrame { get; set; }
        public int ProfileCardStyle { get; set; }
        public string ProfileCover { get; set; } = "";
        public bool AnimateCover { get; set; } = true;
        public bool TintCover { get; set; }
        public double CoverPosition { get; set; } = .5;
        public string DownloadFolder { get; set; } = "";
        public bool CopyNotes { get; set; }
        public bool AllowInvites { get; set; } = true;
        public bool AllowHelp { get; set; } = true;
        public int Quality { get; set; } = 1;
        public bool ShowPreviews { get; set; } = true;
        public List<string> HiddenChats { get; set; } = new();
        public bool ProtectHistory { get; set; }
        public bool KeepDrafts { get; set; }
        public Dictionary<string, string> Drafts { get; set; } = new();
        public List<string> MutedChats { get; set; } = new();
    }

    private static Data current = new();
    private static string filePath = "";

    public static Data Current => current;

    public static string FilePath => filePath;

    /// <summary>Ayarları diskten okur (hata olursa varsayılanlarla devam eder).</summary>
    public static void Load(string directory)
    {
        try
        {
            Directory.CreateDirectory(directory);
            current = new Data();
            filePath = Path.Combine(directory, "ayarlar.json");

            if (File.Exists(filePath))
            {
                var json = File.ReadAllText(filePath);
                var loaded = JsonSerializer.Deserialize<Data>(json);
                if (loaded != null)
                    current = loaded;
            }
        }
        catch
        {
            current = new Data();
        }
    }

    public static bool SaveFailed { get; private set; }

    internal static void WriteAtomic(string path, string content)
    {
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, content);
            File.Move(temp, path, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    public static void Save()
    {
        try
        {
            if (string.IsNullOrEmpty(filePath)) return;
            WriteAtomic(filePath, JsonSerializer.Serialize(current, new JsonSerializerOptions { WriteIndented = true }));
            SaveFailed = false;
        }
        catch { SaveFailed = true; }
    }
}
