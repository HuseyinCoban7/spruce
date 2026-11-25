# PC Cleaner

Windows 11 için kişisel disk temizleme uygulaması: .NET 10 WPF + WebView2 kabuğu (`src/PcCleaner.App`),
iş mantığı (`src/PcCleaner.Core`), React/Vite arayüzü (`ui/`).

Disk haritası hiçbir şeyi kalıcı olarak silmez; seçilen öğeler yalnızca Geri Dönüşüm Kutusu'na gönderilir.
Korunan öğeler (Windows, geliştirici araçları, ortam değişkenleri, WSL diskleri, koruma listen) hiçbir yoldan silinemez.
Sürüm 1 yalnızca `C:\` sürücüsünü tarar.

## Gereksinimler

- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- [Node.js 22](https://nodejs.org/)
- [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/) (Windows 11'de genellikle yüklüdür)

## Derleme ve çalıştırma

```
npm --prefix ui ci
npm --prefix ui run build
dotnet run --project src/PcCleaner.App
```

`npm --prefix ui run build` arayüzü `src/PcCleaner.App/wwwroot` klasörüne derler. Bu klasör yoksa
`dotnet build` arayüzü otomatik derlemeyi dener (`npm --prefix ../../ui run build`); yine de bulunamazsa
uygulama boş pencere yerine bir uyarı gösterip kapanır.

Geliştirme sırasında (yalnızca Debug derlemesi) arayüz Vite geliştirme sunucusundan yüklenebilir:
`npm --prefix ui run dev` çalıştırıp `PCCLEANER_UI_URL=http://localhost:5173` ortam değişkenini ayarlayın.
Yalnızca `http://localhost:<port>` ve `http://127.0.0.1:<port>` kabul edilir.

## Ekranlar

- **Öneriler:** açılışta otomatik tarama başlar; tarama bitince temizlik önerileri üç kategoride listelenir (ayrıntılar aşağıda).
- **Disk haritası:** salt okunur panel. Dosya türü halkası, en büyük klasörler/dosyalar ve son açılma yaşı grafiği;
  klasörlere girilebilir, öğeler Explorer'da açılabilir veya koruma listesine eklenebilir. Silme düğmesi yoktur.
- **Ayarlar:** eski dosya eşiği (3/6/12/24 ay) ve koruma listesi (girdileri listeden çıkarma).

## Öneriler ekranı

Tarama bitince uygulama temizlenebilecek öğeleri üç kategoride sunar. Her kategoriyi "İncele" ile tek tek gözden geçirebilir,
seçimi değiştirebilir ve "Seçilenleri temizle" ile onay penceresinden sonra temizleyebilirsin.

| Kategori | Ne içerir | Temizlenince ne olur |
| --- | --- | --- |
| Kaldırılmış uygulama kalıntıları | AppData ve ProgramData altında, artık kurulu olmayan programlardan kalan klasörler | Geri Dönüşüm Kutusu'na gider |
| Geçici dosyalar ve önbellekler | Kullanıcı Temp klasörü ve `C:\Windows\Temp` (7 günden eski öğeler); npm, pip, Gradle, Maven önbellekleri | Kalıcı silinir (geçici dosyalar ve yeniden indirilebilir önbellekler) |
| Uzun süredir açılmamış büyük dosyalar | 100 MB üstü, uzun süredir açılmamış dosyalar; hiçbiri önceden seçili gelmez | Geri Dönüşüm Kutusu'na gider |

- Kesin olmayan eşleşmeler "Şüpheli" etiketiyle gelir ve önceden seçili olmaz. Kişisel klasörlerdeki öğeler ayrıca onay ister.
- Geri Dönüşüm Kutusu'na sığmayacak kadar büyük öğeler temizlenmez; Explorer'da açıp kendin silebilirsin.
- Temizlik sırasında her öğe yeniden denetlenir; arada kullanılmış ya da değişmiş öğeler atlanır ve sonuç kartında listelenir.
- Geri Dönüşüm Kutusu satırı kutudaki toplamı gösterir (öneri toplamına dahil değildir) ve "Boşalt" ile kutuyu kalıcı olarak boşaltır.
  Kalıntılar ve eski dosyaların yeri ancak kutu boşaltılınca tamamen açılır.

**Asla önerilmeyenler:** korunan ve sistem klasörleri (koruma listen dahil), projeler (`.git`, `package.json`, `*.sln` gibi
işaretçisi olan klasörler), son 30 günde kullanılan öğeler; ayrıca OneDrive klasörleri, sanal makine diskleri,
e-posta arşivleri ve oyun kütüphaneleri.

Notlar:

- Kullanıcı profil klasörünün kendisinde (`C:\Users\<ad>`) bir `.git` bulunsa bile bu, profil altındaki önerileri engellemez;
  proje işaretçisi yalnızca daha derindeki klasörlerde sayılır (karar R14).
- `C:\Windows\Temp` yalnızca yönetici olarak çalışırken listelenir ve temizlenir (karar R23). Yönetici olmadan satır
  "Yönetici gerekir" etiketiyle, boyutu bilinmeden görünür; seçilemez ve hiçbir toplama girmez. Temizlemek için uygulamayı
  yönetici olarak yeniden başlatın ("Hızlı tarama" ya da İncele panelindeki "Yönetici olarak yeniden başlat").
  Yalnızca 7 günden eski öğeler önerilir; proje işaretçisi taşıyanlar, kullanımdaki dosyalar ve Windows'un bir sonraki
  açılışta taşıyacağı / değiştireceği dosyalar (`PendingFileRenameOperations`) atlanır; bu liste okunamazsa hiçbir şey
  önerilmez. Silme, bağlantıları izlemeyen tutamaç tabanlı yoldan yapılır (R11); yöneticinin de silemediği dosyalar
  (ör. TrustedInstaller'a ait) atlanır. Bu öğeler Geri Dönüşüm Kutusu'na gitmez ve kutu bütçesinden düşmez. Disk haritası
  ve diğer kategoriler `C:\Windows\Temp` klasörünü korumalı saymaya devam eder.
- Uçtan uca doğrulama gerçek uygulamada, yalnızca bu iş için oluşturulmuş bir test klasörüyle yapıldı: kalıntı olarak bulundu,
  temizlenince diskten kalktı ve Geri Dönüşüm Kutusu'nda göründü.

## Uygulama ikonu

İkon kaynakları `assets/icon/` altındadır. Yeniden üretmek için:

```
npm --prefix ui run icon
```

## Testler

```
dotnet test
npm --prefix ui test
```

Yönetici yetkisi gerektiren testler (MFT tarayıcısı) normal terminalde atlanır; çalıştırmak için
yönetici olarak açılmış bir terminalde `dotnet test` çalıştırın.

## İlk yönetici çalıştırması kontrol listesi

1. Uygulamayı açın ve "Yönetici olarak yeniden başlat" düğmesine basın; UAC isteğini onaylayın.
2. Yeniden açılan pencerede yönetici uyarı bandı görünmemeli.
3. Taramayı başlatın: özet satırı "Hızlı tarama (MFT)" demeli ve tarama 30 saniyeden kısa sürmeli.
4. Taranan toplam boyut, `C:` sürücüsünün kullanılan alanının ±%5'i içinde olmalı.
5. Korunmayan bir klasörde küçük bir test dosyası oluşturun, yeniden tarayın ve yönetici olarak çalışırken
   Geri Dönüşüm Kutusu'na gönderin; dosyanın Geri Dönüşüm Kutusu'nda göründüğünü doğrulayın.
