using System.Drawing;
using WinForms = System.Windows.Forms;

namespace Crypton.App.Services;

/// <summary>Sistem tepsisi simgesi ve menüsü (Göster, Kilitle, Tamamen çık).</summary>
public sealed class TrayIcon : IDisposable
{
    private readonly WinForms.NotifyIcon _icon;

    public TrayIcon(Action show, Action lockNow, Action exit)
    {
        Icon? ico = null;
        try { ico = Icon.ExtractAssociatedIcon(Environment.ProcessPath!); } catch { }
        _icon = new WinForms.NotifyIcon
        {
            Icon = ico ?? SystemIcons.Shield,
            Text = "CryptonPasswordManager",
            Visible = true,
            ContextMenuStrip = new WinForms.ContextMenuStrip(),
        };
        _icon.ContextMenuStrip.Items.Add("Göster", null, (_, _) => show());
        _icon.ContextMenuStrip.Items.Add("Kilitle (Ctrl+L)", null, (_, _) => lockNow());
        _icon.ContextMenuStrip.Items.Add(new WinForms.ToolStripSeparator());
        _icon.ContextMenuStrip.Items.Add("Tamamen çık", null, (_, _) => exit());
        _icon.DoubleClick += (_, _) => show();
    }

    public void SetStatus(string text)
    {
        var t = "CryptonPasswordManager – " + text;
        _icon.Text = t.Length > 127 ? t[..127] : t;
    }

    public void Balloon(string title, string text) =>
        _icon.ShowBalloonTip(5000, title, text, WinForms.ToolTipIcon.Info);

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
    }
}
