using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using WinForms = System.Windows.Forms;

namespace AtolyeChat;

public partial class MainWindow
{
    private WinForms.NotifyIcon? trayIcon;
    private WinForms.ContextMenuStrip? trayMenu;
    private WinForms.ToolStripMenuItem? trayShowItem;
    private WinForms.ToolStripMenuItem? trayExitItem;
    private WinForms.ToolStripMenuItem? trayBalloonItem;
    private bool isExiting;
    private Action? updateTrayLabel;

    private void InitializeTray()
    {
        trayMenu = new WinForms.ContextMenuStrip();

        trayShowItem = new WinForms.ToolStripMenuItem("Göster");
        trayShowItem.Click += (_, _) => ShowWindow();

        trayExitItem = new WinForms.ToolStripMenuItem("Çıkış");
        trayExitItem.Click += (_, _) => ExitApplication();

        trayMenu.Items.Add(trayShowItem);
        trayMenu.Items.Add(new WinForms.ToolStripSeparator());

        trayBalloonItem = new WinForms.ToolStripMenuItem("Bildirim Balonu")
        {
            CheckOnClick = true,
            Checked = AppSettings.Current.NotificationBalloon
        };
        trayBalloonItem.Click += (_, _) =>
        {
            if (trayBalloonItem != null)
                AppSettings.Current.NotificationBalloon = trayBalloonItem.Checked;
            AppSettings.Save();
        };
        trayMenu.Items.Add(trayBalloonItem);

        trayMenu.Items.Add(new WinForms.ToolStripSeparator());
        trayMenu.Items.Add(trayExitItem);

        trayIcon = new WinForms.NotifyIcon
        {
            ContextMenuStrip = trayMenu,
            Text = TrayLabel(),
            Visible = true
        };

        string? iconPath = TrayIconPath();
        if (iconPath != null)
        {
            try
            {
                trayIcon.Icon = new System.Drawing.Icon(iconPath);
            }
            catch { }
        }

        if (trayIcon.Icon == null)
            trayIcon.Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? System.Drawing.SystemIcons.Application;
        updateTrayLabel = () =>
        {
            if (trayIcon != null && trayIcon.Text != TrayLabel()) trayIcon.Text = TrayLabel();
        };
        trayIcon.DoubleClick += (_, _) => ShowWindow();
        trayIcon.BalloonTipClicked += (_, _) => ShowWindow();

        // Pencere herhangi bir yoldan gerçekten kapanırsa tepsi ikonunu da temizle.
        App.Current.Exit += (_, _) => CleanupTray();
    }

    private static string? TrayIconPath()
    {
        foreach (var path in new[]
        {
            Path.Combine(AppContext.BaseDirectory, "CHAT.ico"),
            Path.Combine(DataRoot, "CHAT.ico")
        })
        {
            if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
                return path;
        }

        return null;
    }

    private WindowState previousState;
    private void ShowWindow()
    {
        ShowInTaskbar = true;
        Show();
        WindowState = previousState;
        Activate();
        Topmost = true;
        Topmost = false;
    }

    private void HideToTray()
    {
        previousState = WindowState == WindowState.Maximized ? WindowState.Maximized : WindowState.Normal;
        ShowInTaskbar = false;
        Hide();
    }

    private string TrayLabel()
    {
        var label = "CHAT · " + username;
        return label.Length <= 63 ? label : label[..60] + "…";
    }

    private void ExitApplication()
    {
        if (isExiting) return;
        isExiting = true;
        _ = ExitAsync();
    }

    private bool ShowTrayBalloon(string title, string text, int timeoutMs)
    {
        try
        {
            if (!AppSettings.Current.NotificationBalloon || trayIcon?.Icon == null || !trayIcon.Visible)
                return false;
            trayIcon.ShowBalloonTip(timeoutMs, title, text, WinForms.ToolTipIcon.Info);
            return true;
        }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); return false; }
    }

    private async Task ExitAsync()
    {
        await Task.Yield();
        try
        {

            _ownedRoomsNotifiedOnClose = true;
            await CloseOwnedRoomsOnExitAsync();
        }
        catch { }

        StopNetwork();
        Dispatcher.Invoke(() => Close());
    }

    private void CleanupTray()
    {
        try
        {
            if (trayIcon != null)
            {
                trayIcon.Visible = false;
                trayIcon.Dispose();
            }
            trayMenu?.Dispose();
        }
        catch { }

        updateTrayLabel = null;
        trayIcon = null;
        trayMenu = null;
        trayShowItem = null;
        trayExitItem = null;
    }
}
