<p align="center">
  <img src="docs/readme-hero.png" alt="Crypton Password Manager" width="100%">
</p>

# Crypton Password Manager

> Yerel, çevrimdışı Windows şifre kasası

Crypton Password Manager, her bilgisayarda kendi şifreli kasasını tutan yerel bir şifre yöneticisidir. Ağ, eşitleme ve telemetri yoktur; kasa Argon2id ile türetilen anahtar ve AES-256-GCM ile korunur.

## Öne çıkanlar

- **Argon2id (libsodium)** cihaz ölçümüyle kalibre edilir; **AES-256-GCM** ile anahtar sarmalama ve içerik şifreleme, başlık AAD ile bağlı
- **Kilitleme:** Ctrl+L, hareketsizlik, Windows kilidi / oturum değişimi, uyku; kasa açmada hız sınırı
- **İçe aktarma:** Bitwarden JSON/CSV, KeePass XML/CSV; önizleme ve yinelenen kayıt planlama, XXE kapalı
- **Şifre üretici** (CSPRNG) ve zayıf / tekrar kullanılan şifre analizi
- **Pano koruması,** 30 günlük çöp kutusu, şifreli ve doğrulamalı yedek / geri yükleme
- **Güvenlik günlüğü:** açma denemeleri, kilitleme, içe aktarma, yedek olayları

## Güvenlik ve sınırlar

- Kaynakta ağ kodu yok; eşitleme ve telemetri yok
- Ana parola kaybında kurtarma yoktur
- Açık kasadaki veriler bellekte bulunur; yerel kötü amaçlı yazılıma (keylogger vb.) karşı koruma sağlamaz
- Bağımsız güvenlik denetiminden geçmemiştir

## Hızlı başlangıç

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
# → dist\CryptonPasswordManager.exe
```

Derleme için .NET 10 SDK gerekir. Ayrıntılı kullanım: [docs/KULLANIM.md](docs/KULLANIM.md)

## Not

Kişisel ve kurumsal kullanım içindir. Verileriniz bilgisayarınızda kalır.

---

<sub>.NET 10 · WPF · tek EXE · Crypton araç ailesinin bir parçasıdır.</sub>
