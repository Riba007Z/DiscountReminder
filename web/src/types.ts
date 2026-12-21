export type AppThemePreference = 'System' | 'Dark' | 'Light';

export type AccentPalette =
  | 'EmeraldTeal'
  | 'ObsidianEmerald'
  | 'SunsetCoral'
  | 'RoyalBlue'
  | 'ElectricViolet'
  | 'AmberGold'
  | 'MonoDark'
  | 'MonoLight';

export type ProductCategory = 'All' | 'Tech' | 'Gaming' | 'Audio' | 'Sports' | 'Home' | 'Fashion';

export interface PaletteMeta {
  id: AccentPalette;
  name: string;
  assetKey: string;
  primary: string;
  secondary: string;
  soft: string;
  buttonFg: string;
}

export const ACCENT_PALETTES: PaletteMeta[] = [
  { id: 'EmeraldTeal', name: 'Emerald Teal', assetKey: 'emerald_teal', primary: '#10b981', secondary: '#0ea5e9', soft: 'rgba(16, 185, 129, 0.14)', buttonFg: '#ffffff' },
  { id: 'ObsidianEmerald', name: 'Obsidian Emerald', assetKey: 'obsidian_emerald', primary: '#16c987', secondary: '#0ba86e', soft: 'rgba(22, 201, 135, 0.14)', buttonFg: '#0c1218' },
  { id: 'SunsetCoral', name: 'Sunset Coral', assetKey: 'sunset_coral', primary: '#ff764e', secondary: '#ff9f43', soft: 'rgba(255, 118, 78, 0.15)', buttonFg: '#ffffff' },
  { id: 'RoyalBlue', name: 'Royal Blue', assetKey: 'royal_blue', primary: '#3898ff', secondary: '#06b6d4', soft: 'rgba(56, 152, 255, 0.15)', buttonFg: '#ffffff' },
  { id: 'ElectricViolet', name: 'Electric Violet', assetKey: 'electric_violet', primary: '#a855f7', secondary: '#ec4899', soft: 'rgba(168, 85, 247, 0.15)', buttonFg: '#ffffff' },
  { id: 'AmberGold', name: 'Amber Gold', assetKey: 'amber_gold', primary: '#f59e0b', secondary: '#ef4444', soft: 'rgba(245, 158, 11, 0.15)', buttonFg: '#140e08' },
  { id: 'MonoDark', name: 'Mono Black', assetKey: 'mono_dark', primary: '#f0f0f4', secondary: '#a1a1aa', soft: 'rgba(161, 161, 170, 0.18)', buttonFg: '#0f0f12' },
  { id: 'MonoLight', name: 'Mono White', assetKey: 'mono_light', primary: '#e4e4ea', secondary: '#a1a1aa', soft: 'rgba(161, 161, 170, 0.18)', buttonFg: '#0f0f12' }
];

export const CATEGORIES: ProductCategory[] = ['All', 'Tech', 'Gaming', 'Audio', 'Sports', 'Home', 'Fashion'];

export function getPaletteMeta(id?: AccentPalette): PaletteMeta {
  return ACCENT_PALETTES.find((p) => p.id === id) ?? ACCENT_PALETTES[0];
}

export interface TrackedItem {
  id: number;
  shopId: string;
  externalId: string;
  url: string;
  title: string;
  imageUrl?: string | null;
  currency: string;
  currentPriceCents?: number | null;
  originalPriceCents?: number | null;
  discountPercent?: number | null;
  lowestPriceCents?: number | null;
  lastNotifiedPriceCents?: number | null;
  lastCheckedUtc?: string | null;
  lastError?: string | null;
  createdUtc: string;
  category: ProductCategory;
  isFavorite: boolean;
  groupId?: number | null;
  targetPriceCents?: number | null;
  priority: number;
  notes?: string | null;
  ean?: string | null;
  isMuted?: boolean;
  isInStock?: boolean;
}

export interface ItemGroup {
  id: number;
  name: string;
  createdUtc: string;
  excludeFromTotal: boolean;
  colorHex: string;
}

export interface PricePoint {
  id: number;
  itemId: number;
  recordedDate: string;
  priceCents: number;
  recordedUtc: string;
}

export interface TrackedItemSource {
  id: number;
  itemId: number;
  sourceName: string;
  url: string;
  colorHex: string;
  currency: string;
  currentPriceCents?: number | null;
  lastCheckedUtc?: string | null;
  createdUtc: string;
}

export interface SourcePricePoint {
  id: number;
  sourceId: number;
  recordedDate: string;
  priceCents: number;
  recordedUtc: string;
}

export interface SourceHistoryPayload {
  source: TrackedItemSource;
  points: SourcePricePoint[];
}

export interface ItemHistoryResponse {
  item: TrackedItem;
  points: PricePoint[];
  sources: SourceHistoryPayload[];
}

export interface DealNotification {
  id: number;
  itemId: number;
  itemTitle?: string | null;
  itemUrl?: string | null;
  kind: string;
  oldPriceCents?: number | null;
  newPriceCents?: number | null;
  discountPercent?: number | null;
  isRead: boolean;
  createdUtc: string;
}

export interface AppSettings {
  checkIntervalHours: number;
  theme: AppThemePreference;
  historicalLowOnly: boolean;
  regionCode: string;
  manualBrowserCapture: boolean;
  maxResultsCount: number;
  sortOption: string;
  minDropPercent: number;
  widgetWidth: number;
  widgetHeight: number;
  permanentFullScreen: boolean;
  displayCurrency: string;
  uiScaleLevel: number;
  chartHeight: number;
  sidebarWidth: number;
  viewLayout?: unknown;
  accentPalette: AccentPalette;
  searchVerifiedStoresOnly: boolean;
}

export interface DashboardResponse {
  items: TrackedItem[];
  groups: ItemGroup[];
  memberships: Record<string, number[]>;
  settings: AppSettings;
  notifications: DealNotification[];
  unreadCount: number;
}

export interface ProductSearchCandidate {
  title: string;
  url: string;
  sourceName: string;
  imageUrl?: string | null;
  priceCents?: number | null;
  currency: string;
  matchScore?: number;
}

export interface QuickSearchLink {
  label: string;
  url: string;
}

export interface SearchResponse {
  retail: ProductSearchCandidate[];
  used: ProductSearchCandidate[];
  usedLinks: QuickSearchLink[];
}

export interface ComparisonOffer {
  rank: number;
  sellerName: string;
  priceCents: number;
  currency: string;
  savingsPercentVsTracked?: number | null;
  savingsCentsVsTracked?: number | null;
  offerPageUrl: string;
}

export interface ComparisonResponse {
  isSuccess: boolean;
  matchedProductName?: string | null;
  totalOffersFound: number;
  topOffers: ComparisonOffer[];
  comparisonPageUrl?: string | null;
  errorMessage?: string | null;
  quickSearchLinks?: QuickSearchLink[] | null;
}

export function formatMoney(cents?: number | null, currency = 'EUR'): string {
  if (cents == null || Number.isNaN(cents)) return '—';
  const amount = cents / 100;
  try {
    return new Intl.NumberFormat(undefined, {
      style: 'currency',
      currency: currency || 'EUR'
    }).format(amount);
  } catch {
    return `${amount.toFixed(2)} ${currency}`;
  }
}
