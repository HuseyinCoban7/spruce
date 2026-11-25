// Single home for every user-visible string in the UI.
import { formatBytes } from '../format'

// Keyed by the exact ScanResult.ScannerName values sent by the host.
const scannerNames: Record<string, string> = {
  MFT: 'Hızlı tarama (MFT)',
  FolderWalk: 'Klasör taraması',
  'FolderWalk (MFT unavailable)': 'Klasör taraması (hızlı tarama kullanılamadı)',
}

const seconds = (s: number) => s.toFixed(1).replace('.', ',')

// "C: 711,2 GB / 952,5 GB"
const usage = (volume: string, usedBytes: number, totalBytes: number) =>
  `${volume.replace(/\\$/, '')} ${formatBytes(usedBytes)} / ${formatBytes(totalBytes)}`

export const tr = {
  app: { title: 'PC Cleaner' },
  nav: {
    label: 'Ana menü',
    suggestions: 'Öneriler',
    diskMap: 'Disk haritası',
    settings: 'Ayarlar',
  },
  shell: {
    usage,
    usageLabel: 'Disk doluluğu',
    infoLoading: 'Disk bilgisi yükleniyor…',
    elevate: 'Hızlı tarama',
    elevateHint:
      'Uygulamayı yönetici olarak yeniden başlatır. Hızlı tarama (MFT) yalnızca yönetici izniyle çalışır ve çok daha hızlıdır.',
  },
  suggestions: {
    heading: 'Öneriler',
    heroLabel: 'Tarama durumu',
    doneLabel: 'Tarama tamamlandı',
    doneMeta: (sec: number, scanner: string) => `${seconds(sec)} sn · ${scanner}`,
    failedLabel: 'Tarama durdu',
    retry: 'Tekrar dene',
    comingSoonTitle: 'Yakında',
    comingSoon: 'Temizlik önerileri bir sonraki sürümde geliyor.',
    preview: ['Kaldırılmış uygulama kalıntıları', 'Geçici dosyalar ve önbellekler', 'Uzun süredir açılmamış büyük dosyalar'],
  },
  settings: {
    heading: 'Ayarlar',
    staleTitle: 'Eski dosya eşiği',
    staleHint: "Bu süreden uzun süredir açılmamış büyük dosyalar 'Öneriler' ekranında gösterilir.",
    months: (n: number) => `${n} ay`,
    saved: 'Kaydedildi',
    protectionTitle: 'Koruma listesi',
    protectionEmpty: 'Henüz eklediğin bir klasör yok. Disk haritasından ekleyebilirsin.',
    remove: (path: string) => `Listeden çıkar: ${path}`,
    removeLabel: 'Listeden çıkar',
    loading: 'Yükleniyor…',
  },
  diskMap: {
    heading: 'Disk Haritası',
    scanning: 'Tarama sürüyor…',
    waiting: 'Tarama bekleniyor',
    waitingHint: 'Tarama bitince disk haritası burada görünecek.',
    emptyFolder: 'Bu klasör boş',
    loading: 'Yükleniyor…',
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
    personalTag: 'Kişisel',
    lock: '🔒',
    protectedContains: (reason: string) => `Korunan öğeler içeriyor: ${reason}`,
  },
  actions: {
    explorer: "Explorer'da aç",
    recycle: "Geri Dönüşüm Kutusu'na gönder",
    protect: 'Koruma listesine ekle',
    forItem: (action: string, name: string) => `${action}: ${name}`,
    sending: 'Gönderiliyor…',
  },
  protection: {
    System: 'Windows sistem dosyası',
    DevTool: 'Geliştirici aracı',
    EnvironmentVariable: 'Ortam değişkeni (PATH vb.)',
    DevConfig: 'Geliştirici yapılandırması',
    Wsl: 'WSL / Docker diski',
    User: 'Koruma listende',
    unknown: 'Korumalı',
  } as Record<string, string>,
  confirm: {
    title: 'Geri Dönüşüm Kutusu’na gönderilsin mi?',
    body: (name: string, bytes: number) => `${name} (${formatBytes(bytes)}) Geri Dönüşüm Kutusu'na gönderilecek.`,
    personal: "Bu klasör kişisel verilerinizin bulunduğu bir konumda. Geri Dönüşüm Kutusu'na göndermek istediğinize emin misiniz?",
    ok: 'Gönder',
    cancel: 'Vazgeç',
  },
  outcome: {
    Recycled: "Geri Dönüşüm Kutusu'na gönderildi.",
    RefusedProtected: 'Bu öğe korunuyor, silinemez.',
    NeedsPersonalConfirmation: 'Kişisel veri konumu için ek onay gerekiyor.',
    TooLargeForRecycleBin: 'Bu öğe Geri Dönüşüm Kutusu için çok büyük. Bu ekranda kalıcı silme yapılmaz.',
    Failed: 'Silinemedi: öğe kullanımda olabilir.',
    NotFound: 'Öğe artık yerinde değil.',
  } as Record<string, string>,
  // Keyed by DeleteResult.Detail; wins over the plain outcome message when present.
  outcomeDetail: {
    'capacity unknown': 'Geri Dönüşüm Kutusu kapasitesi okunamadı; güvenlik için silme yapılmadı.',
    'access denied': 'Erişim reddedildi. Yönetici olarak yeniden başlatmayı deneyin.',
    'recycling disabled': 'Geri Dönüşüm Kutusu bu sürücüde kapalı; güvenlik için silme yapılmadı.',
  } as Record<string, string>,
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
    internal: 'Beklenmeyen bir hata oluştu.',
  } as Record<string, string>,
} as const
