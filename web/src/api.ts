import type {
  AppSettings,
  ComparisonResponse,
  DashboardResponse,
  ItemGroup,
  ItemHistoryResponse,
  ProductCategory,
  SearchResponse,
  TrackedItem,
  TrackedItemSource
} from './types';

const CLIENT_ID_STORAGE_KEY = 'wishpal_client_id';

function getClientId(): string {
  try {
    const existing = localStorage.getItem(CLIENT_ID_STORAGE_KEY);
    if (existing && /^[a-zA-Z0-9_-]{8,64}$/.test(existing)) {
      return existing;
    }
    const generated =
      typeof crypto !== 'undefined' && typeof crypto.randomUUID === 'function'
        ? crypto.randomUUID()
        : `wp-${Date.now().toString(36)}-${Math.random().toString(36).slice(2, 12)}`;
    localStorage.setItem(CLIENT_ID_STORAGE_KEY, generated);
    return generated;
  } catch {
    return 'wp-fallback-session';
  }
}

async function request<T>(path: string, init?: RequestInit): Promise<T> {
  const resp = await fetch(path, {
    headers: {
      'Content-Type': 'application/json',
      'X-WishPal-Client': getClientId(),
      ...(init?.headers ?? {})
    },
    ...init
  });

  if (!resp.ok) {
    let message = `Request failed (${resp.status})`;
    try {
      const data = await resp.json();
      if (data && typeof data.error === 'string') message = data.error;
    } catch {
      // ignore parse errors
    }
    throw new Error(message);
  }

  return resp.json() as Promise<T>;
}

export const api = {
  getDashboard: () => request<DashboardResponse>('/api/dashboard'),

  getItemHistory: (id: number) => request<ItemHistoryResponse>(`/api/items/${id}/history`),

  addItem: (url: string, category: ProductCategory) =>
    request<{ item: TrackedItem }>('/api/items', {
      method: 'POST',
      body: JSON.stringify({ url, category })
    }),

  checkItem: (id: number) =>
    request<{ success: boolean; item: TrackedItem }>(`/api/items/${id}/check`, { method: 'POST' }),

  checkAll: () => request<{ success: boolean }>('/api/items/check-all', { method: 'POST' }),

  updateItem: (
    id: number,
    patch: {
      isFavorite?: boolean;
      targetPriceCents?: number;
      clearTargetPrice?: boolean;
      priority?: number;
      notes?: string;
      title?: string;
      isMuted?: boolean;
    }
  ) =>
    request<{ item: TrackedItem }>(`/api/items/${id}`, {
      method: 'PATCH',
      body: JSON.stringify(patch)
    }),

  deleteItem: (id: number) =>
    request<{ deleted: boolean }>(`/api/items/${id}`, { method: 'DELETE' }),

  compareItem: (id: number) =>
    request<ComparisonResponse>(`/api/items/${id}/compare`, { method: 'POST' }),

  addSource: (
    itemId: number,
    payload: { sourceName?: string; url: string; knownPriceCents?: number | null; knownCurrency?: string | null }
  ) =>
    request<{ source: TrackedItemSource }>(`/api/items/${itemId}/sources`, {
      method: 'POST',
      body: JSON.stringify(payload)
    }),

  deleteSource: (sourceId: number) =>
    request<{ deleted: boolean }>(`/api/sources/${sourceId}`, { method: 'DELETE' }),

  search: (q: string, category: ProductCategory, maxResults: number, verifiedOnly: boolean) => {
    const params = new URLSearchParams({
      q,
      category,
      maxResults: String(maxResults),
      verifiedOnly: String(verifiedOnly)
    });
    return request<SearchResponse>(`/api/search?${params.toString()}`);
  },

  createGroup: (name: string, colorHex?: string) =>
    request<{ group: ItemGroup }>('/api/groups', {
      method: 'POST',
      body: JSON.stringify({ name, colorHex })
    }),

  updateGroup: (id: number, patch: { name?: string; excludeFromTotal?: boolean; colorHex?: string }) =>
    request<{ group: ItemGroup }>(`/api/groups/${id}`, {
      method: 'PATCH',
      body: JSON.stringify(patch)
    }),

  deleteGroup: (id: number) =>
    request<{ deleted: boolean }>(`/api/groups/${id}`, { method: 'DELETE' }),

  setGroupMembership: (groupId: number, itemId: number, isMember: boolean) =>
    request<{ updated: boolean }>(`/api/groups/${groupId}/items/${itemId}`, {
      method: 'PUT',
      body: JSON.stringify({ isMember })
    }),

  markAllNotificationsRead: () =>
    request<{ updated: boolean }>('/api/notifications/read-all', { method: 'POST' }),

  markNotificationRead: (id: number) =>
    request<{ updated: boolean }>(`/api/notifications/${id}/read`, { method: 'POST' }),

  saveSettings: (settings: AppSettings) =>
    request<{ settings: AppSettings }>('/api/settings', {
      method: 'PUT',
      body: JSON.stringify(settings)
    })
};
