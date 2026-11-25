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

- **Öneriler:** açılışta otomatik tarama başlar; ilerleme ve sonuç özeti gösterilir. Temizlik önerileri henüz yok (yer tutucu).
- **Disk haritası:** salt okunur panel. Dosya türü halkası, en büyük klasörler/dosyalar ve son açılma yaşı grafiği;
  klasörlere girilebilir, öğeler Explorer'da açılabilir veya koruma listesine eklenebilir. Silme düğmesi yoktur.
- **Ayarlar:** eski dosya eşiği (3/6/12/24 ay) ve koruma listesi (girdileri listeden çıkarma).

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
