using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using Crypton.Core.Tools;

namespace Crypton.App.Services;

/// <summary>
/// Windows panosu. Hassas metin, Windows'un desteklediği biçimlerle pano geçmişine ve
/// cihazlar arası (bulut) panoya dahil edilmemesi için işaretlenir. Bu işaretler, panoyu
/// izleyen başka programların içeriği okumasını engellemez.
/// </summary>
public sealed class WpfClipboardBackend : IClipboardBackend
{
    [DllImport("user32.dll")]
    private static extern uint GetClipboardSequenceNumber();

    public uint SequenceNumber => GetClipboardSequenceNumber();

    public void SetSensitiveText(string text)
    {
        var data = new DataObject();
        data.SetData(DataFormats.UnicodeText, text);
        data.SetData("ExcludeClipboardContentFromMonitorProcessing", new MemoryStream(new byte[] { 0, 0, 0, 0 }));
        data.SetData("CanIncludeInClipboardHistory", new MemoryStream(BitConverter.GetBytes(0)));
        data.SetData("CanUploadToCloudClipboard", new MemoryStream(BitConverter.GetBytes(0)));
        Retry(() => Clipboard.SetDataObject(data, copy: true));
    }

    public void Clear() => Retry(Clipboard.Clear);

    private static void Retry(Action a)
    {
        for (var i = 0; ; i++)
        {
            try { a(); return; }
            catch (COMException) when (i < 5) { Thread.Sleep(50); }
        }
    }
}
