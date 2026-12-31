import { create } from 'zustand';
import toast from 'react-hot-toast';
import * as favoritesApi from '@/api/favorites';
import type { FavoriteHotel } from '@/api/favorites';
import { httpStatus } from '@/api/httpError';
import { useUIStore } from '@/store/uiStore';

type FavoritesState = {
  favoriteIds: string[];
  favoriteHotels: FavoriteHotel[];
  isLoading: boolean;
  error: string | null;
  count: number;
  toggleFavorite: (hotelId: string, hotel?: FavoriteHotel) => void;
  isFavorite: (hotelId: string) => boolean;
  loadFavorites: () => Promise<void>;
};

export const useFavoritesStore = create<FavoritesState>((set, get) => ({
  favoriteIds: [],
  favoriteHotels: [],
  isLoading: false,
  error: null,
  count: 0,

  toggleFavorite: (hotelId, hotel) => {
    const { favoriteIds, favoriteHotels } = get();
    const isCurrent = favoriteIds.includes(hotelId);

    if (isCurrent) {
      const nextIds = favoriteIds.filter((id) => id !== hotelId);
      const nextHotels = favoriteHotels.filter((item) => item.hotelId !== hotelId);
      set({ favoriteIds: nextIds, favoriteHotels: nextHotels, count: nextIds.length });
      Promise.resolve(favoritesApi.removeFavorite(hotelId)).catch(() => {
        set({ favoriteIds, favoriteHotels, count: favoriteIds.length });
        toast.error('Не удалось удалить из избранного');
      });
    } else {
      const nextIds = [...favoriteIds, hotelId];
      const nextHotels = hotel ? [...favoriteHotels, hotel] : favoriteHotels;
      set({ favoriteIds: nextIds, favoriteHotels: nextHotels, count: nextIds.length });
      Promise.resolve(favoritesApi.addFavorite(hotelId)).catch((err: unknown) => {
        const status = httpStatus(err);
        if (status === 409) return;
        set({ favoriteIds, favoriteHotels, count: favoriteIds.length });
        if (status === 401) toast.error('Войдите, чтобы добавить в избранное');
        else if (status === 404) toast.error('Отель не найден');
        else toast.error('Не удалось добавить в избранное');
      });
    }
  },

  isFavorite: (hotelId) => get().favoriteIds.includes(hotelId),

  loadFavorites: async () => {
    set({ isLoading: true, error: null });
    try {
      const hotels = await favoritesApi.getFavorites();
      const ids = hotels.map((item) => item.hotelId);
      set({ favoriteIds: ids, favoriteHotels: hotels, count: ids.length, error: null });
    } catch {
      set({ error: 'Не удалось загрузить избранное' });
      if (useUIStore.getState().authIntent?.type !== 'favorite') {
        toast.error('Не удалось загрузить избранное');
      }
    } finally {
      set({ isLoading: false });
    }
  },
}));
