import { Link, useSearchParams } from 'react-router-dom';
import { motion, AnimatePresence } from 'framer-motion';
import { Heart, MapPin } from 'lucide-react';
import clsx from 'clsx';
import { Card, StarRating } from '@/components/ui';
import { useFavoritesStore } from '@/store/favoritesStore';
import { useAuthStore } from '@/store/authStore';
import { useUIStore } from '@/store/uiStore';
import { formatFromMoney } from '@/utils/format';
import { PRICE_ON_REQUEST } from '@/utils/supplyLabels';
import type { FavoriteHotel } from '@/api/favorites';
import type { HotelListItem } from '@/api/supplyHotels';

interface HotelCardProps {
  hotel: HotelListItem | FavoriteHotel;
  priceFrom?: HotelListItem['priceFrom'];
  countryName?: string;
  href?: string;
}

function hotelHref(hotelId: string, search: URLSearchParams): string {
  const next = new URLSearchParams();
  const countryId = search.get('countryId');
  const departureCityId = search.get('departureCityId');
  if (countryId) next.set('countryId', countryId);
  if (departureCityId) next.set('departureCityId', departureCityId);
  const query = next.toString();
  return query ? `/tours/${hotelId}?${query}` : `/tours/${hotelId}`;
}

export default function HotelCard({ hotel, priceFrom, countryName, href: hrefProp }: HotelCardProps) {
  const [searchParams] = useSearchParams();
  const { toggleFavorite, isFavorite } = useFavoritesStore();
  const isAuthenticated = useAuthStore((s) => s.isAuthenticated);
  const openAuthModal = useUIStore((s) => s.openAuthModal);
  const favorite = isFavorite(hotel.hotelId);
  const missing = 'missing' in hotel && hotel.missing;
  const href = hrefProp ?? hotelHref(hotel.hotelId, searchParams);
  const snapshot: FavoriteHotel = {
    hotelId: hotel.hotelId,
    name: hotel.name,
    country: 'country' in hotel ? hotel.country : (countryName ?? ''),
    resort: hotel.resort,
    stars: hotel.stars,
    missing: Boolean(missing),
  };

  return (
    <Card hover={!missing} className="group flex h-full min-w-0 flex-col">
      <div className="relative aspect-[4/3] overflow-hidden bg-sand">
        {!missing && (
          <Link to={href} className="block h-full" aria-label={hotel.name}>
            <div className="h-full w-full bg-sand" />
          </Link>
        )}
        <motion.button
          type="button"
          whileTap={{ scale: 0.8 }}
          aria-label={favorite ? 'Убрать из избранного' : 'Добавить в избранное'}
          onClick={(event) => {
            event.preventDefault();
            if (!isAuthenticated) {
              openAuthModal('login', { type: 'favorite', tourId: hotel.hotelId });
              return;
            }
            toggleFavorite(hotel.hotelId, snapshot);
          }}
          className="absolute right-3 top-3 z-10 flex h-11 w-11 items-center justify-center rounded-full bg-white/80 backdrop-blur-sm transition-colors hover:bg-white focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-primary"
        >
          <AnimatePresence mode="wait">
            <motion.div
              key={favorite ? 'filled' : 'empty'}
              initial={{ scale: 0.5 }}
              animate={{ scale: 1 }}
              exit={{ scale: 0.5 }}
              transition={{ type: 'spring', stiffness: 500, damping: 20 }}
            >
              <Heart
                size={18}
                className={clsx(favorite ? 'fill-red-500 text-red-500' : 'text-dark/60')}
              />
            </motion.div>
          </AnimatePresence>
        </motion.button>
      </div>
      <div className="flex flex-1 flex-col p-4">
        {hotel.stars != null && hotel.stars > 0 && <StarRating rating={hotel.stars} size="sm" />}
        {missing ? (
          <h3 className="mt-2 line-clamp-2 font-heading text-base font-semibold text-dark">{hotel.name}</h3>
        ) : (
          <Link to={href} className="mt-2 hover:text-primary">
            <h3 className="line-clamp-2 font-heading text-base font-semibold text-dark">{hotel.name}</h3>
          </Link>
        )}
        <p className="mt-1 flex items-center gap-1.5 text-sm text-warm-gray">
          <MapPin size={14} className="text-terracotta" />
          {[snapshot.country, hotel.resort].filter(Boolean).join(', ')}
        </p>
        {missing && <p className="mt-2 text-sm font-medium text-amber-800">Отель недоступен</p>}
        <div className="mt-auto pt-3">
          {priceFrom ? (
            <span className="font-heading text-lg font-bold text-primary">
              {formatFromMoney(priceFrom.amountRub, 'RUB')}
            </span>
          ) : (
            !missing && priceFrom === null && <span className="text-sm text-warm-gray">{PRICE_ON_REQUEST}</span>
          )}
        </div>
      </div>
    </Card>
  );
}
