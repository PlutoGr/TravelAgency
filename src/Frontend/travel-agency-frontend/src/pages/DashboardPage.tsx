import { useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { Briefcase, Heart, Search } from 'lucide-react';
import type { Booking } from '@/types';
import { PageTransition } from '@/components/common';
import { Card } from '@/components/ui';
import { BookingCard } from '@/components/booking';
import HotelCard from '@/components/hotel/HotelCard';
import { useAuthStore } from '@/store/authStore';
import { useFavoritesStore } from '@/store/favoritesStore';
import toast from 'react-hot-toast';
import { getMyBookings } from '@/api/bookings';
import { getSupplyDictionary } from '@/api/supplyDictionaries';
import { listSupplyHotels, type HotelListItem } from '@/api/supplyHotels';

export default function DashboardPage() {
  const user = useAuthStore((s) => s.user);
  const favCount = useFavoritesStore((s) => s.count);
  const [bookings, setBookings] = useState<Booking[]>([]);
  const [suggested, setSuggested] = useState<HotelListItem[]>([]);
  const [countryName, setCountryName] = useState('');
  const [catalogQuery, setCatalogQuery] = useState('');

  useEffect(() => {
    let cancelled = false;
    (async () => {
      try {
        const [countries, cities] = await Promise.all([
          getSupplyDictionary('countries'),
          getSupplyDictionary('departure-cities'),
        ]);
        const country = countries[0];
        const city = cities[0];
        if (!country || !city) return;
        const list = await listSupplyHotels({
          countryId: country.id,
          departureCityId: city.id,
          page: 1,
          pageSize: 4,
        });
        if (cancelled) return;
        setSuggested(list.items);
        setCountryName(country.name);
        setCatalogQuery(`countryId=${country.id}&departureCityId=${city.id}`);
      } catch {
        if (!cancelled) setSuggested([]);
      }
    })();
    return () => {
      cancelled = true;
    };
  }, []);

  useEffect(() => {
    getMyBookings()
      .then((all) => {
        setBookings(all.filter((booking) => booking.status !== 'closed').slice(0, 3));
      })
      .catch(() => {
        toast.error('Не удалось загрузить бронирования');
      });
  }, []);

  return (
    <PageTransition>
      <div className="space-y-8">
        <h1 className="font-heading text-2xl font-bold text-dark sm:text-3xl">
          Добро пожаловать{user?.firstName ? `, ${user.firstName}` : ''}!
        </h1>

        <div className="grid gap-4 sm:grid-cols-2 lg:grid-cols-3">
          <Link to={catalogQuery ? `/tours?${catalogQuery}` : '/tours'}>
            <Card hover className="flex items-start gap-4 p-5">
              <div className="flex h-12 w-12 flex-shrink-0 items-center justify-center rounded-[12px] bg-primary/10 text-primary">
                <Search size={24} />
              </div>
              <div>
                <h3 className="font-heading text-base font-semibold text-dark">Найти отель</h3>
                <p className="mt-0.5 text-sm text-warm-gray">Выберите даты и оставьте заявку на предложение</p>
              </div>
            </Card>
          </Link>
          <Link to="/dashboard/bookings">
            <Card hover className="flex items-start gap-4 p-5">
              <div className="flex h-12 w-12 flex-shrink-0 items-center justify-center rounded-[12px] bg-primary/10 text-primary">
                <Briefcase size={24} />
              </div>
              <div>
                <h3 className="font-heading text-base font-semibold text-dark">Мои бронирования</h3>
                <p className="mt-0.5 text-sm text-warm-gray">Отслеживайте статус ваших заявок</p>
              </div>
            </Card>
          </Link>
          <Link to="/dashboard/favorites">
            <Card hover className="flex items-start gap-4 p-5">
              <div className="flex h-12 w-12 flex-shrink-0 items-center justify-center rounded-[12px] bg-primary/10 text-primary">
                <Heart size={24} />
              </div>
              <div>
                <h3 className="font-heading text-base font-semibold text-dark">Избранное</h3>
                <p className="mt-0.5 text-sm text-warm-gray">Сохранённые отели ({favCount})</p>
              </div>
            </Card>
          </Link>
        </div>

        {bookings.length > 0 && (
          <section>
            <div className="mb-4 flex items-center justify-between">
              <h2 className="font-heading text-lg font-semibold text-dark">Активные заявки</h2>
              <Link to="/dashboard/bookings" className="text-sm font-medium text-primary">
                Все заявки
              </Link>
            </div>
            <div className="space-y-3">
              {bookings.map((booking) => (
                <BookingCard key={booking.id} booking={booking} />
              ))}
            </div>
          </section>
        )}

        {suggested.length > 0 && (
          <section>
            <h2 className="mb-4 font-heading text-lg font-semibold text-dark">Вам может понравиться</h2>
            <div className="grid gap-5 sm:grid-cols-2 lg:grid-cols-4">
              {suggested.map((hotel) => (
                <HotelCard
                  key={hotel.hotelId}
                  hotel={hotel}
                  priceFrom={hotel.priceFrom}
                  countryName={countryName}
                />
              ))}
            </div>
          </section>
        )}
      </div>
    </PageTransition>
  );
}
