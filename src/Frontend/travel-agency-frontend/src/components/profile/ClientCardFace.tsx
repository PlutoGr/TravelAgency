import { Link } from 'react-router-dom';
import { Avatar } from '@/components/ui';
import { bookingCountLabel } from '@/domain/bookingCountLabel';
import { CardFaceBanner } from './ManagerCardFace';

type ClientCardFaceProps = {
  displayName: string;
  avatarUrl?: string;
  phone?: string;
  bookingCount: number;
  profileTo: string;
  onNavigate: () => void;
};

/** Лицо короткой карточки клиента: те же поля, что раньше, и шапка ночного леса. */
export default function ClientCardFace({
  displayName,
  avatarUrl,
  phone,
  bookingCount,
  profileTo,
  onNavigate,
}: ClientCardFaceProps) {
  return (
    <article className="overflow-hidden rounded-[28px] border border-sand bg-warm-white text-dark shadow-card">
      <CardFaceBanner compact />
      <div className="relative z-10 px-5 pb-6">
        <div className="-mt-[46px] mb-3 w-fit rounded-full ring-4 ring-warm-white">
          <Avatar src={avatarUrl} name={displayName} size="xl" />
        </div>
        <h2 className="font-heading text-[2rem] leading-tight font-semibold">{displayName}</h2>
        {phone ? (
          <p className="mt-2 text-sm text-dark">
            <span className="mr-2 text-warm-gray">Телефон</span>
            <a
              href={`tel:${phone}`}
              className="text-primary focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-primary"
            >
              {phone}
            </a>
          </p>
        ) : null}
        <p className="mt-4 inline-flex rounded-full bg-sand px-3 py-1 text-sm text-dark">
          {bookingCountLabel(bookingCount)}
        </p>
        <Link
          to={profileTo}
          onClick={onNavigate}
          className="mt-5 inline-flex w-full items-center justify-center rounded-[12px] bg-primary px-4 py-2.5 font-heading text-sm font-semibold text-white shadow-button focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-primary"
        >
          Открыть карточку
        </Link>
      </div>
    </article>
  );
}
