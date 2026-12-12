# CryptonPasswordManager – Kullanım ve güvenlik notları

Kişisel kullanım için geliştirilmiş, Windows x64 üzerinde çalışan bir şifre yöneticisi.
**Her bilgisayar kendi kasasını tutar**; cihazlar arasında eşleştirme, ağ bağlantısı veya eşitleme yoktur.
Uygulama internete bağlanmaz ve ağ portu açmaz.

Bağımsız bir güvenlik denetiminden **geçmemiştir**. "Kırılamaz" değildir; incelenmiş
algoritmalar (Argon2id, AES-256-GCM) ve bakımı yapılan kütüphaneler kullanır.

---

## 1. Dağıtım

- `CryptonPasswordManager.exe` tek dosyadır, kendi .NET çalışma zamanını içerir (self-contained, Windows x64).
  Ayrıca .NET veya geliştirme aracı kurmanız gerekmez. Yönetici yetkisi istemez.
- Veriler EXE'den ayrı, o Windows kullanıcısının klasöründe tutulur: `%APPDATA%\CryptonPasswordManager\`
  - `vault.cpv` – şifreli kasa
  - `vault.cpv.prev` – bir önceki kayıtlı sürüm (şifreli)
  - `backups\` – döndürülen şifreli otomatik yedekler
  - `settings.json` – hassas olmayan ayarlar
  - `security.log` – güvenlik olayları (boyut sınırlı, döndürülür)
- Tek dosyalı EXE açılışta yerel bileşenlerini (WPF, libsodium) `%TEMP%\.net\` altına çıkarır; bu normaldir.
- Windows SmartScreen imzasız EXE için uyarı gösterebilir ("Daha fazla bilgi → Yine de çalıştır").
  EXE'nin bütünlüğünü `SHA256SUMS.txt` ile karşılaştırabilirsiniz.

## 2. İlk kurulum (her bilgisayarda ayrı)

1. EXE'yi çalıştırın.
2. Uyarıyı okuyun: ana parola kaybolursa kurtarma yolu, arka kapı veya kurtarma anahtarı **yoktur**.
3. En az 10 karakterlik (tercihen birkaç kelimelik) bir ana parola girin → **Kasayı oluştur**.
   Argon2id parametreleri o bilgisayarda ölçülerek seçilir (hedef ≈ 0,8 sn, 64–256 MiB bellek).
4. **Yedekleme → Farklı konuma kaydet…** ile başka bir diske/USB'ye ilk yedeği hemen alın.

Her bilgisayarın kasası bağımsızdır; birinde yapılan değişiklik diğerine yansımaz.

### Kasayı başka bir bilgisayara taşımak/kopyalamak

1. Kaynak bilgisayarda **Yedekleme → Farklı konuma kaydet…** ile şifreli yedek alın (ör. USB'ye).
2. Hedef bilgisayarda CryptonPasswordManager'ı kurup bir kasa oluşturun, ardından
   **Yedekleme → Dosyadan geri yükle…** ile o dosyayı seçin ve **yedeğin ana parolasını** girin.
3. Hedef bilgisayardaki mevcut kasa, geri yüklemeden önce otomatik yedeklenir ve sonra yedekteki kasayla **değiştirilir**
   (birleştirme yapılmaz).

## 3. Günlük kullanım

- Klasörler (alt klasörler dahil): oluştur, yeniden adlandır, sil. İçinde kayıt/alt klasör bulunan klasörü silmek
  için onay kutusuyla açık onay gerekir.
- Kayıtlar: başlık, kullanıcı adı/e-posta, şifre, birden fazla URL, notlar, etiketler, favori, oluşturulma/değiştirilme tarihi.
- Zorunlu alanlar boş bırakılırsa alanın altında hata mesajı çıkar, kenarlık kırmızı olur ve alan kısa süre titrer.
- Arama yalnızca bellekte, kasa açıkken çalışır (başlık, kullanıcı adı, URL, etiket, not ve klasör adı). Arama indeksi diske yazılmaz.
- Şifre varsayılan olarak gizlidir; **Göster** ile ayarlanan süre (varsayılan 10 sn) boyunca görünür.
- Kopyalama: pano 20 sn sonra (ayarlanabilir) **yalnızca hâlâ uygulamanın koyduğu içeriği taşıyorsa** temizlenir;
  sonradan kopyaladığınız içerik silinmez. Kilitlenme/çıkışta da aynı kural uygulanır.
- Şifre üretici: kriptografik rastgele sayı üreticisi, 8–64 uzunluk, karakter grupları, karışan karakterleri çıkarma.
- Şifre Sağlığı: zayıf ve tekrar kullanılan şifreler yalnızca bu bilgisayarda değerlendirilir, dışarıya veri gönderilmez.
- Kısayollar: **Ctrl+L** kilitle, **Ctrl+F** ara, **Ctrl+N** yeni kayıt.
- Hareketsizlik kilidi (varsayılan 5 dk), Windows kilidi/oturum kapatma ve uykuda otomatik kilit.
- Pencereyi kapatınca: ilk seferde sorar (Tepsiye küçült / Tamamen çık). Tepsi menüsünde **Göster / Kilitle / Tamamen çık** vardır.
- URL'ler otomatik ziyaret edilmez, favicon/önizleme indirilmez. Tıklayınca yalnızca doğrulanmış http/https
  bağlantıları varsayılan tarayıcıda açılır; `javascript:`, `file:`, `ms-*:` vb. reddedilir.

## 4. Çöp kutusu

- Silinen kayıtlar ve klasörler (alt klasörleri ve içerikleriyle) **30 gün** boyunca şifreli kasanın içinde, **Çöp Kutusu**
  sekmesinde tutulur. Aynı silme işleminde silinenler tek satırdır ve birlikte geri getirilir.
- Üst klasörü hâlâ çöp kutusunda olan bir öğe geri getirilirse en üst düzeye ("Klasörsüz") gelir.
- 30 günü dolan öğeler, kasa açılışında ve sonraki kayıtlarda otomatik olarak kalıcı silinir.
- **Seçileni kalıcı sil** ve **Çöp kutusunu boşalt** ile hemen kalıcı silebilirsiniz (onay kutusuyla açık onay gerekir).
- Silme, geri getirme ve kalıcı silme işlemleri Güvenlik ekranında özet olarak listelenir. Güvenlik günlüğü düz metin bir dosya
  olduğu için kayıt/klasör adları oraya yazılmaz; günlükteki **"Silme no"** ile Çöp Kutusu'ndaki satır eşleştirilebilir.
- Kalıcı silinen bir öğe, ancak o öğeyi içeren eski bir yedekten geri yüklenerek dönebilir.

## 5. Desteklenen içe aktarma biçimleri

| Biçim | Durum |
|---|---|
| Bitwarden JSON (şifrelenmemiş) | Destekleniyor |
| Bitwarden CSV | Destekleniyor |
| KeePass 2 XML | Destekleniyor |
| KeePass CSV (KeePass 2.x, KeePassXC, KeePass 1.x sütunları) | Destekleniyor, sütun eşleme ekranıyla |
| Şifreli Bitwarden JSON | **Desteklenmiyor** (açık hata mesajı verir) |
| KeePass `.kdbx` | **Desteklenmiyor** (önce KeePass'ten XML olarak dışa aktarın) |
| Dosya ekleri, passkey'ler, şifre geçmişi, Bitwarden kart/kimlik/SSH kayıtları | Aktarılmaz, önizlemede **raporlanır** |

- Klasör hiyerarşisi (Bitwarden `A/B` klasör adları, KeePass grupları), başlık, kullanıcı adı, şifre,
  birden fazla URL, notlar, etiketler, favori ve tarih bilgileri formatın izin verdiği ölçüde korunur.
- Özel alanlar ve TOTP anahtarları kaybolmasın diye **notlara** eklenir ve raporlanır.
- KeePass Geri Dönüşüm Kutusu'ndaki kayıtlar aktarılmaz ve raporlanır.
- UTF-8 (BOM'lu/BOM'suz), UTF-16, gerektiğinde Windows-1254; çok satırlı alanlar, tırnaklar, `,` `;` ve sekme ayırıcıları desteklenir.
- XML'de DTD ve harici varlık çözümleme kapalıdır (XXE/varlık bombası reddedilir).
- Sınırlar: dosya ≤ 50 MB, ≤ 50.000 kayıt, alan ≤ 100.000 karakter.
- Önizleme: eklenecek kayıt/klasör sayısı, yinelenenler (aynı klasör + başlık + kullanıcı adı), uyarılar ve hatalar
  gösterilir; **şifreler gösterilmez**. Yinelenenler için: atla / ayrı kayıt oluştur / açık onayla güncelle.
- İçe aktarmadan önce otomatik şifreli yedek alınır; işlem tek seferde atomik kaydedilir, hata olursa kasa değişmez.
- **Kaynak dosya şifrelerinizi açık metin içerir.** Uygulama bu dosyayı kopyalamaz ve silmez.
  İşiniz bitince kendiniz silin. SSD'lerde silinen verinin kesin olarak yok edildiği garanti edilemez.

## 6. Yedekleme ve geri yükleme

- **Otomatik:** Kayıt sırasında (varsayılan en fazla 6 saatte bir), ayrıca içe aktarma, geri yükleme ve
  ana parola değişikliğinden önce `backups\` klasörüne şifreli kopya alınır; türüne göre en yeni 10 tanesi tutulur.
- **Manuel:** Yedekleme → **Farklı konuma kaydet…** (ör. USB bellek). Kopya yazıldıktan sonra doğrulanır.
- **Geri yükleme:** Yedekleme → **Dosyadan geri yükle…** veya listeden seçip **Seçili yedeği geri yükle…**
  1. Yedeğin **alındığı andaki** ana parolası sorulur; yedek tamamen çözülerek doğrulanır.
  2. Doğrulanamazsa (yanlış parola, bozuk/eksik dosya) mevcut kasaya **dokunulmaz**.
  3. Doğrulanırsa mevcut kasanın yedeği alınır, sonra geri yüklenir ve kasa kilitlenir.
  4. Kasayı yedeğin ana parolasıyla açın.
- **Önemli:** Ana parolayı değiştirmek eski yedekleri ve önceden kopyalanmış kasa dosyalarını **geçersiz kılmaz**;
  onlar eski parolayla açılmaya devam eder. Eski parolanın ele geçtiğinden şüpheleniyorsanız eski yedekleri silin.

## 7. Ana parola değiştirme

Ayarlar → Ana parolayı değiştir. Değişiklikten önce otomatik yedek (`prepassword`) alınır. Yeni salt ve yeni veri anahtarı
üretilir, Argon2id yeniden ölçülür. Eski yedekler ve kopyalar eski parolayla açılmaya devam eder (bkz. bölüm 6).

## 8. Kasa tasarımı (denetlenebilir özet)

- Tüm kasa içeriği (klasör adları, başlıklar, kullanıcı adları, şifreler, URL'ler, notlar, etiketler, çöp kutusu)
  tek bir JSON belgesi olarak **AES-256-GCM** ile şifrelenir.
- Kasa başına rastgele **256 bit veri anahtarı**; bu anahtar, ana paroladan **Argon2id** (libsodium, NSec.Cryptography 26.4.0)
  ile türetilen anahtarla AES-256-GCM kullanılarak sarmalanır. Salt kasa başına 128 bit kriptografik rastgeledir.
- Dosya biçimi sürümlüdür (`CRYPTNV1`, sürüm 1). Sürüm, KDF kimliği, Argon2id parametreleri, salt ve nonce'lar
  ek doğrulanmış veri (AAD) olarak hem anahtar sarmalamaya hem içerik şifrelemesine bağlıdır.
- Dosyadan okunan Argon2id parametreleri sınırlanır: bellek 19 MiB–1 GiB, geçiş 2–20, paralellik 1. Sınır dışı dosya reddedilir.
- **Nonce'lar:** Her kayıtta 96 bit yeni kriptografik rastgele nonce. NIST SP 800-38D'ye göre rastgele nonce ile aynı anahtar
  en fazla 2³² kez kullanılmalıdır; kişisel kullanımda bu sınıra pratikte ulaşılmaz. Ana parola değişikliğinde yeni veri anahtarı üretilir.
- Kimlik doğrulama etiketi hatasında hiçbir kısmi içerik gösterilmez ("bütünlük doğrulaması başarısız").
- Kayıt: önce `vault.cpv.tmp` dosyasına yazılır, diske boşaltılır, geri okunup çözülerek doğrulanır, sonra `File.Replace` ile
  atomik değiştirilir; önceki sürüm `vault.cpv.prev` olarak kalır. Herhangi bir adımda hata olursa mevcut kasa korunur.
- Ana parola diske yazılmaz, loglanmaz; `string`'e çevrilmeden sabitlenmiş tamponda işlenir ve hemen sıfırlanır.

## 9. Güvenlik sınırları (lütfen okuyun)

- **Yönetilen bellek:** Veri anahtarı ve parola tamponları sabitlenmiş dizilerde tutulup kilitlenince sıfırlanır. Ancak açık kasadaki
  kayıtlar (şifreler dahil) .NET `string` nesneleridir; çöp toplayıcı bunları kopyalayabilir ve kesin olarak silinmeleri garanti edilemez.
- **Pano:** Hassas içerik Windows'un desteklediği biçimlerle pano geçmişi ve bulut panosu dışında tutulmaya çalışılır
  (`ExcludeClipboardContentFromMonitorProcessing`, `CanIncludeInClipboardHistory=0`, `CanUploadToCloudClipboard=0`).
  Başka bir programın panoyu temizlenmeden önce okumasını **engelleyemez**.
- **Yerel tehditler:** Aynı Windows hesabında çalışan veya yönetici yetkili zararlı yazılım; tuş kaydı, ekran görüntüsü, bellek okuma
  gibi saldırılar yapabilir. Bu uygulama bunlara karşı koruma **sağlamaz** ve bu tür girişimleri güvenilir biçimde **tespit edemez**.
- **Güvenlik günlüğü:** Yalnızca uygulamanın gerçekten gözlemlediği olayları kaydeder (kasa açma denemeleri, kilitleme, bütünlük hataları,
  parola değişikliği, çöp kutusu, içe aktarma/yedekleme/geri yükleme). Yerel yönetici veya aynı hesaptaki bir program tarafından değiştirilebilir.
- **Hız sınırı:** Başarısız kasa açma denemeleri yavaşlatılır (5 hatada 30 sn bekleme). Veri hiçbir koşulda otomatik silinmez.
  Çalınmış bir kasa dosyasına karşı asıl koruma Argon2id'dir.
