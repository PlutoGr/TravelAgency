import type { ReactNode } from 'react';
import { Avatar } from '@/components/ui';
import type { ManagerTripPhoto } from '@/api/managerCard';
import { tenureLabel } from '@/domain/managerCardForm';
import TripPhotoGallery from './TripPhotoGallery';

export const CARD_HEADER_SRC = '/profile/card-header-fireflies.jpg';

/** Шапка-фото ночного леса. Одна и та же у визитки и у обеих коротких карточек. */
export function CardFaceBanner({ compact = false }: { compact?: boolean }) {
  return (
    <div className={compact ? 'relative z-0 h-[104px] bg-dark' : 'relative z-0 h-[132px] bg-dark'}>
      <img
        src={CARD_HEADER_SRC}
        alt=""
        className="h-full w-full object-cover"
        style={{ objectPosition: 'center 64%' }}
      />
    </div>
  );
}

type ManagerCardFaceProps = {
  displayName: string;
  avatarUrl?: string;
  position?: string | null;
  tourismSince?: number | null;
  about?: string | null;
  tags?: string[];
  photos?: ManagerTripPhoto[];
  /** Короткая карточка: шапка ниже, чем на своей визитке. */
  compact?: boolean;
  managePhotos?: {
    onAdd: (file: File) => Promise<void>;
    onDelete: (photoId: string) => Promise<void>;
  };
  footer?: ReactNode;
};

function filled(value: string | null | undefined): string | null {
  if (typeof value !== 'string') return null;
  return value.trim() ? value : null;
}

export default function ManagerCardFace({
  displayName,
  avatarUrl,
  position,
  tourismSince,
  about,
  tags,
  photos,
  compact = false,
  managePhotos,
  footer,
}: ManagerCardFaceProps) {
  const role = filled(position);
  const story = filled(about);
  const tenure = tenureLabel(tourismSince);
  const chips = (tags ?? []).filter((tag) => tag.trim());

  return (
    <article className="overflow-hidden rounded-[28px] border border-sand bg-warm-white text-dark shadow-card">
      <CardFaceBanner compact={compact} />
      <div className={compact ? 'relative z-10 px-5 pb-6' : 'relative z-10 px-5 pb-6 sm:px-7'}>
        <div className="-mt-[46px] mb-3 w-fit rounded-full ring-4 ring-warm-white">
          <Avatar src={avatarUrl} name={displayName} size="xl" />
        </div>
        <h2 data-testid="manager-card-name" className="font-heading text-[2rem] leading-tight font-semibold">
          {displayName}
        </h2>
        {role ? <p className="mt-1 text-sm text-warm-gray">{role}</p> : null}
        {tenure ? (
          <p className="mt-4 inline-flex rounded-full bg-sand px-3 py-1 text-sm text-dark">{tenure}</p>
        ) : null}
        {chips.length > 0 ? (
          <section className="mt-6">
            <h3 className="text-xs font-semibold tracking-[0.14em] text-warm-gray uppercase">В чём разбираюсь</h3>
            <ul className="mt-3 flex flex-wrap gap-2">
              {chips.map((tag) => (
                <li key={tag} className="rounded-full border border-sand bg-white px-3 py-1.5 text-sm">
                  {tag}
                </li>
              ))}
            </ul>
          </section>
        ) : null}
        {story ? (
          <section className="mt-6">
            <h3 className="text-xs font-semibold tracking-[0.14em] text-warm-gray uppercase">О себе</h3>
            <p className="mt-3 text-[15px] leading-relaxed whitespace-pre-wrap text-dark/80">{story}</p>
          </section>
        ) : null}
        <TripPhotoGallery photos={photos ?? []} manage={managePhotos} />
        {footer}
      </div>
    </article>
  );
}
