import React, { useCallback, useEffect, useMemo, useState } from 'react';
import {
  ArrowLeft,
  Bell,
  ChevronDown,
  ChevronRight,
  Download,
  ExternalLink,
  Eye,
  EyeOff,
  FolderPlus,
  List,
  Plus,
  RefreshCw,
  Search,
  Settings,
  Star,
  Tag,
  Trash2
} from 'lucide-react';
import { api } from './api';
import { PriceChart } from './components/PriceChart';
import {
  ACCENT_PALETTES,
  CATEGORIES,
  formatMoney,
  getPaletteMeta,
  type AppSettings,
  type AppThemePreference,
  type ComparisonResponse,
  type DealNotification,
  type ItemGroup,
  type ItemHistoryResponse,
  type ProductCategory,
  type SearchResponse,
  type TrackedItem
} from './types';

type MobileTab = 'list' | 'search' | 'alerts' | 'settings';
type SortKey = 'recent' | 'az' | 'za' | 'priceAsc' | 'priceDesc' | 'priority';

interface BeforeInstallPromptEvent extends Event {
  prompt: () => Promise<void>;
  userChoice: Promise<{ outcome: 'accepted' | 'dismissed' }>;
}

const PRIORITY_COLORS = ['#94a3b8', '#22c55e', '#84cc16', '#eab308', '#f97316', '#ef4444'];

function resolveSystemDark(pref: AppThemePreference): boolean {
  if (pref === 'Dark') return true;
  if (pref === 'Light') return false;
  return window.matchMedia?.('(prefers-color-scheme: dark)').matches ?? true;
}

function isLikelyUrl(input: string): boolean {
  const trimmed = input.trim();
  if (!trimmed || trimmed.includes(' ')) return false;
  return /^https?:\/\//i.test(trimmed) || /^www\./i.test(trimmed) || /^[a-z0-9-]+(\.[a-z0-9-]+)+\/\S*/i.test(trimmed);
}

export default function App() {
  const [items, setItems] = useState<TrackedItem[]>([]);
  const [groups, setGroups] = useState<ItemGroup[]>([]);
  const [memberships, setMemberships] = useState<Record<string, number[]>>({});
  const [notifications, setNotifications] = useState<DealNotification[]>([]);
  const [unreadCount, setUnreadCount] = useState(0);
  const [settings, setSettings] = useState<AppSettings | null>(null);

  const [selectedItemId, setSelectedItemId] = useState<number | null>(null);
  const [history, setHistory] = useState<ItemHistoryResponse | null>(null);
  const [comparison, setComparison] = useState<ComparisonResponse | null>(null);
  const [isComparing, setIsComparing] = useState(false);

  const [mobileTab, setMobileTab] = useState<MobileTab>('list');
  const [desktopPanel, setDesktopPanel] = useState<'detail' | 'alerts' | 'settings'>('detail');
  const [showMobileDetail, setShowMobileDetail] = useState(false);

  const [listFilter, setListFilter] = useState('');
  const [sortKey, setSortKey] = useState<SortKey>('recent');
  const [collapsedGroups, setCollapsedGroups] = useState<Record<number, boolean>>({});
  const [favoritesCollapsed, setFavoritesCollapsed] = useState(false);
  const [newGroupName, setNewGroupName] = useState('');
  const [showNewGroupInput, setShowNewGroupInput] = useState(false);

  const [searchInput, setSearchInput] = useState('');
  const [searchCategory, setSearchCategory] = useState<ProductCategory>('All');
  const [searchResults, setSearchResults] = useState<SearchResponse | null>(null);
  const [retailExpanded, setRetailExpanded] = useState(true);
  const [usedExpanded, setUsedExpanded] = useState(false);

  const [isBusy, setIsBusy] = useState(false);
  const [statusMessage, setStatusMessage] = useState<string | null>(null);
  const [errorMessage, setErrorMessage] = useState<string | null>(null);

  const [notesDraft, setNotesDraft] = useState('');
  const [targetInput, setTargetInput] = useState('');
  const [installPrompt, setInstallPrompt] = useState<BeforeInstallPromptEvent | null>(null);
  const [isStandalone, setIsStandalone] = useState(false);
  const [installBannerDismissed, setInstallBannerDismissed] = useState(false);
  const [isIosSafari, setIsIosSafari] = useState(false);

  const activePalette = useMemo(() => getPaletteMeta(settings?.accentPalette), [settings?.accentPalette]);

  // Apply light/dark + accent theme live
  useEffect(() => {
    const applyAppearance = () => {
      const dark = resolveSystemDark(settings?.theme ?? 'System');
      document.documentElement.dataset.theme = dark ? 'dark' : 'light';
      document.documentElement.style.setProperty('--accent', activePalette.primary);
      document.documentElement.style.setProperty('--accent-soft', activePalette.soft);
      document.documentElement.style.setProperty('--accent-fg', activePalette.buttonFg);
      const iconUrl = `/icons/themes/${activePalette.assetKey}.png`;
      document.getElementById('favicon')?.setAttribute('href', iconUrl);
      document.getElementById('appleTouchIcon')?.setAttribute('href', iconUrl);
      document.getElementById('metaThemeColor')?.setAttribute('content', activePalette.primary);
    };

    applyAppearance();
    const mq = window.matchMedia?.('(prefers-color-scheme: dark)');
    mq?.addEventListener('change', applyAppearance);
    return () => mq?.removeEventListener('change', applyAppearance);
  }, [settings?.theme, activePalette]);

  // Capture PWA install prompt
  useEffect(() => {
    setIsStandalone(
      window.matchMedia?.('(display-mode: standalone)').matches ||
      (window.navigator as Navigator & { standalone?: boolean }).standalone === true
    );
    const ua = navigator.userAgent || '';
    setIsIosSafari(/iphone|ipad|ipod/i.test(ua) && /safari/i.test(ua) && !/crios|fxios|edgios/i.test(ua));
    try {
      if (localStorage.getItem('wishpal_hide_install_banner') === '1') {
        setInstallBannerDismissed(true);
      }
    } catch {
      // ignore storage errors
    }
    const handler = (e: Event) => {
      e.preventDefault();
      setInstallPrompt(e as BeforeInstallPromptEvent);
    };
    window.addEventListener('beforeinstallprompt', handler);
    return () => window.removeEventListener('beforeinstallprompt', handler);
  }, []);

  const loadDashboard = useCallback(async (preserveSelection = true) => {
    try {
      const data = await api.getDashboard();
      setItems(data.items);
      setGroups(data.groups);
      setMemberships(data.memberships);
      setNotifications(data.notifications);
      setUnreadCount(data.unreadCount);
      setSettings(data.settings);
      setSelectedItemId((prev) => {
        if (preserveSelection && prev != null && data.items.some((i) => i.id === prev)) return prev;
        return data.items[0]?.id ?? null;
      });
    } catch (err) {
      setErrorMessage(err instanceof Error ? err.message : 'Could not connect to WishPal API.');
    }
  }, []);

  useEffect(() => {
    loadDashboard();
  }, [loadDashboard]);

  const selectedItem = useMemo(
    () => items.find((i) => i.id === selectedItemId) ?? null,
    [items, selectedItemId]
  );

  useEffect(() => {
    if (!selectedItemId) {
      setHistory(null);
      setComparison(null);
      return;
    }
    let cancelled = false;
    setComparison(null);
    api.getItemHistory(selectedItemId)
      .then((res) => {
        if (!cancelled) {
          setHistory(res);
          setNotesDraft(res.item.notes ?? '');
          setTargetInput(res.item.targetPriceCents ? (res.item.targetPriceCents / 100).toFixed(2) : '');
        }
      })
      .catch(() => {
        if (!cancelled) setHistory(null);
      });
    return () => {
      cancelled = true;
    };
  }, [selectedItemId]);

  const sortItems = useCallback(
    (list: TrackedItem[]) => {
      const copy = [...list];
      switch (sortKey) {
        case 'az':
          return copy.sort((a, b) => a.title.localeCompare(b.title));
        case 'za':
          return copy.sort((a, b) => b.title.localeCompare(a.title));
        case 'priceAsc':
          return copy.sort((a, b) => (a.currentPriceCents ?? 99999999) - (b.currentPriceCents ?? 99999999));
        case 'priceDesc':
          return copy.sort((a, b) => (b.currentPriceCents ?? -1) - (a.currentPriceCents ?? -1));
        case 'priority':
          return copy.sort((a, b) => (b.priority || 0) - (a.priority || 0));
        default:
          return copy.sort((a, b) => b.createdUtc.localeCompare(a.createdUtc));
      }
    },
    [sortKey]
  );

  const filteredItems = useMemo(() => {
    const q = listFilter.trim().toLowerCase();
    const base = q ? items.filter((i) => i.title.toLowerCase().includes(q) || i.shopId.toLowerCase().includes(q)) : items;
    return sortItems(base);
  }, [items, listFilter, sortItems]);

  const favoriteItems = useMemo(() => filteredItems.filter((i) => i.isFavorite), [filteredItems]);

  const itemsInAnyGroup = useMemo(() => {
    const set = new Set<number>();
    Object.values(memberships).forEach((ids) => ids.forEach((id) => set.add(id)));
    return set;
  }, [memberships]);

  const ungroupedItems = useMemo(
    () => filteredItems.filter((i) => !i.isFavorite && !itemsInAnyGroup.has(i.id)),
    [filteredItems, itemsInAnyGroup]
  );

  const totalSumCents = useMemo(() => {
    const excludedGroupIds = new Set(groups.filter((g) => g.excludeFromTotal).map((g) => g.id));
    const includedItemIds = new Set<number>();
    items.forEach((item) => {
      const groupIdsForItem = Object.entries(memberships)
        .filter(([, list]) => list.includes(item.id))
        .map(([gid]) => Number(gid));
      if (groupIdsForItem.length === 0) {
        includedItemIds.add(item.id);
      } else if (groupIdsForItem.some((gid) => !excludedGroupIds.has(gid))) {
        includedItemIds.add(item.id);
      }
    });
    return items
      .filter((i) => includedItemIds.has(i.id) && i.currentPriceCents != null)
      .reduce((acc, i) => acc + (i.currentPriceCents ?? 0), 0);
  }, [items, groups, memberships]);

  const showToast = (msg: string) => {
    setErrorMessage(null);
    setStatusMessage(msg);
    setTimeout(() => setStatusMessage((cur) => (cur === msg ? null : cur)), 4000);
  };

  const handleTrackOrSearch = async (e?: React.FormEvent) => {
    e?.preventDefault();
    const q = searchInput.trim();
    if (!q) return;
    setErrorMessage(null);
    setIsBusy(true);
    try {
      if (isLikelyUrl(q)) {
        const res = await api.addItem(q, searchCategory);
        await loadDashboard(false);
        setSelectedItemId(res.item.id);
        setSearchResults(null);
        setDesktopPanel('detail');
        setShowMobileDetail(true);
        showToast(`Tracking "${res.item.title}"`);
      } else {
        const res = await api.search(
          q,
          searchCategory,
          settings?.maxResultsCount ?? 8,
          settings?.searchVerifiedStoresOnly ?? false
        );
        setSearchResults(res);
        setRetailExpanded(res.retail.length > 0);
        setUsedExpanded(res.retail.length === 0);
      }
    } catch (err) {
      setErrorMessage(err instanceof Error ? err.message : 'Search/track failed.');
    } finally {
      setIsBusy(false);
    }
  };

  const handleAddCandidate = async (url: string) => {
    setErrorMessage(null);
    setIsBusy(true);
    try {
      const res = await api.addItem(url, searchCategory);
      await loadDashboard(false);
      setSelectedItemId(res.item.id);
      setSearchResults(null);
      setDesktopPanel('detail');
      setShowMobileDetail(true);
      showToast(`Added "${res.item.title}"`);
    } catch (err) {
      setErrorMessage(err instanceof Error ? err.message : 'Could not add item.');
    } finally {
      setIsBusy(false);
    }
  };

  const handleRefreshAll = async () => {
    setIsBusy(true);
    try {
      await api.checkAll();
      await loadDashboard();
      if (selectedItemId) {
        setHistory(await api.getItemHistory(selectedItemId));
      }
      showToast('Checked all prices');
    } catch (err) {
      setErrorMessage(err instanceof Error ? err.message : 'Refresh failed.');
    } finally {
      setIsBusy(false);
    }
  };

  const handleRefreshItem = async () => {
    if (!selectedItem) return;
    setIsBusy(true);
    try {
      await api.checkItem(selectedItem.id);
      await loadDashboard();
      setHistory(await api.getItemHistory(selectedItem.id));
      showToast('Price refreshed');
    } catch (err) {
      setErrorMessage(err instanceof Error ? err.message : 'Refresh failed.');
    } finally {
      setIsBusy(false);
    }
  };

  const handleUpdateItem = async (patch: Parameters<typeof api.updateItem>[1]) => {
    if (!selectedItem) return;
    try {
      await api.updateItem(selectedItem.id, patch);
      await loadDashboard();
      setHistory(await api.getItemHistory(selectedItem.id));
    } catch (err) {
      setErrorMessage(err instanceof Error ? err.message : 'Update failed.');
    }
  };

  const handleDeleteItem = async () => {
    if (!selectedItem) return;
    try {
      await api.deleteItem(selectedItem.id);
      setShowMobileDetail(false);
      await loadDashboard(false);
      showToast('Removed from My List');
    } catch (err) {
      setErrorMessage(err instanceof Error ? err.message : 'Delete failed.');
    }
  };

  const handleCompare = async () => {
    if (!selectedItem) return;
    setIsComparing(true);
    try {
      const res = await api.compareItem(selectedItem.id);
      setComparison(res);
    } catch (err) {
      setErrorMessage(err instanceof Error ? err.message : 'Comparison failed.');
    } finally {
      setIsComparing(false);
    }
  };

  const handleAddSourceToChart = async (sourceName: string, url: string, priceCents: number, currency: string) => {
    if (!selectedItem) return;
    try {
      await api.addSource(selectedItem.id, {
        sourceName,
        url,
        knownPriceCents: priceCents,
        knownCurrency: currency
      });
      setHistory(await api.getItemHistory(selectedItem.id));
      showToast(`Added ${sourceName} to chart`);
    } catch (err) {
      setErrorMessage(err instanceof Error ? err.message : 'Could not add store to chart.');
    }
  };

  const handleCreateGroup = async (e?: React.FormEvent) => {
    e?.preventDefault();
    const name = newGroupName.trim();
    if (!name) return;
    try {
      await api.createGroup(name);
      setNewGroupName('');
      setShowNewGroupInput(false);
      await loadDashboard();
    } catch (err) {
      setErrorMessage(err instanceof Error ? err.message : 'Could not create group.');
    }
  };

  const handleUpdateSettings = async (patch: Partial<AppSettings>) => {
    if (!settings) return;
    const next = { ...settings, ...patch };
    setSettings(next);
    try {
      const res = await api.saveSettings(next);
      setSettings(res.settings);
    } catch (err) {
      setErrorMessage(err instanceof Error ? err.message : 'Could not save settings.');
    }
  };

  const handleInstallPwa = async () => {
    if (!installPrompt) return;
    await installPrompt.prompt();
    const choice = await installPrompt.userChoice;
    if (choice.outcome === 'accepted') {
      setInstallPrompt(null);
    }
  };

  const selectItem = (id: number) => {
    setSelectedItemId(id);
    setDesktopPanel('detail');
    setMobileTab('list');
    setShowMobileDetail(true);
  };

  const renderItemCard = (item: TrackedItem) => (
    <button
      key={item.id}
      type="button"
      className={selectedItemId === item.id ? 'item-card active' : 'item-card'}
      onClick={() => selectItem(item.id)}
    >
      {item.imageUrl ? (
        <img src={item.imageUrl} alt="" className="thumb" />
      ) : (
        <div className="thumb-placeholder">
          <Tag size={16} />
        </div>
      )}
      <div className="item-meta">
        <div className="item-title">{item.title}</div>
        <div className="item-price-row">
          <span className="item-price">{formatMoney(item.currentPriceCents, item.currency)}</span>
          {item.discountPercent != null && item.discountPercent > 0 && (
            <span className="discount-pill">-{item.discountPercent}%</span>
          )}
        </div>
        {item.priority > 0 && (
          <div className="priority-dots">
            {[1, 2, 3, 4, 5].map((lvl) => (
              <span
                key={lvl}
                className="priority-bar"
                style={{ background: lvl <= item.priority ? PRIORITY_COLORS[item.priority] : undefined }}
              />
            ))}
          </div>
        )}
      </div>
      <span
        className="icon-tiny-btn"
        onClick={(e) => {
          e.stopPropagation();
          api.updateItem(item.id, { isFavorite: !item.isFavorite }).then(() => loadDashboard());
        }}
        title={item.isFavorite ? 'Remove favourite' : 'Add to favourites'}
      >
        <Star size={14} fill={item.isFavorite ? '#f59e0b' : 'none'} color={item.isFavorite ? '#f59e0b' : 'currentColor'} />
      </span>
    </button>
  );

  const isSidebarHiddenMobile = mobileTab !== 'list' || showMobileDetail;
  const isMainHiddenMobile = mobileTab === 'list' && !showMobileDetail;

  const showAlerts = desktopPanel === 'alerts' || mobileTab === 'alerts';
  const showSettings = desktopPanel === 'settings' || mobileTab === 'settings';
  const showSearchFocus = mobileTab === 'search';

  const displayCurrency = settings?.displayCurrency || 'EUR';

  return (
    <div className="app-shell">
      <header className="topbar">
        <div className="topbar-left">
          {showMobileDetail && mobileTab === 'list' && (
            <button
              type="button"
              className="btn btn-icon mobile-back-btn"
              onClick={() => setShowMobileDetail(false)}
              title="Back to list"
            >
              <ArrowLeft size={16} />
            </button>
          )}
          <div className="brand-mark">
            <img src={`/icons/themes/${activePalette.assetKey}.png`} alt="WishPal" />
            <span>WishPal</span>
          </div>
        </div>

        <div className="topbar-right">
          {installPrompt && !isStandalone && (
            <button type="button" className="btn btn-primary" onClick={handleInstallPwa}>
              <Download size={14} />
              <span>Install App</span>
            </button>
          )}
          <button
            type="button"
            className="btn btn-icon"
            onClick={handleRefreshAll}
            disabled={isBusy}
            title="Check all prices now"
          >
            <RefreshCw size={15} />
          </button>
          <button
            type="button"
            className="btn btn-icon"
            onClick={() => {
              setDesktopPanel((p) => (p === 'alerts' ? 'detail' : 'alerts'));
              setMobileTab('alerts');
            }}
            title="Alerts"
          >
            <Bell size={15} />
            {unreadCount > 0 && <span className="badge-count">{unreadCount > 9 ? '9+' : unreadCount}</span>}
          </button>
          <button
            type="button"
            className="btn btn-icon"
            onClick={() => {
              setDesktopPanel((p) => (p === 'settings' ? 'detail' : 'settings'));
              setMobileTab('settings');
            }}
            title="Settings"
          >
            <Settings size={15} />
          </button>
        </div>
      </header>

      <div className="workspace">
        {/* Sidebar */}
        <aside className={isSidebarHiddenMobile ? 'sidebar mobile-hidden' : 'sidebar'}>
          <div className="sidebar-controls">
            <div className="search-inline">
              <Search size={14} />
              <input
                className="input"
                placeholder="Filter My List..."
                value={listFilter}
                onChange={(e) => setListFilter(e.target.value)}
              />
            </div>
            <div className="sidebar-row">
              <select
                className="select"
                value={sortKey}
                onChange={(e) => setSortKey(e.target.value as SortKey)}
              >
                <option value="recent">Recently Added</option>
                <option value="az">Name (A–Z)</option>
                <option value="za">Name (Z–A)</option>
                <option value="priceAsc">Price (Low–High)</option>
                <option value="priceDesc">Price (High–Low)</option>
                <option value="priority">Priority (High–Low)</option>
              </select>
              <button
                type="button"
                className="btn btn-icon"
                onClick={() => setShowNewGroupInput((v) => !v)}
                title="New group"
              >
                <FolderPlus size={15} />
              </button>
            </div>
            {showNewGroupInput && (
              <form className="sidebar-row" onSubmit={handleCreateGroup}>
                <input
                  className="input"
                  placeholder="Group name..."
                  value={newGroupName}
                  onChange={(e) => setNewGroupName(e.target.value)}
                  autoFocus
                />
                <button type="submit" className="btn btn-primary">Add</button>
              </form>
            )}
          </div>

          <div className="sidebar-list">
            {favoriteItems.length > 0 && (
              <div className="group-box">
                <button
                  type="button"
                  className="group-header"
                  onClick={() => setFavoritesCollapsed((v) => !v)}
                >
                  {favoritesCollapsed ? <ChevronRight size={14} /> : <ChevronDown size={14} />}
                  <Star size={13} fill="#f59e0b" color="#f59e0b" />
                  <span>Favourites ({favoriteItems.length})</span>
                </button>
                {!favoritesCollapsed && favoriteItems.map(renderItemCard)}
              </div>
            )}

            {groups.map((g) => {
              const memberIds = memberships[String(g.id)] ?? [];
              const gItems = filteredItems.filter((i) => memberIds.includes(i.id));
              const gSum = gItems.reduce((sum, i) => sum + (i.currentPriceCents ?? 0), 0);
              const collapsed = !!collapsedGroups[g.id];

              return (
                <div className="group-box" key={g.id}>
                  <div className="group-header" onClick={() => setCollapsedGroups((p) => ({ ...p, [g.id]: !p[g.id] }))}>
                    {collapsed ? <ChevronRight size={14} /> : <ChevronDown size={14} />}
                    <span className="dot" style={{ background: g.colorHex || '#60a5fa' }} />
                    <span style={{ overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}>
                      {g.name} ({gItems.length})
                    </span>
                    <span className="group-header-sum" style={{ opacity: g.excludeFromTotal ? 0.45 : 1 }}>
                      {formatMoney(gSum, displayCurrency)}
                    </span>
                    <span className="group-actions" onClick={(e) => e.stopPropagation()}>
                      <button
                        type="button"
                        className="icon-tiny-btn"
                        title={g.excludeFromTotal ? 'Include in total sum' : 'Exclude from total sum'}
                        onClick={() => api.updateGroup(g.id, { excludeFromTotal: !g.excludeFromTotal }).then(() => loadDashboard())}
                      >
                        {g.excludeFromTotal ? <EyeOff size={13} /> : <Eye size={13} />}
                      </button>
                      <button
                        type="button"
                        className="icon-tiny-btn"
                        title="Delete group"
                        onClick={() => api.deleteGroup(g.id).then(() => loadDashboard())}
                      >
                        <Trash2 size={12} />
                      </button>
                    </span>
                  </div>
                  {!collapsed && gItems.map(renderItemCard)}
                </div>
              );
            })}

            {ungroupedItems.length > 0 && (
              <div className="group-box">
                <div className="section-header">
                  <span>Items ({ungroupedItems.length})</span>
                </div>
                {ungroupedItems.map(renderItemCard)}
              </div>
            )}

            {items.length === 0 && (
              <div className="muted-sm" style={{ padding: '16px 8px', textAlign: 'center' }}>
                No items yet. Search or paste a URL to start tracking.
              </div>
            )}
          </div>

          <div className="sidebar-footer">
            <span>Total ({items.length})</span>
            <strong>{formatMoney(totalSumCents, displayCurrency)}</strong>
          </div>
        </aside>

        {/* Main Pane */}
        <main className={isMainHiddenMobile ? 'main-pane mobile-hidden' : 'main-pane'}>
          {errorMessage && <div className="alert-banner error">{errorMessage}</div>}
          {statusMessage && <div className="alert-banner">{statusMessage}</div>}
          {!isStandalone && !installBannerDismissed && (installPrompt || isIosSafari) && (
            <div className="install-banner">
              <div className="install-banner-text">
                <strong>Install WishPal</strong>
                <span>
                  {installPrompt
                    ? 'Add WishPal to your Home Screen or Desktop for full-screen access.'
                    : 'Tap Share → Add to Home Screen in Safari to use WishPal like an app.'}
                </span>
              </div>
              <div className="install-banner-actions">
                {installPrompt && (
                  <button type="button" className="btn btn-primary" onClick={handleInstallPwa}>
                    <Download size={14} />
                    <span>Install</span>
                  </button>
                )}
                <button
                  type="button"
                  className="btn"
                  onClick={() => {
                    setInstallBannerDismissed(true);
                    try {
                      localStorage.setItem('wishpal_hide_install_banner', '1');
                    } catch {
                      // ignore storage errors
                    }
                  }}
                >
                  Dismiss
                </button>
              </div>
            </div>
          )}

          {showAlerts ? (
            <div className="panel-grid">
              <div className="card">
                <div className="chart-toolbar">
                  <h2 className="chart-title" style={{ margin: 0 }}>Alerts ({unreadCount} unread)</h2>
                  <button
                    type="button"
                    className="btn"
                    onClick={() => api.markAllNotificationsRead().then(() => loadDashboard())}
                  >
                    Mark all read
                  </button>
                </div>
                {notifications.length === 0 ? (
                  <p className="muted-sm">No price alerts yet.</p>
                ) : (
                  <div style={{ display: 'flex', flexDirection: 'column', gap: 8 }}>
                    {notifications.map((n) => (
                      <div
                        key={n.id}
                        className="search-result-row"
                        style={{
                          gridTemplateColumns: '1fr auto',
                          opacity: n.isRead ? 0.65 : 1,
                          cursor: 'pointer'
                        }}
                        onClick={() => {
                          api.markNotificationRead(n.id).then(() => loadDashboard());
                          selectItem(n.itemId);
                        }}
                      >
                        <div>
                          <div className="item-title">{n.itemTitle || `Item #${n.itemId}`}</div>
                          <div className="muted-sm">
                            {n.kind} · {formatMoney(n.oldPriceCents, 'EUR')} → {formatMoney(n.newPriceCents, 'EUR')}
                            {n.discountPercent ? ` (-${n.discountPercent}%)` : ''}
                          </div>
                        </div>
                        <span className="muted-sm">{new Date(n.createdUtc).toLocaleDateString()}</span>
                      </div>
                    ))}
                  </div>
                )}
              </div>
            </div>
          ) : showSettings && settings ? (
            <div className="panel-grid">
              <div className="card">
                <h2 className="chart-title" style={{ margin: '0 0 14px' }}>Settings</h2>

                <div style={{ marginBottom: 16 }}>
                  <label className="field-label">Appearance</label>
                  <select
                    className="select"
                    value={settings.theme}
                    onChange={(e) => handleUpdateSettings({ theme: e.target.value as AppThemePreference })}
                  >
                    <option value="System">System</option>
                    <option value="Dark">Dark</option>
                    <option value="Light">Light</option>
                  </select>
                </div>

                <div style={{ marginBottom: 16 }}>
                  <label className="field-label">Color Theme &amp; Icon ({activePalette.name})</label>
                  <div className="theme-grid">
                    {ACCENT_PALETTES.map((p) => (
                      <button
                        key={p.id}
                        type="button"
                        className={settings.accentPalette === p.id ? 'theme-tile active' : 'theme-tile'}
                        onClick={() => handleUpdateSettings({ accentPalette: p.id })}
                      >
                        <img src={`/icons/themes/${p.assetKey}.png`} alt={p.name} />
                        <span>{p.name}</span>
                      </button>
                    ))}
                  </div>
                </div>

                <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: 10, marginBottom: 16 }}>
                  <div>
                    <label className="field-label">Check interval (hours)</label>
                    <select
                      className="select"
                      value={settings.checkIntervalHours}
                      onChange={(e) => handleUpdateSettings({ checkIntervalHours: Number(e.target.value) })}
                    >
                      <option value={1}>Every 1h</option>
                      <option value={6}>Every 6h</option>
                      <option value={12}>Every 12h</option>
                      <option value={24}>Every 24h</option>
                    </select>
                  </div>
                  <div>
                    <label className="field-label">Display currency</label>
                    <select
                      className="select"
                      value={settings.displayCurrency}
                      onChange={(e) => handleUpdateSettings({ displayCurrency: e.target.value })}
                    >
                      <option value="EUR">EUR</option>
                      <option value="USD">USD</option>
                      <option value="GBP">GBP</option>
                    </select>
                  </div>
                </div>

                <label className="checkbox-label" style={{ marginBottom: 8 }}>
                  <input
                    type="checkbox"
                    checked={settings.searchVerifiedStoresOnly}
                    onChange={(e) => handleUpdateSettings({ searchVerifiedStoresOnly: e.target.checked })}
                  />
                  <span>Verified stores only in search (URL paste still supports any store)</span>
                </label>

                <label className="checkbox-label">
                  <input
                    type="checkbox"
                    checked={settings.historicalLowOnly}
                    onChange={(e) => handleUpdateSettings({ historicalLowOnly: e.target.checked })}
                  />
                  <span>Notify on historical lows only</span>
                </label>
              </div>

              <div className="card">
                <h3 className="chart-title" style={{ margin: '0 0 6px' }}>Install on Phone or Desktop</h3>
                <p className="muted-sm" style={{ margin: '0 0 10px' }}>
                  On <strong>iPhone / iPad Safari</strong>, tap <strong>Share → Add to Home Screen</strong>.
                  On <strong>Android Chrome</strong> or desktop Chrome/Edge, use the install icon in your address bar
                  {installPrompt ? ' or click Install App above.' : '.'}
                </p>
                <a
                  className="btn"
                  href="https://github.com/Riba007Z/WishPal/issues/new?title=Unsupported+store+request"
                  target="_blank"
                  rel="noreferrer"
                >
                  <ExternalLink size={14} />
                  <span>Report Unsupported Store</span>
                </a>
              </div>
            </div>
          ) : (
            <>
              {/* Track / Search Bar */}
              <div className="card">
                <form className="track-bar" onSubmit={handleTrackOrSearch}>
                  <select
                    className="select"
                    value={searchCategory}
                    onChange={(e) => setSearchCategory(e.target.value as ProductCategory)}
                  >
                    {CATEGORIES.map((c) => (
                      <option key={c} value={c}>{c}</option>
                    ))}
                  </select>
                  <input
                    className="input"
                    placeholder="Paste product URL or type a product name to search..."
                    value={searchInput}
                    onChange={(e) => setSearchInput(e.target.value)}
                  />
                  <button type="submit" className="btn btn-primary" disabled={isBusy}>
                    <Plus size={15} />
                    <span>{isBusy ? 'Working...' : 'Track / Search'}</span>
                  </button>
                </form>

                {settings && (
                  <div className="search-options-row">
                    <label className="checkbox-label">
                      <input
                        type="checkbox"
                        checked={settings.searchVerifiedStoresOnly}
                        onChange={(e) => handleUpdateSettings({ searchVerifiedStoresOnly: e.target.checked })}
                      />
                      <span>Verified stores only</span>
                    </label>
                    <a
                      className="muted-sm"
                      href="https://github.com/Riba007Z/WishPal/issues/new?title=Unsupported+store+request"
                      target="_blank"
                      rel="noreferrer"
                    >
                      Report unsupported store
                    </a>
                  </div>
                )}

                {searchResults && (
                  <>
                    <div className="accordion">
                      <button
                        type="button"
                        className="accordion-head"
                        onClick={() => setRetailExpanded((v) => !v)}
                      >
                        <span>Retail &amp; New Shops ({searchResults.retail.length})</span>
                        {retailExpanded ? <ChevronDown size={15} /> : <ChevronRight size={15} />}
                      </button>
                      {retailExpanded && (
                        <div className="accordion-body">
                          {searchResults.retail.length === 0 ? (
                            <div className="muted-sm">No retail matches found.</div>
                          ) : (
                            searchResults.retail.map((r) => (
                              <div className="search-result-row" key={r.url}>
                                {r.imageUrl ? (
                                  <img src={r.imageUrl} alt="" className="thumb" style={{ width: 38, height: 38 }} />
                                ) : (
                                  <div className="thumb-placeholder" style={{ width: 38, height: 38 }}><Tag size={14} /></div>
                                )}
                                <div className="item-meta">
                                  <div className="item-title">{r.title}</div>
                                  <div className="muted-sm">
                                    {r.sourceName} · {formatMoney(r.priceCents, r.currency)}
                                  </div>
                                </div>
                                <button type="button" className="btn btn-primary" onClick={() => handleAddCandidate(r.url)}>
                                  Track
                                </button>
                              </div>
                            ))
                          )}
                        </div>
                      )}
                    </div>

                    <div className="accordion">
                      <button
                        type="button"
                        className="accordion-head"
                        onClick={() => setUsedExpanded((v) => !v)}
                      >
                        <span>Used &amp; Second-Hand ({searchResults.used.length})</span>
                        {usedExpanded ? <ChevronDown size={15} /> : <ChevronRight size={15} />}
                      </button>
                      {usedExpanded && (
                        <div className="accordion-body">
                          {searchResults.used.map((u) => (
                            <div className="search-result-row" key={u.url}>
                              {u.imageUrl ? (
                                <img src={u.imageUrl} alt="" className="thumb" style={{ width: 38, height: 38 }} />
                              ) : (
                                <div className="thumb-placeholder" style={{ width: 38, height: 38 }}><Tag size={14} /></div>
                              )}
                              <div className="item-meta">
                                <div className="item-title">{u.title}</div>
                                <div className="muted-sm">
                                  {u.sourceName} · {formatMoney(u.priceCents, u.currency)}
                                </div>
                              </div>
                              <button type="button" className="btn" onClick={() => handleAddCandidate(u.url)}>
                                Track
                              </button>
                            </div>
                          ))}
                          <div className="used-links">
                            {searchResults.usedLinks.map((lnk) => (
                              <a key={lnk.url} href={lnk.url} target="_blank" rel="noreferrer" className="btn">
                                <ExternalLink size={12} />
                                <span>{lnk.label}</span>
                              </a>
                            ))}
                          </div>
                        </div>
                      )}
                    </div>
                  </>
                )}
              </div>

              {!showSearchFocus && selectedItem ? (
                <>
                  {/* Product Detail Card */}
                  <div className="card">
                    <div className="detail-top">
                      {selectedItem.imageUrl ? (
                        <img src={selectedItem.imageUrl} alt="" className="detail-img" />
                      ) : (
                        <div className="thumb-placeholder" style={{ width: 88, height: 88 }}>
                          <Tag size={28} />
                        </div>
                      )}
                      <div style={{ minWidth: 0 }}>
                        <h2 className="detail-title">{selectedItem.title}</h2>
                        <div className="detail-sub">
                          {selectedItem.shopId} · {selectedItem.category}
                          {selectedItem.lastCheckedUtc ? ` · Checked ${new Date(selectedItem.lastCheckedUtc).toLocaleString()}` : ''}
                        </div>
                        <div className="detail-price-line">
                          <span className="big-price">
                            {formatMoney(selectedItem.currentPriceCents, selectedItem.currency)}
                          </span>
                          {selectedItem.originalPriceCents != null && selectedItem.originalPriceCents > (selectedItem.currentPriceCents ?? 0) && (
                            <span className="strike-price">
                              {formatMoney(selectedItem.originalPriceCents, selectedItem.currency)}
                            </span>
                          )}
                          {selectedItem.discountPercent != null && selectedItem.discountPercent > 0 && (
                            <span className="discount-pill">-{selectedItem.discountPercent}%</span>
                          )}
                        </div>
                      </div>
                    </div>

                    <div className="action-row">
                      <a href={selectedItem.url} target="_blank" rel="noreferrer" className="btn">
                        <ExternalLink size={14} />
                        <span>Open Store</span>
                      </a>
                      <button type="button" className="btn btn-primary" onClick={handleCompare} disabled={isComparing}>
                        <Search size={14} />
                        <span>{isComparing ? 'Comparing...' : 'See other options'}</span>
                      </button>
                      <button type="button" className="btn" onClick={handleRefreshItem} disabled={isBusy}>
                        <RefreshCw size={14} />
                        <span>Refresh</span>
                      </button>
                      <button
                        type="button"
                        className="btn"
                        onClick={() => handleUpdateItem({ isFavorite: !selectedItem.isFavorite })}
                      >
                        <Star
                          size={14}
                          fill={selectedItem.isFavorite ? '#f59e0b' : 'none'}
                          color={selectedItem.isFavorite ? '#f59e0b' : 'currentColor'}
                        />
                        <span>{selectedItem.isFavorite ? 'Favourited' : 'Favourite'}</span>
                      </button>
                      <button type="button" className="btn btn-danger" onClick={handleDeleteItem}>
                        <Trash2 size={14} />
                        <span>Remove</span>
                      </button>
                    </div>

                    <div className="detail-extras">
                      <div>
                        <label className="field-label">Target Price Alert ({selectedItem.currency})</label>
                        <div className="sidebar-row">
                          <input
                            className="input"
                            placeholder="e.g. 65.00"
                            value={targetInput}
                            onChange={(e) => setTargetInput(e.target.value)}
                          />
                          <button
                            type="button"
                            className="btn"
                            onClick={() => {
                              const parsed = Number(targetInput.replace(',', '.'));
                              if (!targetInput.trim()) {
                                handleUpdateItem({ clearTargetPrice: true });
                              } else if (!Number.isNaN(parsed) && parsed > 0) {
                                handleUpdateItem({ targetPriceCents: Math.round(parsed * 100) });
                              }
                            }}
                          >
                            Set
                          </button>
                        </div>
                      </div>

                      <div>
                        <label className="field-label">Priority (1–5)</label>
                        <div className="priority-picker">
                          {[0, 1, 2, 3, 4, 5].map((lvl) => (
                            <button
                              key={lvl}
                              type="button"
                              className={selectedItem.priority === lvl ? 'prio-btn active' : 'prio-btn'}
                              style={
                                selectedItem.priority === lvl
                                  ? { background: PRIORITY_COLORS[lvl] }
                                  : undefined
                              }
                              onClick={() => handleUpdateItem({ priority: lvl })}
                            >
                              {lvl === 0 ? '–' : lvl}
                            </button>
                          ))}
                        </div>
                      </div>

                      {groups.length > 0 && (
                        <div>
                          <label className="field-label">Groups</label>
                          <div style={{ display: 'flex', flexWrap: 'wrap', gap: 6 }}>
                            {groups.map((g) => {
                              const isMember = (memberships[String(g.id)] ?? []).includes(selectedItem.id);
                              return (
                                <button
                                  key={g.id}
                                  type="button"
                                  className={isMember ? 'btn btn-primary' : 'btn'}
                                  style={{ height: 28, fontSize: 11.5 }}
                                  onClick={() => api.setGroupMembership(g.id, selectedItem.id, !isMember).then(() => loadDashboard())}
                                >
                                  {g.name}
                                </button>
                              );
                            })}
                          </div>
                        </div>
                      )}

                      <div style={{ gridColumn: '1 / -1' }}>
                        <label className="field-label">Notes</label>
                        <textarea
                          className="textarea"
                          rows={2}
                          placeholder="Add personal notes..."
                          value={notesDraft}
                          onChange={(e) => setNotesDraft(e.target.value)}
                          onBlur={() => {
                            if (notesDraft !== (selectedItem.notes ?? '')) {
                              handleUpdateItem({ notes: notesDraft });
                            }
                          }}
                        />
                      </div>
                    </div>
                  </div>

                  {/* Interactive Multi-Store Price Chart */}
                  <PriceChart
                    primaryLabel={selectedItem.shopId}
                    primaryColor={activePalette.primary}
                    currency={selectedItem.currency}
                    points={history?.points ?? []}
                    sources={history?.sources ?? []}
                    targetPriceCents={selectedItem.targetPriceCents}
                    onSetTargetPrice={(cents) => {
                      if (cents == null) {
                        handleUpdateItem({ clearTargetPrice: true });
                      } else {
                        setTargetInput((cents / 100).toFixed(2));
                        handleUpdateItem({ targetPriceCents: cents });
                      }
                    }}
                    onDeleteSource={async (sourceId) => {
                      await api.deleteSource(sourceId);
                      setHistory(await api.getItemHistory(selectedItem.id));
                    }}
                  />

                  {/* Compare Other Stores Panel */}
                  {comparison && (
                    <div className="card">
                      <h3 className="chart-title" style={{ margin: '0 0 10px' }}>
                        Other Store Options ({comparison.topOffers.length})
                      </h3>
                      {comparison.topOffers.length === 0 ? (
                        <p className="muted-sm">{comparison.errorMessage || 'No comparable offers found.'}</p>
                      ) : (
                        <div style={{ display: 'flex', flexDirection: 'column', gap: 8 }}>
                          {comparison.topOffers.map((o) => (
                            <div className="search-result-row" key={`${o.sellerName}-${o.offerPageUrl}`} style={{ gridTemplateColumns: '1fr auto auto' }}>
                              <div className="item-meta">
                                <div className="item-title">{o.sellerName}</div>
                                <div className="item-price-row">
                                  <span className="item-price">{formatMoney(o.priceCents, o.currency)}</span>
                                  {o.savingsPercentVsTracked != null && o.savingsPercentVsTracked > 0 && (
                                    <span className="discount-pill">Save {o.savingsPercentVsTracked}%</span>
                                  )}
                                </div>
                              </div>
                              <button
                                type="button"
                                className="btn"
                                onClick={() => handleAddSourceToChart(o.sellerName, o.offerPageUrl, o.priceCents, o.currency)}
                              >
                                + Chart
                              </button>
                              <a href={o.offerPageUrl} target="_blank" rel="noreferrer" className="btn">
                                <ExternalLink size={13} />
                              </a>
                            </div>
                          ))}
                        </div>
                      )}
                      {comparison.quickSearchLinks && comparison.quickSearchLinks.length > 0 && (
                        <div className="used-links" style={{ marginTop: 10 }}>
                          {comparison.quickSearchLinks.map((lnk) => (
                            <a key={lnk.url} href={lnk.url} target="_blank" rel="noreferrer" className="btn">
                              <ExternalLink size={12} />
                              <span>{lnk.label}</span>
                            </a>
                          ))}
                        </div>
                      )}
                    </div>
                  )}
                </>
              ) : !showSearchFocus && items.length === 0 ? (
                <div className="card empty-state">
                  <img
                    src={`/icons/themes/${activePalette.assetKey}.png`}
                    alt="WishPal"
                    style={{ width: 48, height: 48, borderRadius: 12 }}
                  />
                  <h2>Welcome to WishPal</h2>
                  <p>Track prices across online stores and compare them on one chart.</p>
                  <div className="step-list">
                    <div className="step-row">
                      <span className="step-num">1</span>
                      <span>Paste any product URL or search by name in the bar above.</span>
                    </div>
                    <div className="step-row">
                      <span className="step-num">2</span>
                      <span>Click directly on the price chart to set a target alert line.</span>
                    </div>
                    <div className="step-row">
                      <span className="step-num">3</span>
                      <span>Check Alerts for price drops, target hits, and historical lows.</span>
                    </div>
                  </div>
                </div>
              ) : null}
            </>
          )}
        </main>
      </div>

      {/* Mobile Bottom Navigation */}
      <nav className="mobile-nav" aria-label="Main navigation">
        <button
          type="button"
          className={mobileTab === 'list' ? 'mobile-tab active' : 'mobile-tab'}
          onClick={() => {
            setMobileTab('list');
            setDesktopPanel('detail');
            setShowMobileDetail(false);
          }}
        >
          <List size={19} />
          <span>My List</span>
        </button>
        <button
          type="button"
          className={mobileTab === 'search' ? 'mobile-tab active' : 'mobile-tab'}
          onClick={() => {
            setMobileTab('search');
            setDesktopPanel('detail');
          }}
        >
          <Search size={19} />
          <span>Search</span>
        </button>
        <button
          type="button"
          className={mobileTab === 'alerts' ? 'mobile-tab active' : 'mobile-tab'}
          onClick={() => {
            setMobileTab('alerts');
            setDesktopPanel('alerts');
          }}
        >
          <Bell size={19} />
          <span>Alerts</span>
          {unreadCount > 0 && <span className="badge-count" style={{ top: 4, right: '22%' }}>{unreadCount > 9 ? '9+' : unreadCount}</span>}
        </button>
        <button
          type="button"
          className={mobileTab === 'settings' ? 'mobile-tab active' : 'mobile-tab'}
          onClick={() => {
            setMobileTab('settings');
            setDesktopPanel('settings');
          }}
        >
          <Settings size={19} />
          <span>Settings</span>
        </button>
      </nav>
    </div>
  );
}
