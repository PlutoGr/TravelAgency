import { useState, useEffect, useCallback, useRef } from 'react';
import { useParams, Link } from 'react-router-dom';
import { motion } from 'framer-motion';
import {
  MapPin,
  StickyNote,
  Clock,
  ArrowLeft,
  CheckCircle,
} from 'lucide-react';
import clsx from 'clsx';
import toast from 'react-hot-toast';
import type { Booking, BookingStatus } from '@/types';
import {
  getBookingById,
  updateBookingStatus,
  confirmProposal,
  bookingRemovedText,
  bookingTourTitle,
  pendingProposal,
} from '@/api/bookings';
import BookingSubjectBlock from '@/components/booking/BookingSubjectBlock';
import { PageTransition } from '@/components/common';
import { Breadcrumbs } from '@/components/layout';
import { BookingStatusBadge } from '@/components/booking';
import BookingThread from '@/components/chat/BookingThread';
import ManagerShortCard from '@/components/booking/ManagerShortCard';
import { getManagerCard, type ManagerPublicCard } from '@/api/managerCard';
import { Card, Button, Skeleton, Avatar } from '@/components/ui';
import { useAuthStore } from '@/store/authStore';
import { formatDateFull } from '@/utils/format';

function InfoRow({
  icon: Icon,
  label,
  children,
}: {
  icon: React.ComponentType<{ size?: number; className?: string }>;
  label: string;
  children: React.ReactNode;
}) {
  return (
    <div className="flex items-start gap-3 py-3">
      <Icon size={20} className="mt-0.5 shrink-0 text-primary" />
      <div className="min-w-0 flex-1">
        <p className="text-xs font-medium text-warm-gray">{label}</p>
        <p className="mt-0.5 text-sm font-medium text-dark">{children}</p>
      </div>
    </div>
  );
}

function BookingInfoSkeleton() {
  return (
    <div className="space-y-6">
      <Skeleton width="120px" height={28} variant="rectangular" />
      <div className="space-y-4 rounded-[16px] bg-white p-6 shadow-card">
        {Array.from({ length: 6 }, (_, i) => (
          <div key={i} className="flex items-center gap-3">
            <Skeleton width={20} height={20} variant="circular" />
            <div className="flex-1 space-y-1.5">
              <Skeleton width="30%" height={12} />
              <Skeleton width="60%" height={16} />
            </div>
          </div>
        ))}
      </div>
    </div>
  );
}

export default function BookingDetailPage() {
  const { id } = useParams<{ id: string }>();
  const user = useAuthStore((s) => s.user);
  const [booking, setBooking] = useState<Booking | null>(null);
  const [isLoading, setIsLoading] = useState(true);
  const [isUpdating, setIsUpdating] = useState(false);
  const [managerPreview, setManagerPreview] = useState<ManagerPublicCard | null>(null);
  const [managerCardOpen, setManagerCardOpen] = useState(false);
  const managerCards = useRef(new Map<string, Promise<ManagerPublicCard>>());

  const loadManagerCard = useCallback((managerId: string) => {
    const cached = managerCards.current.get(managerId);
    if (cached) return cached;
    const pending = getManagerCard(managerId);
    managerCards.current.set(managerId, pending);
    // Отклонённый промис из кэша убирается, чтобы следующее открытие повторило запрос.
    pending.catch(() => {
      if (managerCards.current.get(managerId) === pending) {
        managerCards.current.delete(managerId);
      }
    });
    return pending;
  }, []);

  const fetchBooking = useCallback(async () => {
    if (!id) return;
    setIsLoading(true);
    try {
      const data = await getBookingById(id);
      setBooking(data);
    } catch {
      setBooking(null);
      toast.error('Не удалось загрузить бронирование');
    } finally {
      setIsLoading(false);
    }
  }, [id]);

  useEffect(() => {
    fetchBooking();
  }, [fetchBooking]);

  const assignedManagerId = booking?.assignedManagerId ?? null;
  const managerPhoto =
    managerPreview?.id === assignedManagerId ? managerPreview?.avatarUrl : undefined;

  useEffect(() => {
    if (!assignedManagerId) return undefined;
    let cancelled = false;
    loadManagerCard(assignedManagerId).then(
      (card) => {
        if (!cancelled) setManagerPreview(card);
      },
      () => {
        if (!cancelled) setManagerPreview(null);
      },
    );
    return () => {
      cancelled = true;
    };
  }, [assignedManagerId, loadManagerCard]);

  const handleStatusUpdate = async (status: BookingStatus) => {
    if (!id || isUpdating) return;
    setIsUpdating(true);
    try {
      const updated = await updateBookingStatus(id, status);
      setBooking(updated);
    } catch {
      toast.error('Не удалось обновить статус. Попробуйте ещё раз.');
    } finally {
      setIsUpdating(false);
    }
  };

  const handleConfirmProposal = async () => {
    const proposal = booking ? pendingProposal(booking) : undefined;
    if (!id || !booking || !proposal || isUpdating) return;
    setIsUpdating(true);
    try {
      const updated = await confirmProposal(booking.id, proposal.id);
      setBooking(updated);
    } catch {
      toast.error('Не удалось подтвердить предложение. Попробуйте ещё раз.');
    } finally {
      setIsUpdating(false);
    }
  };

  const breadcrumbs = [
    { label: 'Личный кабинет', path: '/dashboard' },
    { label: 'Мои бронирования', path: '/dashboard/bookings' },
    { label: `Заявка #${id ?? ''}` },
  ];

  return (
    <PageTransition>
      <div className="mx-auto max-w-7xl px-4 py-6 sm:px-6 lg:px-8">
        <Breadcrumbs items={breadcrumbs} />

        <h1 className="mt-4 font-heading text-2xl font-bold text-dark sm:text-3xl">
          Заявка #{id}
        </h1>

        {isLoading ? (
          <div className="mt-6 grid gap-6 lg:grid-cols-5">
            <div className="lg:col-span-2">
              <BookingInfoSkeleton />
            </div>
            <div className="lg:col-span-3">
              <Skeleton width="100%" height={500} variant="rectangular" />
            </div>
          </div>
        ) : !booking ? (
          <div className="mt-12 flex flex-col items-center justify-center py-16 text-center">
            <p className="font-heading text-xl font-semibold text-dark">
              Заявка не найдена
            </p>
            <p className="mt-2 text-sm text-warm-gray">
              Возможно, она была удалена или у вас нет доступа
            </p>
            <Link to="/dashboard/bookings" className="mt-6">
              <Button variant="secondary" leftIcon={<ArrowLeft size={18} />}>
                Вернуться к списку
              </Button>
            </Link>
          </div>
        ) : (
          <div className="mt-6 grid gap-6 lg:grid-cols-5">
            {/* Left column — booking info */}
            <div className="space-y-6 lg:col-span-2">
              <motion.div
                initial={{ opacity: 0, y: 12 }}
                animate={{ opacity: 1, y: 0 }}
              >
                <BookingStatusBadge status={booking.status} />
              </motion.div>

              <motion.div
                initial={{ opacity: 0, y: 12 }}
                animate={{ opacity: 1, y: 0 }}
                transition={{ delay: 0.1 }}
              >
                <Card className="divide-y divide-sand p-5">
                  <InfoRow icon={MapPin} label="Предмет">
                    {bookingTourTitle(booking)}
                    {bookingRemovedText(booking) ? ` · ${bookingRemovedText(booking)}` : ''}
                  </InfoRow>
                  {booking.assignedManagerId && (
                    <button
                      type="button"
                      onClick={() => setManagerCardOpen(true)}
                      className="flex w-full items-center gap-3 py-3 text-left"
                    >
                      <Avatar
                        name={booking.assignedManagerName ?? ''}
                        src={managerPhoto}
                        size="sm"
                      />
                      <span className="min-w-0 flex-1">
                        <span className="block text-xs font-medium text-warm-gray">Менеджер</span>
                        <span className="mt-0.5 block text-sm font-medium text-dark">
                          {booking.assignedManagerName ?? ''}
                        </span>
                      </span>
                    </button>
                  )}
                  <InfoRow icon={StickyNote} label="Комментарий">
                    {booking.comment?.trim() || '—'}
                  </InfoRow>
                  <InfoRow icon={Clock} label="Дата создания">
                    {formatDateFull(booking.createdAt)}
                  </InfoRow>
                  {booking.updatedAt && (
                    <InfoRow icon={Clock} label="Обновлена">
                      {formatDateFull(booking.updatedAt)}
                    </InfoRow>
                  )}
                </Card>

                {booking.proposals.length > 0 && (
                  <Card className="space-y-3 p-5">
                    <h3 className="font-heading text-base font-semibold text-dark">
                      Предложения
                    </h3>
                    {booking.proposals.map((proposal) => (
                      <div key={proposal.id} className="text-sm">
                        <p className="font-medium text-dark">
                          {proposal.tourSnapshot.title || 'Тур'}
                        </p>
                        <p className="text-warm-gray">
                          {proposal.isConfirmed ? 'Подтверждено' : 'Ожидает подтверждения'}
                          {proposal.notes ? ` · ${proposal.notes}` : ''}
                        </p>
                      </div>
                    ))}
                  </Card>
                )}
              </motion.div>

              <BookingSubjectBlock booking={booking} />

              <motion.div
                initial={{ opacity: 0 }}
                animate={{ opacity: 1 }}
                transition={{ delay: 0.3 }}
                className="flex flex-col gap-3 sm:flex-row"
              >
                {booking.status === 'proposal_sent' &&
                  pendingProposal(booking) && (
                    <Button
                      variant="primary"
                      leftIcon={<CheckCircle size={18} />}
                      isLoading={isUpdating}
                      onClick={handleConfirmProposal}
                    >
                      Подтвердить предложение
                    </Button>
                  )}
                {booking.status === 'confirmed' && (
                  <Button
                    variant="primary"
                    leftIcon={<CheckCircle size={18} />}
                    isLoading={isUpdating}
                    onClick={() => handleStatusUpdate('closed')}
                    className={clsx('!bg-olive hover:!bg-olive-light')}
                  >
                    Завершить
                  </Button>
                )}
                <Link to="/dashboard/bookings">
                  <Button
                    variant="ghost"
                    leftIcon={<ArrowLeft size={18} />}
                  >
                    Вернуться к списку
                  </Button>
                </Link>
              </motion.div>
            </div>

            {/* Right column — chat */}
            <motion.div
              initial={{ opacity: 0, y: 12 }}
              animate={{ opacity: 1, y: 0 }}
              transition={{ delay: 0.15 }}
              className="lg:col-span-3"
            >
              <Card className="flex h-[600px] flex-col overflow-hidden lg:h-[calc(100vh-220px)] lg:min-h-[500px] lg:max-h-[800px]">
                <div className="shrink-0 border-b border-sand px-5 py-3">
                  <h2 className="font-heading text-base font-semibold text-dark">
                    Чат с менеджером
                  </h2>
                </div>
                <div className="flex min-h-0 flex-1 flex-col overflow-hidden">
                  <BookingThread
                    bookingId={booking.id}
                    clientId={booking.clientId}
                    viewer={{
                      id: user?.id ?? '',
                      name: user ? `${user.firstName} ${user.lastName}` : '',
                      avatar: user?.avatar,
                      role:
                        user?.role === 'admin'
                          ? 'admin'
                          : user?.role === 'manager'
                            ? 'manager'
                            : 'client',
                    }}
                  />
                </div>
              </Card>
            </motion.div>
          </div>
        )}
        {managerCardOpen && booking?.assignedManagerId && (
          <ManagerShortCard
            userId={booking.assignedManagerId}
            onClose={() => setManagerCardOpen(false)}
            loadCard={loadManagerCard}
          />
        )}
      </div>
    </PageTransition>
  );
}
