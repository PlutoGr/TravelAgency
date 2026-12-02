import { useEffect, useState } from 'react';
import ClientCardFace from '@/components/profile/ClientCardFace';
import type { ClientCard } from '@/api/clientCards';
import ShortCardShell, { ShortCardError, ShortCardLoading } from './ShortCardShell';

const CARD_ERROR = 'Не удалось открыть карточку.';

type ClientShortCardProps = {
  clientId: string;
  onClose: () => void;
  loadCard: (clientId: string) => Promise<ClientCard>;
};

export default function ClientShortCard({ clientId, onClose, loadCard }: ClientShortCardProps) {
  const [loadedFor, setLoadedFor] = useState<string | null>(null);
  const [phase, setPhase] = useState<'loading' | 'error' | 'ready'>('loading');
  const [card, setCard] = useState<ClientCard | null>(null);

  if (loadedFor !== clientId && phase !== 'loading') {
    setLoadedFor(clientId);
    setPhase('loading');
    setCard(null);
  }

  useEffect(() => {
    let cancelled = false;
    loadCard(clientId).then(
      (value) => {
        if (cancelled) return;
        setLoadedFor(clientId);
        setCard(value);
        setPhase('ready');
      },
      () => {
        if (cancelled) return;
        setLoadedFor(clientId);
        setCard(null);
        setPhase('error');
      },
    );
    return () => {
      cancelled = true;
    };
  }, [clientId, loadCard]);

  return (
    <ShortCardShell title="Карточка клиента" dialogLabel="Карточка клиента" onClose={onClose}>
      {phase === 'loading' && <ShortCardLoading />}
      {phase === 'error' && <ShortCardError message={CARD_ERROR} />}
      {phase === 'ready' && card && (
        <ClientCardFace
          displayName={card.displayName}
          avatarUrl={card.avatarUrl}
          phone={card.phone}
          bookingCount={card.bookings.length}
          profileTo={`/manager/clients/${card.id}`}
          onNavigate={onClose}
        />
      )}
    </ShortCardShell>
  );
}
