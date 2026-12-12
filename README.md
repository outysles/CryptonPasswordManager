# CryptonPasswordManager

Kişisel kullanım için Windows x64 şifre yöneticisi (C#, WPF, MVVM, .NET 10 LTS).
Her bilgisayar kendi şifreli kasasını tutar; ağ bağlantısı, eşleştirme veya eşitleme yoktur.
Kullanım, içe aktarma, yedekleme ve güvenlik sınırları: [docs/KULLANIM.md](docs/KULLANIM.md).

## Mimari

```
src/Crypton.Core/              WPF'siz çekirdek (testlerle doğrulanır)
  Crypto/KdfParameters.cs      Argon2id (NSec/libsodium), ölçümle parametre seçimi, sınırlar, SecretBuffer
  Vault/VaultFile.cs           Sürümlü dosya biçimi, AES-256-GCM, AAD, atomik yazma
  Vault/VaultSession.cs        Açık kasa, kayıt, ana parola değişikliği
  Services/VaultService.cs     LocalVaultService (tek kayıt yolu, doğrulama, çöp kutusu, otomatik yedek)
  Storage/                     Yollar, ayarlar, şifreli yedek/geri yükleme
  Import/                      Bitwarden JSON/CSV, KeePass XML/CSV, CSV ayrıştırıcı, önizleme/yinelenen planlayıcı
  Security/SecurityLog.cs      Döndürülen olay günlüğü, hız sınırlayıcı
  Tools/PasswordTools.cs       Şifre üretici, zayıf/tekrar analizi, URL doğrulama, pano koruyucu
src/CryptonPasswordManager/    WPF uygulaması (EXE)
  Services/AppController.cs    Kasa yaşam döngüsü, kilitleme kuralları (Ctrl+L, hareketsizlik, Windows kilidi, uyku)
  ViewModels/, Views/          MVVM ekranları; Theme/Theme.xaml
tests/Crypton.Tests/           xUnit testleri (kasa, çöp kutusu, içe aktarma, pano, UI yardımcıları)
tools/                         Geliştirme için UI otomasyon yardımcıları
assets/                        logo.svg (vektörel kaynak), app.ico, make-icon.ps1
```

Tek dış bağımlılık: `NSec.Cryptography` 26.4.0 (libsodium 1.0.22 üzerinde Argon2id; etkin bakımda).
AES-GCM .NET'in yerleşik API'sidir. Telemetri veya analiz aracı yoktur.

## Derleme ve yayımlama

Gereken: .NET 10 SDK (yalnızca geliştirme makinesinde). Kullanıcı başına, yönetici yetkisiz kurulum:

```powershell
Invoke-WebRequest https://dot.net/v1/dotnet-install.ps1 -OutFile $env:TEMP\dotnet-install.ps1
& $env:TEMP\dotnet-install.ps1 -Channel 10.0 -InstallDir "$env:LOCALAPPDATA\Microsoft\dotnet"
$env:PATH = "$env:LOCALAPPDATA\Microsoft\dotnet;$env:PATH"
```

Test + tek EXE:

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

Çıktı: `dist/CryptonPasswordManager.exe` (+ `SHA256SUMS.txt`, `KULLANIM.md`).
Geliştirme sırasında ayrı veri klasörü için `CRYPTON_DATA_DIR` ortam değişkeni kullanılabilir.
