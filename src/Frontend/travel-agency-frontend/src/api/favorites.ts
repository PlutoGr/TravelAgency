import { apiClient } from './client';
import { getSupplyHotel, type HotelCard } from './supplyHotels';
import { httpStatus } from './httpError';

export interface FavoriteHotel {
  hotelId: string;
  name: string;
  country: string;
  resort: string;
  stars: number | null;
  missing: boolean;
}

interface FavoriteDto {
  id: string;
  userId: string;
  hotelId: string;
  tourId: string | null;
  addedAt: string;
}

function fallbackHotel(hotelId: string): FavoriteHotel {
  return {
    hotelId,
    name: 'Отель недоступен',
    country: '',
    resort: '',
    stars: null,
    missing: true,
  };
}

function fromCard(card: HotelCard): FavoriteHotel {
  return {
    hotelId: card.hotelId,
    name: card.name,
    country: card.country,
    resort: card.resort,
    stars: card.stars,
    missing: false,
  };
}

async function loadHotel(hotelId: string): Promise<FavoriteHotel> {
  try {
    return fromCard(await getSupplyHotel(hotelId));
  } catch (error) {
    if (httpStatus(error) === 404) return fallbackHotel(hotelId);
    throw error;
  }
}

/**
 * Избранное: id отеля из Booking, карточка из Supplier.
 * Нет пакетного метода: карточки грузятся по одному, 404 даёт запасную запись.
 */
export async function getFavorites(): Promise<FavoriteHotel[]> {
  const { data } = await apiClient.get<FavoriteDto[]>('/favorites');
  const ids = (data ?? []).map((favorite) => favorite.hotelId).filter(Boolean);
  if (ids.length === 0) return [];
  return Promise.all(ids.map((id) => loadHotel(id)));
}

export async function addFavorite(hotelId: string): Promise<void> {
  await apiClient.post(`/favorites/${hotelId}`);
}

export async function removeFavorite(hotelId: string): Promise<void> {
  await apiClient.delete(`/favorites/${hotelId}`);
}
