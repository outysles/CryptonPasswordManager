# Crypton Password Manager

> Yerel, çevrimdışı Windows şifre kasası — Argon2id + AES-256-GCM, eşitleme yok, telemetri yok.

![Crypton Password Manager](docs/hero.jpg)

Her bilgisayar kendi şifreli kasasını tutar. Bitwarden / KeePass içe aktarma, çöp kutusu, otomatik yedek, pano koruması. WPF / MVVM / .NET 10 LTS, tek EXE.

## Öne çıkanlar

- Argon2id (NSec/libsodium) + AES-256-GCM kasa
- Kilitleme: Ctrl+L, hareketsizlik, Windows kilidi, uyku
- İçe aktarma: Bitwarden JSON/CSV, KeePass XML/CSV
- Şifre üretici, zayıf/tekrar analizi
- Ağ yok, telemetri yok

## Hızlı başlangıç

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
# → dist\CryptonPasswordManager.exe
```

Kullanım ve güvenlik sınırları: [docs/KULLANIM.md](docs/KULLANIM.md)
