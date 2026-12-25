// Single home for every user-visible string in the UI.
import { formatBytes, type Age } from '../format'
import type { Period } from '../screens/History/types'

// Keyed by the exact ScanResult.ScannerName values sent by the host.
const scannerNames: Record<string, string> = {
  MFT: 'Hızlı tarama (MFT)',
  FolderWalk: 'Klasör taraması',
  'FolderWalk (MFT unavailable)': 'Klasör taraması (hızlı tarama kullanılamadı)',
}

const kindNames = { Manual: 'elle', Scheduled: 'zamanlanmış' }

// Only the copy installed under Program Files may restart as administrator (spec §2.5 F1).
const elevateUnavailable = 'Yönetici modu yalnızca kurulu sürümde kullanılabilir.'

const seconds = (s: number) => s.toFixed(1).replace('.', ',')

// "C: 711,2 GB / 952,5 GB"
const usage = (volume: string, usedBytes: number, totalBytes: number) =>
  `${volume.replace(/\\$/, '')} ${formatBytes(usedBytes)} / ${formatBytes(totalBytes)}`

// Turkish accusative suffix after an apostrophe, by the last spoken digit: 1'i, 3'ü, 6'yı, 34'ü.
const ACC_DIGIT = ['ü', 'i', 'yi', 'ü', 'ü', 'i', 'yı', 'yi', 'i', 'u']
const ACC_TENS = ['', 'u', 'yi', 'u', 'ı', 'yi', 'ı', 'i', 'i', 'ı']
const accusative = (n: number) => (n % 10 ? ACC_DIGIT[n % 10] : n % 100 ? ACC_TENS[Math.floor(n / 10) % 10] : 'ü')

export const tr = {
  app: { title: 'Spruce' },
  common: { loading: 'Yükleniyor…' },
  nav: {
    label: 'Ana menü',
    suggestions: 'Öneriler',
    diskMap: 'Disk haritası',
    apps: 'Uygulamalar',
    history: 'Geçmiş',
    settings: 'Ayarlar',
  },
  shell: {
    usage,
    usageLabel: 'Disk doluluğu',
    infoLoading: 'Disk bilgisi yükleniyor…',
    elevate: 'Hızlı tarama',
    elevateHint:
      'Uygulamayı yönetici olarak yeniden başlatır. Hızlı tarama (MFT) yalnızca yönetici izniyle çalışır ve çok daha hızlıdır.',
    elevateUnavailable,
    // R34: the environment the elevated copy would get loads foreign code (a profiler, a startup hook…).
    elevateUnsafe: (name: string) => `Güvenlik nedeniyle yönetici modu açılamaz: ortamda ${name} tanımlı.`,
    elevateUnsafeUnknown: 'Güvenlik nedeniyle yönetici modu açılamaz: ortam denetlenemedi.',
  },
  suggestions: {
    heading: 'Öneriler',
    heroLabel: 'Temizlik özeti',
    doneLabel: 'Tarama tamamlandı',
    doneMeta: (sec: number, scanner: string) => `${seconds(sec)} sn · ${scanner}`,
    scanMeta: (sec: number, scanner: string) => `Tarama: ${seconds(sec)} sn · ${scanner}`,
    failedLabel: 'Tarama durdu',
    retry: 'Tekrar dene',
    computing: 'Öneriler hazırlanıyor…',
    loadFailed: 'Öneriler yüklenemedi',
    readyLabel: 'Öneriler hazır',
    safeLabel: 'Güvenle temizlenebilir',
    safeHint: 'Projelerin ve son 30 günde kullandığın klasörler hariç',
    selectedCount: (n: number) => `${n.toLocaleString('tr-TR')} öğe seçili`,
    cleanSelected: 'Seçilenleri temizle',
    noneLabel: 'Şu an öneri yok',
    noneHint: 'Yeni öneriler için diski yeniden tara.',
    rescan: 'Yeniden tara',
    categoriesLabel: 'Öneri kategorileri',
    review: 'İncele',
    reviewFor: (title: string) => `İncele: ${title}`,
    selectAll: (title: string) => `${title}: tümünü seç`,
    itemCount: (n: number) => `${n.toLocaleString('tr-TR')} öğe`,
    selectedOf: (n: number) => `${n.toLocaleString('tr-TR')} seçili`,
    emptyCategory: 'Temizlenecek bir şey bulunamadı',
    stale: 'Öneriler bu arada değişti; liste yenilendi. Seçimini kontrol edip yeniden dene.',
    categories: {
      Leftovers: {
        title: 'Kaldırılmış uygulama kalıntıları',
        desc: "Artık kurulu olmayan programlardan kalan klasörler · Geri Dönüşüm Kutusu'na gider",
      },
      Caches: {
        title: 'Geçici dosyalar ve önbellekler',
        desc: 'Temp ve Windows Temp geçici dosyaları; npm, pip, Gradle ve Maven önbellekleri (yeniden indirilebilir) · kalıcı silinir',
      },
      StaleFiles: {
        title: 'Uzun süredir açılmamış büyük dosyalar',
        desc: "100 MB üstü dosyalar · tek tek seçilir, Geri Dönüşüm Kutusu'na gider",
      },
    },
  },
  // Reason line of each suggestion in the review panel.
  reason: {
    notInstalled: (name: string, months: number) => `${name} artık kurulu değil · ${months} aydır değişmedi`,
    notInstalledNoDate: (name: string) => `${name} artık kurulu değil`,
    tempOld: (days: number) => `Geçici dosya · ${days} gün önce`,
    tempOldNoDate: '7 günden eski geçici dosyalar',
    staleFile: (span: string) => `En son ${span} önce açıldı`,
    staleFileNoDate: 'Uzun süredir açılmadı',
    redownloadable: 'Yeniden indirilebilir önbellek',
    unusedVersion: (days: number) => `${days} gündür kullanılmayan sürüm`,
    unusedVersionNoDate: 'Uzun süredir kullanılmayan sürüm',
    windowsTemp: 'Windows geçici dosyaları · 7 günden eski, kalıcı silinir',
    // "1 yıl 3 ay", "8 ay", "2 yıl"; under a month: "12 gün".
    span: (months: number, days: number) => {
      if (months < 1) return `${days} gün`
      const y = Math.floor(months / 12)
      const m = months % 12
      if (y === 0) return `${m} ay`
      return m === 0 ? `${y} yıl` : `${y} yıl ${m} ay`
    },
  },
  review: {
    close: 'Kapat',
    done: 'Tamam',
    lastUsed: (date: string) => `Son kullanım: ${date}`,
    lastUsedUnknown: 'Son kullanım bilinmiyor',
    suspicious: 'Şüpheli',
    suspiciousHint: 'Hangi programa ait olduğu kesin değil; bu yüzden seçili gelmez.',
    personal: 'Kişisel',
    personalHint: 'Kişisel bir klasörde; temizlerken ayrıca onay istenir.',
    tooLarge: "Geri Dönüşüm Kutusu için çok büyük · Explorer'da açıp kendin silebilirsin",
    admin: 'Yönetici gerekir',
    adminHint: 'Temizlemek için uygulamayı yönetici olarak yeniden başlatın.',
    restartElevated: 'Yönetici olarak yeniden başlat',
    sizeUnknown: 'Boyutu bilinmiyor',
    selected: (n: number, bytes: number) => `${n.toLocaleString('tr-TR')} öğe seçili · ${formatBytes(bytes)}`,
  },
  clean: {
    confirmTitle: 'Seçilenler temizlensin mi?',
    // Only what applies to the selection: leftovers and old files are recycled, caches are deleted.
    summary: (n: number, bytes: number, recycles: boolean, deletes: boolean) =>
      `${n.toLocaleString('tr-TR')} öğe, ${formatBytes(bytes)}. ` +
      (recycles && deletes
        ? "Kalıntılar ve eski dosyalar Geri Dönüşüm Kutusu'na gider; geçici dosyalar ve önbellekler kalıcı silinir."
        : recycles
          ? "Hepsi Geri Dönüşüm Kutusu'na gider; kutuyu boşaltana kadar geri alabilirsin."
          : 'Geçici dosyalar ve önbellekler kalıcı silinir; geri alınamaz.'),
    personalConfirm: "Kişisel klasörlerdeki dosyaları da Geri Dönüşüm Kutusu'na gönder",
    // R19: the host skips (bin_full) whatever no longer fits, so the shell never purges the user's older bin items.
    binFullWarning: (recycleBytes: number, budgetBytes: number) =>
      `Geri Dönüşüm Kutusu'na gidecek ${formatBytes(recycleBytes)} var ama Geri Dönüşüm Kutusu'nda yer yalnızca ${formatBytes(budgetBytes)}. Sığmayan öğeler atlanır; önce kutuyu boşaltın ya da daha az öğe seçin.`,
    confirm: 'Temizle',
    running: 'Temizleniyor…',
    progress: (done: number, total: number, name: string) => (name ? `${done}/${total} · ${name}` : `${done}/${total}`),
    doneLabel: 'Temizlik tamamlandı',
    // freedBytes mixes bytes moved to the Recycle Bin with bytes deleted: never claim the disk space is already free.
    freedRecycled: (bytes: number) =>
      `${formatBytes(bytes)} temizlendi — kalıntılar ve eski dosyalar Geri Dönüşüm Kutusu'nda, istersen kutuyu boşaltarak yeri tamamen açabilirsin.`,
    freedDeleted: (bytes: number) => `${formatBytes(bytes)} temizlendi.`,
    cleaned: (n: number) => `${n.toLocaleString('tr-TR')} öğe temizlendi`,
    skippedTitle: (n: number) => `${n.toLocaleString('tr-TR')} öğe atlandı ya da tam temizlenemedi`,
    skipLine: (name: string, reason: string) => `${name} — ${reason}`,
    skipReasons: {
      changed: 'kullanıldı ya da değişti',
      in_use: 'kullanımda',
      protected: 'korunuyor',
      too_large: 'Geri Dönüşüm Kutusu için çok büyük',
      bin_full: 'Geri Dönüşüm Kutusu dolu — önce kutuyu boşaltın ya da daha az öğe seçin',
      not_found: 'artık yok',
      failed: 'silinemedi',
      admin: 'yönetici gerekir',
      personal: 'kişisel veri onayı gerekiyor',
      still_installed: 'program hâlâ kurulu görünüyor',
      backup_failed: 'registry yedeği alınamadı, silinmedi',
      running: 'servis çalışıyor, durdurulamadı',
      project: 'bir proje klasörü, dokunulmadı',
      link: 'bağlantı (symlink), dokunulmadı',
    } as Record<string, string>,
    skipUnknown: 'atlandı',
    failedLabel: 'Temizlik yarıda kaldı',
    failed: (message: string) => `Temizlik durdu: ${message}`,
    failedHint: 'Bazı öğeler temizlenmiş olabilir. Güncel durumu görmek için yeniden tara.',
  },
  recycleBin: {
    title: 'Geri Dönüşüm Kutusu',
    meta: (count: number, bytes: number) => `${count.toLocaleString('tr-TR')} öğe · ${formatBytes(bytes)}`,
    isEmpty: 'Kutu boş',
    desc: 'Boşaltınca içindekiler kalıcı silinir · üstteki toplama dahil değil',
    action: 'Boşalt',
    actionLong: "Geri Dönüşüm Kutusu'nu boşalt",
    confirmTitle: 'Geri Dönüşüm Kutusu boşaltılsın mı?',
    confirmBody: (count: number, bytes: number) =>
      `${count.toLocaleString('tr-TR')} öğe (${formatBytes(bytes)}) kalıcı silinir. Bu işlem geri alınamaz.`,
    confirmBodyAll: "Geri Dönüşüm Kutusu'ndaki her şey kalıcı silinir. Bu işlem geri alınamaz.",
    emptying: 'Geri Dönüşüm Kutusu boşaltılıyor… Bitene kadar tarama ve temizlik bekler.',
    emptied: 'Geri Dönüşüm Kutusu boşaltıldı.',
    failed: 'Geri Dönüşüm Kutusu boşaltılamadı.',
  },
  apps: {
    heading: 'Uygulamalar',
    loadFailed: 'Uygulama listesi yüklenemedi',
    retry: 'Tekrar dene',
    // "6 program · 1'i 6 aydır açılmadı (420 MB)"; the unused part only when there are any, its size only when known
    // (null: no unused program has a known size). No total size: nested or shared install folders (Steam and its games,
    // two entries for one folder) would count twice.
    summary: (count: number, unused = 0, months = 0, unusedBytes: number | null = null) =>
      `${count.toLocaleString('tr-TR')} program` +
      (unused > 0
        ? ` · ${unused.toLocaleString('tr-TR')}'${accusative(unused)} ${months} aydır açılmadı` +
          (unusedBytes === null ? '' : ` (${formatBytes(unusedBytes)})`)
        : ''),
    searchLabel: 'Program ara',
    searchPlaceholder: 'Ara…',
    sortLabel: 'Sıralama',
    sort: { size: 'Boyut ↓', lastUsed: 'Son kullanım', installed: 'Kurulum' },
    filterLabel: 'Filtre',
    filter: { all: 'Tümü', unused: (months: number) => `${months}+ ay açılmayan`, store: 'Store' },
    listLabel: 'Program listesi',
    noMatch: 'Eşleşen program yok',
    noApps: 'Kurulu program bulunamadı',
    unknown: 'bilinmiyor',
    // "bugün", "dün", "3 gün önce", "8 ay önce", "1 yıl 2 ay önce"
    age: (a: Age) => {
      switch (a.kind) {
        case 'today':
          return 'bugün'
        case 'yesterday':
          return 'dün'
        case 'days':
          return `${a.days} gün önce`
        case 'months':
          return `${a.months} ay önce`
        case 'years':
          return a.months === 0 ? `${a.years} yıl önce` : `${a.years} yıl ${a.months} ay önce`
      }
    },
    unknownPublisher: 'Yayıncı bilinmiyor',
    tagProtected: 'Korunan',
    tagOlder: 'eski sürüm',
    tagStore: 'Store',
    tagAdmin: 'Yönetici gerekir',
    tagUnused: (months: number) => `${months}+ ay`,
    panelLabel: 'Program ayrıntıları',
    panelEmpty: 'Ayrıntıları görmek için listeden bir program seç.',
    back: 'Listeye dön',
    size: 'Boyut',
    sizeSource: { Measured: 'Ölçüldü', Estimated: 'Tahmini', Unknown: 'Boyut bilinmiyor' } as Record<string, string>,
    lastUsed: 'Son kullanım',
    installedOn: 'Kurulum',
    version: 'Sürüm',
    location: 'Konum',
    installKindLabel: 'Kurulum türü',
    installKind: { User: 'Kullanıcıya', Machine: 'Makineye (tüm kullanıcılar)', Store: 'Microsoft Store' } as Record<string, string>,
    // One program registered more than once (e.g. by Steam and by its publisher): the other names of the merged row.
    alsoRegisteredAs: 'Ayrıca şu adla kayıtlı:',
    uninstall: 'Kaldır…',
    uninstallHint: 'Kaldırınca kalıntılar taranır; ayarlar ve kişisel veri seçili gelmez.',
    openInExplorer: "Explorer'da aç",
    elevate: 'Yönetici olarak yeniden başlat',
    elevateHint: 'Makineye kurulu; kaldırmak için yönetici izni gerekir.',
    blocked: {
      NoUninstaller: 'Bu programın kaldırıcısı yok; buradan kaldırılamaz.',
      NeedsAdmin: 'Kaldırmak için yönetici izni gerekir.',
      OtherAccount: 'Başka bir kullanıcı hesabına kurulu; o hesaptan kaldırılabilir.',
      Self: "Spruce kendini kaldıramaz; Windows Ayarlar > Uygulamalar'dan kaldır.",
      UserScopeElevated: 'Bu program senin hesabına kurulu; normal modda kaldır.',
    } as Record<string, string>,
    protectedReason: (reason: string): string => `Korunan program: ${tr.protection[reason] ?? reason}`,
    dependentsLabel: 'Bunlar bu programa bağlı:',
    protectedHint: 'Kaldırırsan ayrıca onay istenecek.',
    olderVersionHint: 'Aynı programın daha yeni bir sürümü kurulu.',
    pendingLabel: 'Yarım kalan kaldırmalar',
    pending: (name: string) => `${name} kaldırılmış; kalıntıları henüz incelenmedi.`,
    pendingReview: 'İncele',
    pendingForget: 'Unut',
    pendingReviewFor: (name: string) => `İncele: ${name}`,
    pendingForgetFor: (name: string) => `Unut: ${name}`,
  },
  uninstall: {
    stepsLabel: 'Kaldırma adımları',
    steps: ['Onay', 'Kaldırıcı', 'Kalıntılar', 'Sonuç'],
    // The host session is outdated (the program list changed): go back and reload.
    staleSession: 'Oturum güncel değil; listeye dönüp yeniden dene.',
    confirmTitle: (name: string) => `${name} kaldırılsın mı?`,
    confirmLines: [
      'Önce programın kendi kaldırıcısı açılacak; onun sorularını sen yanıtlarsın.',
      'Sonra geride kalanlar taranır ve sana liste gösterilir. Hiçbir şey sormadan silinmez.',
      'Ayarlar ve kişisel veri varsayılan olarak kalır.',
    ],
    protectedAck: 'Bu aracı kaldırmanın başka programları bozabileceğini anlıyorum',
    start: 'Kaldırıcıyı başlat',
    cancel: 'Vazgeç',
    runningTitle: 'Kaldırıcı çalışıyor',
    runningHint: 'Kaldırıcı penceresini tamamla. Bitince kalıntı taraması kendiliğinden başlar.',
    verifying: 'Programın kaldırıldığı doğrulanıyor…',
    scanning: 'Kalıntılar taranıyor…',
    runningNote: (name: string) => `Kaldırıcı iptal edilirse ya da program hâlâ kurulu görünürse tarama yapılmaz: "${name} hâlâ kurulu, hiçbir şey silinmedi."`,
    stopWaiting: 'Beklemeyi bırak',
    endedTitle: 'Kalıntı taraması yapılmadı',
    ended: {
      StillInstalled: (name: string) => `${name} hâlâ kurulu, hiçbir şey silinmedi.`,
      StoppedWaiting: (name: string) => `${name} için beklemeyi bıraktın; hiçbir şey silinmedi. Kaldırıcı sonradan biterse program listesini yenile.`,
      NeedsAdmin: (name: string) => `${name} yönetici izni istiyor; hiçbir şey silinmedi.`,
      UninstallerMissing: (name: string) => `${name} için kaldırıcı bulunamadı; hiçbir şey silinmedi.`,
      Failed: (name: string) => `${name} kaldırılamadı ya da sonucu okunamadı; hiçbir şey silinmedi.`,
    } as Record<string, (name: string) => string>,
    backToList: 'Listeye dön',
    unreadableTitle: 'Kalıntı listesi okunamadı',
    leftoversUnreadable: (name: string) =>
      `${name} kaldırıldı ama kalıntı listesi okunamadı. Hiçbir şey silinmedi; yeniden deneyebilir ya da listeyi sonra Uygulamalar ekranındaki şeritten açabilirsin.`,
    retry: 'Tekrar dene',
    leftoversTitle: (name: string) => `Geride kalanlar: ${name}`,
    selected: (n: number, bytes: number) => `Seçili: ${n.toLocaleString('tr-TR')} öğe · ${formatBytes(bytes)}`,
    selectedHint: "Dosyalar Geri Dönüşüm Kutusu'na gider, registry önce yedeklenir.",
    cleanSelected: 'Seçilenleri temizle',
    later: 'Sonra bak',
    forget: 'Unut',
    forgetHint: 'Unutursan bu kalıntılar bir daha listelenmez; yedekler diskte kalır.',
    rebootPending: 'Windows yeniden başlatma bekliyor; bazı kalıntılar yeniden başlatınca kaybolabilir.',
    noLeftovers: 'Kalıntı bulunamadı.',
    groups: { Files: 'Dosya ve klasörler', Registry: 'Registry', Other: 'Kısayollar, açılış girdileri, görevler, servisler' } as Record<string, string>,
    labels: { Certain: 'Kesin', Cache: 'Önbellek', Personal: 'Kişisel', Suspicious: 'Şüpheli', Protected: 'Korunuyor' } as Record<string, string>,
    kinds: { Folder: 'klasör', File: 'dosya', RegKey: 'anahtar', RegValue: 'girdi', Shortcut: 'kısayol', Task: 'görev', Service: 'servis' } as Record<string, string>,
    reasons: {
      InstallFolder: 'Kurulum klasörü',
      ExactName: 'Programla aynı adı taşıyor',
      PartialName: 'Adı programa benziyor',
      RoamingSettings: 'Ayarlar ve oturum · yeniden kurarsan geri gelir',
      CacheSubfolder: 'Ayar klasörünün içindeki önbellek',
      LocalLow: 'LocalLow içindeki program verisi',
      PersonalFolder: 'Kişisel bir klasörün içinde',
      StoreCache: 'Store uygulamasının önbelleği',
      StoreData: 'Store uygulamasının verisi',
      EmptyPublisher: 'Yayıncının artık boş kalan klasörü',
      DanglingShortcut: 'Hedefi artık yok',
      DanglingStartup: 'Açılışta çalışıyor ama dosyası artık yok',
      DanglingTask: 'Görevin çalıştıracağı dosya artık yok',
      DanglingService: 'Servisin dosyası artık yok',
      SiblingEntry: 'Programın ikinci kaydı; kaldırıcısı yok',
    } as Record<string, string>,
    labelUnknown: 'Bilinmiyor',
    reasonUnknown: 'Programdan kalmış',
    notes: {
      user_data: 'Kişisel veri; varsayılan olarak seçili gelmez.',
      running: 'Servis çalışıyor; temizlerken önce durdurulur, durmazsa atlanır.',
      inventory_unavailable: 'Yüklü programlar listesi okunamadı; başka bir program kullanıyor olabilir.',
      suspicious: (other: string) => `Başka bir program kullanıyor olabilir: ${other}`,
      protectedBy: (rule: string) => `Korunuyor: ${rule}`,
    },
    personalConfirmTitle: 'Kişisel klasör de silinsin mi?',
    personalConfirmBody: "Seçtiklerin arasında Belgeler, Masaüstü gibi kişisel bir klasör var. Geri Dönüşüm Kutusu'na gider; yine de emin misin?",
    personalConfirm: 'Evet, temizle',
    cleaningTitle: 'Kalıntılar temizleniyor…',
    resultTitle: (name: string) => `${name} kaldırıldı`,
    resultRecycled: (bytes: number) => `${formatBytes(bytes)} Geri Dönüşüm Kutusu'na taşındı.`,
    resultCounts: (cleaned: number, backedUp: number) =>
      `${cleaned.toLocaleString('tr-TR')} öğe temizlendi${backedUp > 0 ? `, ${backedUp.toLocaleString('tr-TR')} registry öğesi yedeklenip silindi` : ''}.`,
    skippedTitle: (n: number) => `${n.toLocaleString('tr-TR')} öğe atlandı`,
    keptTitle: 'Kalan (senin seçmediğin):',
    openBackup: 'Yedek klasörünü aç',
  },
  history: {
    heading: 'Geçmiş',
    periodLabel: 'Dönem',
    periods: { '1m': '1 ay', '3m': '3 ay', '1y': '1 yıl', all: 'Tümü' } as Record<Period, string>,
    used: 'Dolu alan',
    change: (period: Period): string => (period === 'all' ? 'Tüm geçmiş' : `Son ${tr.history.periods[period]}`),
    free: 'Boş alan',
    threshold: (gb: number) => `eşik ${gb.toLocaleString('tr-TR')} GB`,
    chartTitle: 'Dolu alan',
    chartHint: 'her nokta bir tarama',
    growthTitle: 'En çok büyüyen klasörler',
    compared: (from: string, to: string) => `${from} ile ${to} karşılaştırıldı`,
    empty: 'Henüz kayıt yok. İlk tarama bitince geçmiş burada görünecek.',
    emptyPeriod: 'Bu dönemde kayıt yok. Daha uzun bir dönem seç.',
    single: 'İlk karşılaştırma bir sonraki taramadan sonra görünecek.',
    noComparable: 'Klasör karşılaştırması için aynı türde ikinci bir tarama gerekiyor.',
    noGrowth: "Bu dönemde 100 MB'tan fazla büyüyen klasör yok.",
    folderMissing: 'Bu klasör son taramada yok.',
    kind: kindNames,
    pointLabel: (date: string, used: number, kind: 'Manual' | 'Scheduled') =>
      `${date}: ${formatBytes(used)} dolu, ${kindNames[kind]} tarama`,
    thresholdLine: 'Boş alan eşiği',
    resetNotice: 'Geçmiş veritabanı bozuktu; yeni bir geçmiş başlatıldı. Eski dosya gecmis.db.bad olarak saklandı.',
  },
  schedule: {
    offerTitle: 'Haftalık sessiz taramayı açalım mı?',
    offerBody: "Her pazartesi 10:00'da arka planda tarar, diskin nasıl değiştiğini kaydeder ve dikkat çekici bir şey olursa bildirim gönderir. Yönetici izni istemez.",
    enable: 'Aç',
    notNow: 'Şimdi değil',
    enabled: 'Haftalık tarama açıldı',
    cardTitle: 'Zamanlanmış tarama',
    frequency: { Daily: 'Günlük', Weekly: 'Haftalık', Monthly: 'Aylık', Off: 'Kapalı' } as Record<string, string>,
    lastRun: (iso: string): string => `Son çalışma: ${new Date(iso).toLocaleString('tr-TR', { dateStyle: 'medium', timeStyle: 'short' })}`,
    neverRan: 'Henüz çalışmadı',
    unknown: 'Durum okunamadı',
    mismatch: 'Görev eski bir konumu gösteriyor.',
    repair: 'Onar',
  },
  notifications: {
    title: 'Bildirimler',
    growth: 'Disk büyürse',
    lowSpace: 'Boş alan azalırsa',
    unusedApps: 'Açılmayan programlar artarsa',
    gb: (n: number) => `${n} GB`,
    unusedThreshold: (months: number) => `Eşik: Eski dosya eşiği (${months} ay)`,
    test: 'Deneme bildirimi gönder',
    testShown: 'Bildirim gönderildi',
    testNotShown: 'Bildirim gösterilemedi. Windows ayarlarında Spruce bildirimlerinin açık olduğunu kontrol et.',
    needsSchedule: 'Bildirimler zamanlanmış taramayla çalışır.',
  },
  settings: {
    heading: 'Ayarlar',
    staleTitle: 'Eski dosya eşiği',
    staleHint: "Bu süreden uzun süredir açılmamış büyük dosyalar 'Öneriler' ekranında gösterilir.",
    months: (n: number) => `${n} ay`,
    saved: 'Kaydedildi',
    protectionTitle: 'Koruma listesi',
    protectionEmpty: 'Henüz eklediğin bir klasör yok. Disk haritasında bir klasörün üzerine gelip ekleyebilirsin.',
    remove: (path: string) => `Listeden çıkar: ${path}`,
    removeLabel: 'Listeden çıkar',
    loading: 'Yükleniyor…',
  },
  diskMap: {
    heading: 'Disk haritası',
    scanning: 'Tarama sürüyor…',
    waiting: 'Tarama bekleniyor',
    waitingHint: 'Tarama bitince disk haritası burada görünecek.',
    emptyFolder: 'Bu klasör boş',
    loading: 'Yükleniyor…',
    retry: 'Tekrar dene',
    smallFiles: (count: number, bytes: number) =>
      `Küçük dosyalar: ${count.toLocaleString('tr-TR')} dosya, ${formatBytes(bytes)}`,
    typesHeading: 'Dosya türleri',
    total: 'toplam',
    donutLabel: (total: number) => `Dosya türlerine göre dağılım, toplam ${formatBytes(total)}`,
    barsHeading: 'En büyük klasörler ve dosyalar',
    others: (count: number) => `Diğer (${count.toLocaleString('tr-TR')} öğe)`,
    agesHeading: 'Dosyalar en son ne zaman açıldı?',
    // Index order matches the host's FileCategories and AgeBuckets.
    categories: ['Video', 'Ses', 'Görsel', 'Belge', 'Arşiv/Kurulum', 'Uygulama', 'Geliştirici', 'Sistem', 'Diğer'],
    ages: ['< 1 ay', '1–3 ay', '3–6 ay', '6–12 ay', '> 1 yıl'],
  },
  scan: {
    scanning: 'Taranıyor…',
    cancel: 'Taramayı durdur',
    cancelled: 'Tarama durduruldu',
    cancelledHint: 'Sonuçları görmek için diski yeniden tara.',
    progress: (files: number, bytes: number) => `${files.toLocaleString('tr-TR')} dosya · ${formatBytes(bytes)}`,
    failed: (message: string) => `Tarama başarısız: ${message}`,
    scanner: (name: string): string => scannerNames[name] ?? name,
    skipped: (n: number) => `${n.toLocaleString('tr-TR')} klasöre erişilemedi`,
    fallbackStarted: 'Hızlı tarama başarısız oldu, klasör taramasına geçiliyor…',
    fallbackReason: (reason: string) => `Hızlı tarama hatası: ${reason}`,
  },
  breadcrumb: { label: 'Konum' },
  item: {
    files: (n: number) => `${n.toLocaleString('tr-TR')} dosya`,
    protectedContains: (reason: string) => `Korunan öğeler içeriyor: ${reason}`,
  },
  actions: {
    explorer: "Explorer'da aç",
    protect: 'Koruma listesine ekle',
    forItem: (action: string, name: string) => `${action}: ${name}`,
  },
  protection: {
    System: 'Windows sistem dosyası',
    DevTool: 'Geliştirici aracı',
    EnvironmentVariable: 'Ortam değişkeni (PATH vb.)',
    DevConfig: 'Geliştirici yapılandırması',
    Wsl: 'WSL / Docker diski',
    User: 'Koruma listende',
    exactSystem: 'Windows klasörü — yalnızca klasörün kendisi korunur',
    unknown: 'Korumalı',
  } as Record<string, string>,
  confirm: {
    cancel: 'Vazgeç',
  },
  toast: {
    protectAdded: (name: string) => `${name} koruma listesine eklendi.`,
    explorerFailed: "Explorer'da açılamadı.",
    dismiss: 'Kapat',
  },
  error: {
    bad_request: 'Geçersiz istek.',
    unknown_method: 'Bilinmeyen işlem.',
    scan_busy: 'Tarama zaten sürüyor.',
    no_scan: 'Önce bir tarama yapmalısın.',
    not_found: 'Öğe bulunamadı.',
    clean_busy: 'Bir temizlik ya da kutu boşaltma sürüyor.',
    stale: 'Öneriler güncel değil.',
    blocked: 'Bu program buradan kaldırılamaz.',
    not_acknowledged: 'Korunan aracı kaldırmak için önce onay kutusunu işaretle.',
    uninstall_busy: 'Başka bir kaldırma sürüyor; bitmesini bekle.',
    other_account: 'Başka bir yönetici hesabıyla açıldın; görev kendi hesabından açılmalı.',
    schedule_failed: 'Zamanlanmış görev kaydedilemedi.',
    elevate_unavailable: elevateUnavailable,
    elevate_unsafe_environment: 'Güvenlik nedeniyle yönetici modu açılamaz: ortamda tehlikeli bir değişken tanımlı.',
    not_confirmed: 'Yönetici onayı verilmedi; hiçbir şey değişmedi.',
    hidden: 'Yönetici modunda başka hesapların dosyaları listelenmez; yalnızca toplam boyut görünür.',
    internal: 'Beklenmeyen bir hata oluştu.',
  } as Record<string, string>,
} as const
