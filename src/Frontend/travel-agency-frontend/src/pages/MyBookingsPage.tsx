import { useState, useEffect } from 'react';
import { Link } from 'react-router-dom';
import type { Booking, BookingStatus } from '@/types';
import { PageTransition } from '@/components/common';
import { Breadcrumbs } from '@/components/layout';
import { Tabs, Button, Skeleton } from '@/components/ui';
import { BookingCard } from '@/components/booking';
import toast from 'react-hot-toast';
import { getMyBookings } from '@/api/bookings';

const STATUS_TABS = [
  { id: 'all', label: 'Все' },
  { id: 'new', label: 'Новые' },
  { id: 'in_progress', label: 'В работе' },
  { id: 'confirmed', label: 'Подтверждённые' },
  { id: 'closed', label: 'Закрытые' },
];

const BREADCRUMBS = [
  { label: 'Личный кабинет', path: '/dashboard' },
  { label: 'Мои бронирования' },
];

export default function MyBookingsPage() {
  const [activeTab, setActiveTab] = useState('all');
  const [bookings, setBookings] = useState<Booking[]>([]);
  const [isLoading, setIsLoading] = useState(true);

  useEffect(() => {
    let cancelled = false;
    const statusFilter = activeTab === 'all' ? undefined : (activeTab as BookingStatus);
    getMyBookings(statusFilter)
      .then((data) => {
        if (!cancelled) setBookings(data);
      })
      .catch(() => {
        if (!cancelled) toast.error('Не удалось загрузить бронирования');
      })
      .finally(() => {
        if (!cancelled) setIsLoading(false);
      });
    return () => {
      cancelled = true;
    };
  }, [activeTab]);

  function changeTab(tab: string) {
    setActiveTab(tab);
    setIsLoading(true);
  }

  return (
    <PageTransition>
      <div className="space-y-6">
        <Breadcrumbs items={BREADCRUMBS} />

        <div className="flex flex-col gap-4 sm:flex-row sm:items-center sm:justify-between">
          <h1 className="font-heading text-2xl font-bold text-dark">Мои бронирования</h1>
          <Link to="/tours">
            <Button size="sm">Перейти в каталог</Button>
          </Link>
        </div>

        <Tabs tabs={STATUS_TABS} activeTab={activeTab} onChange={changeTab} />

        {isLoading ? (
          <div className="space-y-4">
            {Array.from({ length: 3 }).map((_, i) => (
              <Skeleton key={i} variant="rectangular" height={120} className="w-full" />
            ))}
          </div>
        ) : bookings.length === 0 ? (
          <div className="flex min-h-[40vh] flex-col items-center justify-center gap-4 text-center">
            <p className="text-lg text-warm-gray">У вас пока нет бронирований</p>
            <Link to="/tours">
              <Button>Перейти в каталог</Button>
            </Link>
          </div>
        ) : (
          <div className="space-y-3">
            {bookings.map((booking) => (
              <BookingCard key={booking.id} booking={booking} />
            ))}
          </div>
        )}
      </div>
    </PageTransition>
  );
}
