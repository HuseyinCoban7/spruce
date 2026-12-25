# Spruce

_Eski adı: PC Cleaner._

Windows 10 (sürüm 2004 ve sonrası, 64 bit) ve Windows 11 için kişisel disk temizleme uygulaması: .NET 10 WPF + WebView2 kabuğu (`src/PcCleaner.App`),
iş mantığı (`src/PcCleaner.Core`), React/Vite arayüzü (`ui/`).

Disk haritası hiçbir şeyi kalıcı olarak silmez; seçilen öğeler yalnızca Geri Dönüşüm Kutusu'na gönderilir.
Korunan öğeler (Windows, geliştirici araçları, ortam değişkenleri, WSL diskleri, koruma listen) hiçbir yoldan silinemez.
Sürüm 1 yalnızca `C:\` sürücüsünü tarar.

## Uyarı

Spruce kişisel bir projedir ve olduğu gibi, hiçbir garanti olmadan sunulur. Disk temizliği veri kaybına yol açabilir:
her temizlikten önce listeyi gözden geçirin ve önemli dosyalarınızın yedeğini alın. Kullanım sorumluluğu size aittir.

Setup dosyası kod imzası taşımaz; ilk kurulumda Windows SmartScreen uyarı verebilir (**Ek bilgi → Yine de çalıştır**).
İndirdiğiniz dosyanın değiştirilmediğini, sürüm notlarındaki SHA-256 değeriyle karşılaştırarak doğrulayabilirsiniz:
`Get-FileHash .\Spruce-Setup-1.1.0.exe`

## Gereksinimler

- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- [Node.js 22](https://nodejs.org/)
- [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/) (Windows 11'de hazır gelir, Windows 10'da çoğunlukla yüklüdür)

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

## Kurulum

Spruce tek bir setup dosyasıyla bilgisayara kurulur: `C:\Program Files\Spruce`. Kurulum ve kaldırma bir kez yönetici
izni (UAC) ister; program her zamanki gibi UAC istemeden, kendi hesabınızın yetkisiyle açılır. Program klasörünü yalnız
yöneticiler değiştirebildiği için "Yönetici olarak yeniden başlat" yalnız bu kurulu sürümde kullanılabilir.

**Gereksinim:** 64 bit Windows 10 sürüm 2004 (derleme 19041) ya da sonrası, veya Windows 11; setup daha eski sürümlerde
kurulmaz. .NET çalışma ortamı setup'ın içindedir (ayrıca .NET kurmak gerekmez). Arayüz Microsoft Edge WebView2 çalışma
ortamını kullanır: Windows 11'de hazır gelir, Windows 10'da çoğunlukla yüklüdür. Yoksa Spruce açılırken Microsoft'un indirme
sayfasını önerir.

Windows 10'da başlık çubuğu Windows'un kendi koyu renginde, yazı tipi Segoe UI'dir. Microsoft .NET 10 için ev kullanıcısı
Windows 10 sürümlerini resmî destek listesinde tutmaz; uygulama Windows 10'lu bir bilgisayarda henüz denenmedi.

**Setup'ı üretme:**

1. Inno Setup 6'yı bir kez kurun:
   ```
   winget install --id JRSoftware.InnoSetup -e --scope user
   ```
2. Depo kökünde derleme betiğini çalıştırın (arayüzü derler, uygulamayı .NET çalışma ortamıyla birlikte yayımlar, setup'ı üretir):
   ```
   powershell -ExecutionPolicy Bypass -File .\build\setup.ps1
   ```
   Sonuç: `artifacts\Spruce-Setup-<sürüm>.exe` (sürüm `src/PcCleaner.App/PcCleaner.App.csproj` içindeki `<Version>`).
   ISCC.exe başka bir yerdeyse `-IsccPath <yol>` ile verin.

**Kurma:** `Spruce-Setup-<sürüm>.exe` dosyasını çalıştırın ve UAC isteğini onaylayın. Başlat menüsüne "Spruce" kısayolu
eklenir; masaüstü kısayolu isteğe bağlıdır (varsayılan kapalı). Son ekrandaki "Spruce'u başlat" kutusuyla program hemen
(yönetici olmadan) açılır. Ayarlar, geçmiş ve yedekler eskisi gibi `%LOCALAPPDATA%\PCCleaner` altındadır.

**Eski kurulumdan geçiş:** Önceki sürümler kullanıcıya özel kuruluyordu (`%LOCALAPPDATA%\Programs\PC Cleaner`). Yeni setup onu
bulursa önce kendisi sessizce kaldırır, sonra yenisini `C:\Program Files\Spruce` altına kurar. Ayarlarınız, geçmişiniz ve
yedekleriniz silinmez. Sessiz kaldırma zamanlanmış tarama görevini ve bildirim kayıtlarını siler; Ayarlar'da zamanlanmış tarama
"Kapalı" görünür: kullanıyorsanız sıklığı yeniden seçin (Ayarlar "Görev eski bir konumu gösteriyor" diyorsa "Onar"a basın).
Görev çubuğuna sabitlenmiş eski simge artık çalışmaz; kaldırıp Başlat menüsündeki yeni kısayoldan yeniden sabitleyin. Eski
kurulum kaldırılamazsa (ya da UAC'yi başka bir yönetici hesabıyla onayladıysanız) setup yine de devam eder; eski "PC Cleaner"
girdisini Ayarlar > Uygulamalar > Yüklü uygulamalar'dan elle kaldırın. Setup'ı sağ tıklayıp "Yönetici olarak çalıştır" ile
başlatırsanız eski kullanıcıya özel kaldırıcı da yönetici olarak çalışır; setup'ı normal biçimde, çift tıklayarak başlatın.

**Ad değişikliği:** Program eskiden "PC Cleaner" adını taşıyordu. `C:\Program Files\PC Cleaner` altında kurulu bir
sürüm varsa setup o klasörü ve eski "PC Cleaner" kısayollarını siler, yerine "Spruce" kurar. Veri klasörü
(`%LOCALAPPDATA%\PCCleaner`), bildirim kimliği ve zamanlanmış görevin adı değişmez; ayarlarınız ve geçmişiniz aynen kalır.

**Görev çubuğuna sabitleme:** Başlat menüsündeki "Spruce" kısayoluna sağ tıklayıp "Görev çubuğuna sabitle"yi seçin
ya da program açıkken görev çubuğundaki simgesine sağ tıklayıp sabitleyin. Sabitlenen simge, açık pencere ve bildirimler
tek simge altında toplanır.

**Güncelleme:** Yeni sürümün setup'ını eskisinin üstüne kurun; aynı klasör kullanılır, ayarlar, geçmiş ve zamanlanmış tarama
korunur. Program ya da sessiz tarama açıksa setup önce kapatmanızı ister.

**Kaldırma:** Windows Ayarlar > Uygulamalar > Yüklü uygulamalar'dan "Spruce"ı kaldırın (ya da Başlat menüsünden) ve UAC
isteğini onaylayın. Kaldırıcı önce "Geçmiş ve ayarlar da silinsin mi?" diye sorar (varsayılan **Hayır**). Ardından zamanlanmış
tarama görevi ve bildirim kayıtları her zaman silinir; Evet dediyseniz `%LOCALAPPDATA%\PCCleaner` altındaki her şey de silinir.
Kaldırılan programların registry yedekleri (`Yedekler` klasörü) her durumda kalır. Silme işini kaldırıcı değil Spruce'un
kendisi yapar: veri klasörü bir bağlantıysa ya da başka bir hesaba aitse hiçbir şeye dokunmaz, içindeki bağlantıları izlemez.

Kaldırıcı, UAC'yi onaylayan hesabın verisini temizler. UAC'yi başka bir yönetici hesabının parolasıyla onayladıysanız kendi veri
klasörünüz (`C:\Users\<kullanıcı adınız>\AppData\Local\PCCleaner`) ve bildirim kayıtlarınız yerinde kalır; istemiyorsanız
klasörü elle silin. Ortamda .NET'e dışarıdan kod yükleten ya da onu kullanıcının seçtiği yere yazdıran bir değişken
tanımlıysa (aşağıdaki listede) kaldırıcı güvenlik nedeniyle Spruce'u hiç çalıştırmaz: soru sorulmaz, geçmiş ve ayarlar
silinmez ve bildirim kayıtları kalır; program yine kaldırılır, zamanlanmış görev de silinir. Spruce kendi Uygulamalar
ekranından kendini kaldıramaz.

**Yönetici modu ve güvenlik.** Yönetici olarak yeniden başlatılan kopya normal kopyanın ortamını devralmaz: Windows ona
ortamı registry'den yeniden kurar, buna her programın yazabildiği `HKCU\Environment` de dahildir. Oradaki bir profil oluşturucu
ya da başlangıç kancası, yönetici kopyasının kendi denetimi çalışmadan önce yönetici olarak yüklenirdi. Bu yüzden normal kopya,
yönetici kopyasının alacağı ortamı önceden kurup denetler; düğmeyi göstermeden önce ve yeniden başlatmadan hemen önce.
Şu değişkenlerden biri tanımlıysa (anahtarlar boş ya da tam `0` değilse; diğerleri boş değilse) "Yönetici olarak yeniden
başlat" düğmeleri devre dışıdır ve yanında "Güvenlik nedeniyle yönetici modu açılamaz: ortamda {ad} tanımlı." yazar
(yalnız değişkenin adı, değeri asla): `CORECLR_ENABLE_PROFILING`, `CORECLR_ENABLE_NOTIFICATION_PROFILERS`, `COREHOST_TRACE`,
`DOTNET_HOST_TRACE`, `DOTNET_EnableEventPipe`, `COMPlus_EnableEventPipe`, `DOTNET_DbgEnableMiniDump`,
`COMPlus_DbgEnableMiniDump`, `DOTNET_STARTUP_HOOKS`, `DOTNET_ADDITIONAL_DEPS`, `DOTNET_GCPath`, `COMPlus_GCPath`,
`DOTNET_DiagnosticPorts`, `COMPlus_DiagnosticPorts`. Değişkeni Sistem > Gelişmiş sistem ayarları > Ortam Değişkenleri'nden
kaldırıp Spruce'u yeniden açın. Kaldırıcı aynı listeyi aynı sırayla kullanır.

**Yönetici onayı penceresi.** Yönetici kopyasında bile arayüzü gösteren WebView2 tarayıcısı yönetici olmadan çalışır
(Windows'un ve WebView2'nin bilinçli davranışı). Bu yüzden hesabınızda çalışan başka bir program arayüzü yönlendirebilir.
Bu nedenle yönetici kopyası yazan dört işlemden önce kendi penceresini açar: program kaldırma, kalıntı temizliği, öneri
temizliği ve Geri Dönüşüm Kutusu'nu boşaltma. Pencere yalnızca Spruce'un kendi bulduğu öğeleri gösterir. Başka programlar
bu pencereye tıklayamaz ve yazamaz. "Vazgeç" varsayılan düğmedir; onay düğmesi kısa bir süre sonra etkinleşir. Kişisel veri
ve korunan programlar için bu pencerede ayrıca bir onay kutusu çıkar. Vazgeçerseniz hiçbir şey değişmez. Yönetici modunda
başka hesapların profil klasörleri (`C:\Users\<başka hesap>`) disk haritasında tek bir düğüm ve toplam boyut olarak görünür,
içleri listelenmez. Geçmişe de yalnız bu kök kaydedilir.

Bilinen kalan riskler (yönetici modunda):

- **Yönlendirilebilen arayüz:** yönetici penceresi açıkken hesabınızdaki bir program arayüzü okuyabilir ve onay penceresini
  açtırabilir. Bu pencereyi siz başlatmadıysanız "Vazgeç"e basın. Bu sürümden önceki yönetici taramaları geçmişe başka
  hesapların alt klasör yollarını yazmış olabilir.

- **UAC sorusu sırasındaki boşluk:** ortam, UAC sorusu açılmadan hemen önce denetlenir. Soru ekrandayken aynı hesapta
  çalışan bir program `HKCU\Environment`'a değişken ekleyebilir; yönetici kopyası bunu açılışta görüp kapanır, ama o anda
  yüklenen kod çoktan çalışmış olur. Bu boşluğu kapatmanın yolu yoktur; UAC'yi yalnız kendiniz başlattığınızda onaylayın.
- **Sabit adlı dosyalar:** yönetici kopyası veri klasöründeki `gecmis.db`, `gecmis.db-wal`, `gecmis.db-shm`, `settings.json`,
  `paket-boyutlari.json` ve `Kayitlar` günlüklerini açmadan önce bağlantı olup olmadıklarına bakar; biri bağlantıysa o özellik
  o oturumda kapanır (geçmiş yok, boyut önbelleği yok, günlük yok) ve tek bir uyarı gösterilir. `settings.json` bağlantıysa
ayarlar (koruma listesi dahil) bir kez okunur, değişiklikler yalnız bellekte kalır; okunamazsa varsayılanlar kullanılır ve
uyarı koruma listesinin bu oturumda uygulanmadığını söyler.
  Geliştirici Modu açıksa kullanıcı dosya sembolik bağlantısı oluşturabilir; denetimden hemen sonra, doğru anda yapılan bir
  değiştirme bu denetimi atlatabilir.
- **Sahip denetimi:** veri klasörünün size ya da Yöneticiler'e ait olması yalnız başka hesaplara karşı korur; sizin hesabınızda
  çalışan kötü amaçlı bir yazılımı durdurmaz.

**Elle kontrol listesi** (Program Files kurulumu; gerçek UAC ve gerçek sistem gerektiği için otomatik testlerde yapılmaz):

1. Eski kullanıcıya özel kurulum varken yeni setup'ı çalıştırın: UAC yalnız bir kez sorulmalı.
2. Ayarlar > Uygulamalar > Yüklü uygulamalar'da tek bir "Spruce" görünmeli; program `C:\Program Files\Spruce` altında
   olmalı, `%LOCALAPPDATA%\Programs\PC Cleaner` kalmamalı.
3. Program açılınca ayarlar, geçmiş ve koruma listesi eskisi gibi durmalı (`%LOCALAPPDATA%\PCCleaner` silinmemeli).
4. Zamanlanmış tarama açıktıysa Ayarlar'da "Kapalı" görünmeli (görevi olmadan "açık" görünmemeli); sıklığı yeniden seçin,
   Görev Zamanlayıcı'daki görev `C:\Program Files\Spruce\PcCleaner.App.exe`'yi göstermeli.
5. Başlat menüsündeki "Spruce" kısayolu programı açmalı; görev çubuğu sabitlemesini yenileyin.
6. Uygulamalar ekranında Spruce'un kendi satırı kaldırılamaz olarak görünmeli.
7. "Yönetici olarak yeniden başlat" artık etkin olmalı (UAC ister).
8. Kaldırırken soruya Evet deyin: `%LOCALAPPDATA%\PCCleaner` içinde yalnız `Yedekler` kalmalı (yedek yoksa klasör de silinmeli);
   zamanlanmış görev ve `HKCU\Software\Classes\pccleaner` kaydı gitmeli.

## Ekranlar

- **Öneriler:** açılışta otomatik tarama başlar; tarama bitince temizlik önerileri üç kategoride listelenir (ayrıntılar aşağıda).
- **Disk haritası:** salt okunur panel. Dosya türü halkası, en büyük klasörler/dosyalar ve son açılma yaşı grafiği;
  klasörlere girilebilir, öğeler Explorer'da açılabilir veya koruma listesine eklenebilir. Silme düğmesi yoktur.
- **Uygulamalar:** kurulu programların listesi ve programı iz bırakmadan kaldırma (ayrıntılar aşağıda).
- **Geçmiş:** her taramada kaydedilen disk doluluğunun zaman grafiği, dönem seçici (1 ay / 3 ay / 1 yıl / Tümü) ve en çok büyüyen klasörler (ayrıntılar aşağıda).
- **Ayarlar:** eski dosya eşiği (3/6/12/24 ay), zamanlanmış tarama sıklığı, bildirim eşikleri ve koruma listesi (girdileri listeden çıkarma).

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

## Uygulamalar ekranı

**Liste:** klasik programlar (`HKLM` ve `HKCU` kaldırma kayıtları, 32 ve 64 bit) ve yalnızca bu kullanıcıya kurulu
Store uygulamaları. Arama, sıralama (boyut / son kullanım / kurulum) ve filtreler (Tümü / "6+ ay açılmayan" / Store) vardır.
Sistem bileşenleri, güncellemeler, bir ürünün alt parçaları ve Windows'un framework / sistem paketleri gösterilmez.

- **Boyut:** son taramada ölçülen kurulum klasörü ("Ölçüldü"); yoksa kaldırma kaydındaki tahmin ("Tahmini").
- **Son kullanım:** UserAssist kayıtları ve (yalnızca yönetici olarak çalışırken) Prefetch dosyaları. Exe'lerin son erişim
  zamanı kullanılmaz. Son kullanımı bilinmeyen programlar "6+ ay açılmayan" sayısına girmez; eşik Ayarlar'daki eski dosya
  eşiğidir.
- **Etiketler:** Korunan (geliştirici araçları ve ortam değişkenlerinin gösterdiği klasörler), eski sürüm (daha yenisi kurulu),
  Store ve "N+ ay" (uzun süredir açılmamış). Kaldırmak için yönetici izni gereken programlarda adın yanında küçük bir kalkan durur.
- Sağdaki panel boyut, son kullanım, kurulum tarihi, sürüm, konum ve kurulum türünü (kullanıcıya / makineye) gösterir;
  "Kaldır…" ve "Explorer'da aç" düğmeleri buradadır. Kaldırıcısı olmayan programlar listede görünür ama kaldırılamaz.

**Kaldırma akışı (4 adım):**

1. **Onay:** ne olacağı anlatılır. Korunan bir geliştirici aracında bağımlılık uyarısı çıkar; ayrı onay kutusu
   işaretlenmeden "Kaldırıcıyı başlat" etkin olmaz.
2. **Kaldırıcı:** önce programın kimlik bilgileri (kurulum klasörü, exe'ler, kısayollar, açılış girdileri, görevler,
   servisler) diske yazılır, sonra programın **kendi** kaldırıcısı etkileşimli çalışır (MSI programlarda
   `msiexec /X{ÜrünKodu}`, Store uygulamalarında Windows'un paket kaldırma API'si). "Beklemeyi bırak" kaldırıcıyı
   kapatmaz, yalnızca akışı bitirir; bu durumda kalıntı taraması yapılmaz.
3. **Kalıntılar:** kaldırıcı bitince programın gerçekten gittiği 10 saniye boyunca saniyede bir denetlenir. Kaldırma kaydı
   hâlâ duruyorsa "hâlâ kurulu, hiçbir şey silinmedi" yazar ve akış biter. Gittiyse geride kalanlar taranır ve üç grupta
   listelenir (dosya ve klasörler; registry; kısayollar, açılış girdileri, görevler, servisler). Her satırda etiket ve gerekçe
   bulunur: **Kesin** ve **Önbellek** seçili gelir; **🔒 Kişisel**, **Şüpheli** ve **Korunuyor** seçili gelmez
   (Korunuyor hiç seçilemez). Başka kurulu bir programla da eşleşen öğe en fazla Şüpheli olur.
4. **Sonuç:** temizlenen öğe sayısı, Geri Dönüşüm Kutusu'na taşınan boyut, yedeklenip silinen registry öğeleri,
   atlananlar (nedeniyle) ve senin seçmediğin, yerinde kalanlar. "Yedek klasörünü aç" düğmesi buradadır.

Akış yarıda kalırsa (ör. "Sonra bak" ya da uygulama kapandı) Uygulamalar ekranının üstünde şerit görünür:
"İncele" kalıntıları yeniden tarar, "Unut" oturumu siler. Oturumlar `%LOCALAPPDATA%\PCCleaner\Kaldirma\` altında
tutulur ve 30 gün sonra kendiliğinden silinir.

**Kişisel veri kuralı:** programın ayarları da kişisel sayılır. `%APPDATA%` (Roaming) altındaki program klasörü,
`HKCU\Software\<Ürün>` ayar anahtarı, LocalLow, Belgeler ve Kayıtlı Oyunlar altındaki klasörler ve kayıt dosyası
(`Saves`, `Profiles`, `User Data`, `*.sav` …) taşıyan klasörler **🔒 Kişisel** etiketiyle seçili gelmez. Roaming klasörünün
içindeki bilinen önbellek alt klasörleri (`Cache`, `Code Cache`, `GPUCache`, `ShaderCache`, `Crashpad`, `logs` …) ayrı satır
olarak listelenir ve seçili gelir. Kişisel bir klasörün (Belgeler, Masaüstü gibi) içinden bir şey seçersen ayrıca onay istenir.
Projeler (proje işaretçisi taşıyan her yol) ve geliştirici önbellekleri hiç listelenmez.

**Silme yolları ve yedek klasörü:**

- Dosya, klasör ve kısayollar yalnızca Geri Dönüşüm Kutusu'na gider; kutuya sığmayan öğe kalıcı silinmez, atlanır.
  Silmeden hemen önce her öğe yeniden denetlenir (koruma, proje işaretçisi, bağlantı değil, program hâlâ kaldırılmış).
- Registry anahtarları, açılış girdileri, zamanlanmış görevler ve servisler **önce yedeklenir, sonra silinir**; yedek
  alınamazsa silinmez. Yedekler `%LOCALAPPDATA%\PCCleaner\Yedekler\<yyyyMMdd-HHmmss>-<program adı>\` klasöründedir:
  `.reg` / `.xml` dosyaları ve neyin nereden silindiğini gösteren `manifest.json`. Uygulama içinden geri yükleme yoktur;
  `.reg` dosyasını çift tıklayarak geri yükleyebilirsin. Yedekler kendiliğinden silinmez.

**Yönetici gereksinimi:** kullanıcıya kurulu programlar ve Store uygulamaları yetkisiz kaldırılabilir. Makineye kurulu bir
program yalnızca uygulama yönetici olarak açıkken kaldırılabilir; yetkisizken panelde "Yönetici olarak yeniden başlat"
görünür. Yetkisizken `HKLM`, `Program Files`, `ProgramData`, zamanlanmış görev ve servis kalıntıları "Yönetici gerekir"
olarak seçilemez; oturum bu öğeler temizlenene kadar şeritte bekler. Kaldırıcı beklenirken ya da kalıntılar temizlenirken
yeniden başlatma reddedilir.

**Kapsam dışı izler:** dosya ilişkilendirmeleri, COM kayıtları (`HKCR`), güvenlik duvarı kuralları, `PATH` ve diğer ortam
değişkenleri, sürücüler (çekirdek servisleri) ve paylaşılan DLL sayaçları temizlenmez; yanlış silinmeleri başka programları
bozar, kazanılan yer de önemsizdir. Windows'un yerleşik ya da tüm kullanıcılara sağlanmış Store paketleri, sessiz kaldırma ve
aynı anda birden fazla programı kaldırma da yoktur.

Uçtan uca doğrulama gerçek uygulamada (yetkisiz), yalnızca testin kendi oluşturduğu sahte bir kullanıcı programıyla yapıldı
(`HKCU` kaldırma kaydı, kurulum ve Roaming klasörü, ayar anahtarı, Başlat menüsü kısayolu, açılış girdisi): kaldırıcı çalıştı,
kalıntılar beklenen etiketlerle listelendi, varsayılan seçimle temizlenince 4 öğe gitti (1'i açılış girdisi, yedeklenerek),
ayarlar ve ayar anahtarı yerinde kaldı, dosyalar Geri Dönüşüm Kutusu'nda göründü.

## Geçmiş, zamanlanmış tarama ve bildirimler

**Ne kaydedilir ve nerede:** Her tamamlanan tarama (arayüzden ya da zamanlanmış) `%LOCALAPPDATA%\PCCleaner\gecmis.db` dosyasına bir
anlık görüntü yazar: zaman, sürücünün kullanılan ve toplam boyutu, klasör boyutları ve (biliniyorsa) program listesi.
Dosya içeriği yalnızca bu bilgisayarda kalır, hiçbir yere gönderilmez. Saklama: son 30 gün her kayıt, sonrası haftada bir kayıt,
2 yıldan eski kayıtlar silinir. Dosya bozulursa `gecmis.db.bad` adıyla kenara alınır ve Geçmiş ekranı bunu belirtip yeniden başlar.

**Geçmiş ekranı:** Kullanılan alan grafiği (her nokta bir tarama), boş alan eşiği çizgisi ve seçilen dönemde en çok büyüyen
klasörler (100 MB'tan küçük farklar listelenmez). Tek kayıt varken "İlk karşılaştırma bir sonraki taramadan sonra görünecek." yazar.

**Zamanlanmış görev:** Ayarlar'dan ya da Öneriler ekranındaki karttan açılır. Görev Zamanlayıcı kök klasöründe tek bir görev oluşur:
`PC Cleaner zamanlanmış tarama`. Eylemi `"<exe yolu>" --scan-headless`'tir; geçerli kullanıcı olarak, en düşük yetkiyle ve yalnızca
oturum açıkken çalışır. Günlük: her gün 10:00; Haftalık: pazartesi 10:00; Aylık: her ayın 1'i 10:00. Bilgisayar o saatte kapalıysa ilk
fırsatta çalışır, pilde de çalışır, düşük öncelikle ve en çok 2 saat sürer. Sessiz tarama pencere açmaz; günlüğü
`%LOCALAPPDATA%\PCCleaner\Kayitlar\sessiz-tarama.log` dosyasındadır. Çıkış kodları: 0 başarılı, 1 tarama başarısız, 2 kayıt başarısız,
3 başka sessiz tarama sürüyor, 4 `PCCLEANER_DATA_DIR` geçersiz (hiçbir şey okunmaz ya da yazılmaz, günlük de tutulmaz).
Uygulama başka bir konuma taşınırsa Ayarlar "Görev eski bir konumu gösteriyor" uyarısı ve "Onar" düğmesi gösterir.

**Bildirimler:** Yalnızca zamanlanmış taramanın sonunda, bir önceki zamanlanmış kayıtla karşılaştırılarak üretilir. Üç tetikleyici vardır:
disk belirlenen miktardan fazla büyüdüyse (5/10/20/50 GB), boş alan eşiğin altına düştüyse (25/50/100 GB) ve açılmayan program sayısı
arttıysa (eşik "Eski dosya eşiği" ayarıdır). Her biri Ayarlar'dan ayrı ayrı kapatılabilir. Bildirime tıklamak uygulamayı ilgili ekranda açar: disk büyümesi,
boş alan ve deneme bildirimleri Geçmiş ekranını (`pccleaner:gecmis`), açılmayan programlar bildirimi Uygulamalar ekranını
"Kullanılmayan" süzgeciyle (`pccleaner:uygulamalar`) açar.

**Kapatma:** Ayarlar'da sıklık "Kapalı" seçilince görev silinir ve bildirim kaydı kaldırılır; bu iki kayıt silinir:
`HKCU\Software\Classes\pccleaner` ve `HKCU\Software\Classes\AppUserModelId\PcCleaner.App`. Bildirim eşikleri korunur.
Görev uygulama dışından silinirse bu iki kayıt uygulamanın bir sonraki açılışında kaldırılır. Zamanlanmış tarama kapalıyken
"Deneme bildirimi gönder" düğmesi devre dışıdır.
Uygulama başka bir Windows hesabıyla (örneğin yönetici hesabıyla) açıldıysa görev kaydı yapılamaz.

**`PCCLEANER_DATA_DIR`:** Ayarlar, geçmiş veritabanı, günlük ve yedekler normalde `%LOCALAPPDATA%\PCCleaner` altındadır. Bu ortam
değişkenine sürücü harfi ve ters eğik çizgiyle başlayan mutlak bir yol verilirse (ör. `D:\PCCleanerVeri`) hepsi oraya yazılır.
Değişken tanımsız ya da boşsa `%LOCALAPPDATA%\PCCleaner` kullanılır. **Başka her değerde uygulama kapanır** (düz eğik çizgili
`D:/Veri`, göreli yol, UNC `\\sunucu\paylaşım`, `\\?\` cihaz yolu): pencere bir hata iletisi gösterip kapanır, sessiz tarama 4
koduyla çıkar; ikisi de hiçbir veri dosyası oluşturmaz ve gerçek `%LOCALAPPDATA%\PCCleaner` klasörüne asla geri dönmez. Deneme ve
geliştirmede ayarladıktan sonra `gecmis.db` dosyasının beklenen klasörde oluştuğunu doğrulayın. Görev Zamanlayıcı ve HKCU kayıtları
her durumda gerçektir.

**Elle kontrol listesi** (normal yetkiyle çalışan uygulamada; Görev Zamanlayıcı ve HKCU gerçek olduğundan otomatik testlerde yapılmaz):

1. Öneriler ekranındaki kartta "Aç"a basın; Görev Zamanlayıcı'da `PC Cleaner zamanlanmış tarama` görevi (haftalık) görünmeli ve kart kaybolmalı.
2. Ayarlar > Bildirimler'de "Deneme bildirimi gönder"e basın; Windows bildirimi görünmeli.
3. Bildirime tıklayın; uygulama açılmalı (ya da açıksa öne gelmeli) ve Geçmiş ekranı görünmeli.
4. Görevi Görev Zamanlayıcı'dan elle "Çalıştır"ın; tarama bitince (yaklaşık 1-2 dakika) Geçmiş ekranından çıkıp yeniden girin ya da
   dönemi değiştirin: yeni nokta görünmeli. Sessiz tarama ayrı bir süreçte çalıştığı için açık ekran kendiliğinden yenilenmez.
5. Ayarlar'da sıklığı "Kapalı" yapın; görev Görev Zamanlayıcı'dan, iki HKCU anahtarı kayıt defterinden kalkmalı.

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
6. Temizle'ye bastıktan sonra "Spruce — yönetici onayı" penceresi açılmalı. Pencere seçilen öğeleri göstermeli, "Vazgeç"
   seçili gelmeli ve onay düğmesi yaklaşık 1,5 saniye kapalı kalmalı. Vazgeç'e basınca "Yönetici onayı verilmedi; hiçbir
   şey değişmedi." yazmalı ve dosya yerinde kalmalı.
7. Başka bir Windows hesabı varsa disk haritasında `C:\Users\<o hesap>` görünmeli. Açmaya çalışınca "Yönetici modunda başka
   hesapların dosyaları listelenmez…" uyarısı çıkmalı.
