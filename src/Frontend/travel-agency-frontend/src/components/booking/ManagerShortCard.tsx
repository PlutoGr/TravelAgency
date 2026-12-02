import { useEffect, useState } from 'react';
import ManagerCardFace from '@/components/profile/ManagerCardFace';
import type { ManagerPublicCard } from '@/api/managerCard';
import ShortCardShell, { ShortCardError, ShortCardLoading } from './ShortCardShell';

const CARD_ERROR = 'Не удалось открыть карточку.';

type ManagerShortCardProps = {
  userId: string;
  onClose: () => void;
  loadCard: (userId: string) => Promise<ManagerPublicCard>;
};

export default function ManagerShortCard({ userId, onClose, loadCard }: ManagerShortCardProps) {
  const [loadedFor, setLoadedFor] = useState<string | null>(null);
  const [phase, setPhase] = useState<'loading' | 'error' | 'ready'>('loading');
  const [card, setCard] = useState<ManagerPublicCard | null>(null);

  if (loadedFor !== userId && phase !== 'loading') {
    setLoadedFor(userId);
    setPhase('loading');
    setCard(null);
  }

  useEffect(() => {
    let cancelled = false;
    loadCard(userId).then(
      (value) => {
        if (cancelled) return;
        setLoadedFor(userId);
        setCard(value);
        setPhase('ready');
      },
      () => {
        if (cancelled) return;
        setLoadedFor(userId);
        setCard(null);
        setPhase('error');
      },
    );
    return () => {
      cancelled = true;
    };
  }, [userId, loadCard]);

  return (
    <ShortCardShell title="Ваш менеджер" dialogLabel="Карточка менеджера" onClose={onClose}>
      {phase === 'loading' && <ShortCardLoading />}
      {phase === 'error' && <ShortCardError message={CARD_ERROR} />}
      {phase === 'ready' && card && (
        <ManagerCardFace
          compact
          displayName={card.displayName}
          avatarUrl={card.avatarUrl}
          position={card.position}
          tourismSince={card.tourismSince}
          about={card.about}
          tags={card.tags}
          photos={card.photos}
        />
      )}
    </ShortCardShell>
  );
}
