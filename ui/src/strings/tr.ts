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
  settings: { heading: 'Ayarlar' },
  diskMap: {
    heading: 'Disk Haritası',
    usage,
    infoLoading: 'Disk bilgisi yükleniyor…',
    emptyHint: 'Henüz tarama yok. Diskin haritasını görmek için taramayı başlat.',
    emptyFolder: 'Bu klasör boş.',
    loading: 'Yükleniyor…',
    smallFiles: (count: number, bytes: number) => `Küçük dosyalar: ${count} dosya, ${formatBytes(bytes)}`,
    listHeading: 'İçerik',
    treemapLabel: 'Klasör boyut haritası',
  },
  scan: {
    start: 'Taramayı başlat',
    rescan: 'Yeniden tara',
    scanning: 'Taranıyor…',
    progress: (files: number, bytes: number) => `${files.toLocaleString('tr-TR')} dosya · ${formatBytes(bytes)}`,
    done: (bytes: number, sec: number) => `Tarama bitti: ${formatBytes(bytes)} · ${seconds(sec)} sn`,
    failed: (message: string) => `Tarama başarısız: ${message}`,
    scanner: (name: string): string => scannerNames[name] ?? name,
    skipped: (n: number) => `${n.toLocaleString('tr-TR')} klasöre erişilemedi`,
    summary: (done: string, scanner: string, skipped: string | null) =>
      [done, scanner, skipped].filter(Boolean).join(' · '),
    fallbackStarted: 'Hızlı tarama başarısız oldu, klasör taramasına geçiliyor…',
    fallbackReason: (reason: string) => `Hızlı tarama hatası: ${reason}`,
  },
  elevation: {
    banner: 'Hızlı tarama için yönetici olarak yeniden başlat',
    button: 'Yönetici olarak yeniden başlat',
  },
  breadcrumb: { label: 'Konum' },
  item: {
    folder: 'Klasör',
    file: 'Dosya',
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
