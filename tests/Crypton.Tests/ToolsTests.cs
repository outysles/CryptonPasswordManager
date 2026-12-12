using Crypton.App.Services;
using Crypton.Core.Model;
using Crypton.Core.Security;
using Crypton.Core.Tools;

namespace Crypton.Tests;

public class ToolsTests
{
    [Fact]
    public void Generator_RespectsLengthAndGroups()
    {
        for (var i = 0; i < 200; i++)
        {
            var p = PasswordGenerator.Generate(new GeneratorOptions { Length = 12, Symbols = false });
            Assert.Equal(12, p.Length);
            Assert.Contains(p, char.IsLower);
            Assert.Contains(p, char.IsUpper);
            Assert.Contains(p, char.IsDigit);
            Assert.DoesNotContain(p, c => !char.IsLetterOrDigit(c));
            Assert.DoesNotContain(p, c => "Il1O0o".Contains(c));
        }
        Assert.Throws<CryptonException>(() => PasswordGenerator.Generate(new GeneratorOptions { Lowercase = false, Uppercase = false, Digits = false, Symbols = false }));
        Assert.Equal(64, PasswordGenerator.Generate(new GeneratorOptions { Length = 64 }).Length);
    }

    [Fact]
    public void Analyzer_FindsWeakAndReused()
    {
        Assert.Equal(PasswordStrength.VeryWeak, PasswordAnalyzer.Evaluate("123456"));
        Assert.Equal(PasswordStrength.VeryWeak, PasswordAnalyzer.Evaluate("galatasaray"));
        Assert.Equal(PasswordStrength.Strong, PasswordAnalyzer.Evaluate("kR7#vQ2!mX9@pL4$"));
        var findings = PasswordAnalyzer.Audit(new[]
        {
            new VaultEntry { Title = "A", Password = "Ayni-Sifre-Ornek-99!" },
            new VaultEntry { Title = "B", Password = "Ayni-Sifre-Ornek-99!" },
            new VaultEntry { Title = "C", Password = "abc" },
        });
        Assert.Equal(2, findings.Count(f => f.Problem.StartsWith("Aynı")));
        Assert.Contains(findings, f => f.Title == "C");
    }

    [Theory]
    [InlineData("https://ornek.example/giris", true)]
    [InlineData("http://192.168.1.1:8080/", true)]
    [InlineData("ornek.example", true)]
    [InlineData("ornek.example:8443/yol", true)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("JAVASCRIPT:alert(1)", false)]
    [InlineData("file:///C:/Windows/System32/calc.exe", false)]
    [InlineData("ms-settings:privacy", false)]
    [InlineData("\\\\sunucu\\pay", false)]
    [InlineData("cmd.exe /c calc", false)]
    [InlineData("ftp://ornek.example", false)]
    [InlineData("data:text/html,<script>", false)]
    [InlineData("", false)]
    public void Url_OnlyHttpHttpsAccepted(string input, bool ok)
    {
        Assert.Equal(ok, UrlSafety.TryGetSafeUri(input, out var u));
        if (ok) Assert.True(u!.Scheme is "http" or "https");
    }

    private sealed class FakeClipboard : IClipboardBackend
    {
        public uint SequenceNumber { get; private set; } = 1;
        public string? Text;
        public void SetSensitiveText(string text) { Text = text; SequenceNumber++; }
        public void Clear() { Text = null; SequenceNumber++; }
        public void UserCopies(string t) { Text = t; SequenceNumber++; }
    }

    [Fact]
    public void Clipboard_ClearsOwnContent_ButNotLaterUserContent_Fake()
    {
        var cb = new FakeClipboard();
        using var g = new ClipboardGuard(cb);
        g.CopySensitive("ornek-sifre", TimeSpan.FromMilliseconds(150));
        Thread.Sleep(400);
        Assert.Null(cb.Text);

        g.CopySensitive("ornek-sifre", TimeSpan.FromMilliseconds(150));
        cb.UserCopies("kullanıcının kopyaladığı");
        Thread.Sleep(400);
        Assert.Equal("kullanıcının kopyaladığı", cb.Text);
    }

    [Fact]
    public void Clipboard_RealWindowsClipboard_LaterContentNotWiped()
    {
        Exception? failure = null;
        var t = new Thread(() =>
        {
            try
            {
                var backend = new WpfClipboardBackend();
                var g = new ClipboardGuard(backend, a => a());
                g.CopySensitive("ornek-sifre-test", TimeSpan.FromHours(1));
                Assert.Equal("ornek-sifre-test", System.Windows.Clipboard.GetText());
                var fmts = System.Windows.Clipboard.GetDataObject()!.GetFormats();
                Assert.Contains("CanIncludeInClipboardHistory", fmts);
                Assert.Contains("CanUploadToCloudClipboard", fmts);
                g.ClearIfOwned();
                Assert.False(System.Windows.Clipboard.ContainsText());

                g.CopySensitive("ornek-sifre-test", TimeSpan.FromHours(1));
                System.Windows.Clipboard.SetText("sonradan kopyalanan içerik");
                g.ClearIfOwned();
                Assert.Equal("sonradan kopyalanan içerik", System.Windows.Clipboard.GetText());
                System.Windows.Clipboard.Clear();
            }
            catch (Exception ex) { failure = ex; }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        if (failure != null) throw new Exception("Pano testi başarısız", failure);
    }

    [Fact]
    public void SecurityLog_RotatesAndReads()
    {
        using var dir = new TempDir();
        var log = new SecurityLog(dir.File("security.log"), maxBytes: 2000, keepFiles: 3);
        for (var i = 0; i < 100; i++) log.Write(SecurityEventType.UnlockFailed, false, "deneme " + i);
        Assert.True(new FileInfo(dir.File("security.log")).Length < 2500);
        Assert.False(File.Exists(dir.File("security.log.3")));
        var all = log.ReadAll();
        Assert.Equal("deneme 99", all[0].Detail);
    }

    [Fact]
    public void RateLimiter_BlocksAfterFailures_WithoutDeletingAnything()
    {
        var now = DateTime.UtcNow;
        var rl = new RateLimiter(3, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(2)) { Clock = () => now };
        rl.RecordFailure("ip");
        rl.RecordFailure("ip");
        Assert.False(rl.IsBlocked("ip", out _));
        rl.RecordFailure("ip");
        Assert.True(rl.IsBlocked("ip", out _));
        now = now.AddMinutes(3);
        Assert.False(rl.IsBlocked("ip", out _));
    }
}
