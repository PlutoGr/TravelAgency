import { useEffect, useRef, useState, type ChangeEvent } from 'react';
import { createPortal } from 'react-dom';
import { Plus, Trash2 } from 'lucide-react';
import { Button, Modal } from '@/components/ui';
import type { ManagerTripPhoto } from '@/api/managerCard';

export const TRIP_PHOTO_LIMIT = 6;

type TripPhotoGalleryProps = {
  photos: ManagerTripPhoto[];
  manage?: {
    onAdd: (file: File) => Promise<void>;
    onDelete: (photoId: string) => Promise<void>;
  };
};

const UPLOAD_FAILED = 'Не удалось загрузить фото. Попробуйте ещё раз.';
const DELETE_FAILED = 'Не удалось удалить фото. Попробуйте ещё раз.';
const VALIDATION_BOILERPLATE = 'One or more validation errors occurred.';

function texts(value: unknown): string[] {
  if (typeof value === 'string' && value.trim()) return [value.trim()];
  if (!Array.isArray(value)) return [];
  return value.flatMap((item) => (typeof item === 'string' && item.trim() ? [item.trim()] : []));
}

function problemText(error: unknown, fallback: string): string {
  const data =
    typeof error === 'object' && error !== null && 'response' in error
      ? (error as { response?: { data?: unknown } }).response?.data
      : undefined;
  if (typeof data === 'object' && data !== null && 'errors' in data) {
    const errors = (data as { errors?: unknown }).errors;
    if (typeof errors === 'object' && errors !== null && !Array.isArray(errors)) {
      for (const value of Object.values(errors)) {
        const text = texts(value)[0];
        if (text) return text;
      }
    }
  }
  if (typeof data === 'object' && data !== null && 'detail' in data) {
    const detail = texts((data as { detail?: unknown }).detail)[0];
    if (detail && detail !== VALIDATION_BOILERPLATE) return detail;
  }
  if (error instanceof Error && error.message.trim() && !('response' in error)) return error.message.trim();
  return fallback;
}

function photoName(index: number): string {
  return `Фото из поездки ${index + 1}`;
}

export default function TripPhotoGallery({ photos, manage }: TripPhotoGalleryProps) {
  const inputRef = useRef<HTMLInputElement>(null);
  const thumbs = useRef(new Map<string, HTMLButtonElement>());
  const triggerId = useRef<string | null>(null);
  const [error, setError] = useState<string | undefined>();
  const [busy, setBusy] = useState(false);
  const [pendingId, setPendingId] = useState<string | null>(null);
  const [openId, setOpenId] = useState<string | null>(null);

  const openIndex = photos.findIndex((photo) => photo.id === openId);
  const open = openIndex >= 0 ? photos[openIndex] : null;

  useEffect(() => {
    if (!open) return;
    function onKey(event: KeyboardEvent) {
      if (event.key === 'Escape') {
        event.preventDefault();
        event.stopPropagation();
        const trigger = triggerId.current;
        setOpenId(null);
        if (trigger) thumbs.current.get(trigger)?.focus();
        return;
      }
      if (event.key !== 'ArrowRight' && event.key !== 'ArrowLeft') return;
      event.preventDefault();
      setOpenId((current) => {
        const index = photos.findIndex((photo) => photo.id === current);
        if (index < 0 || photos.length === 0) return current;
        const step = event.key === 'ArrowRight' ? 1 : -1;
        return photos[(index + step + photos.length) % photos.length].id;
      });
    }
    document.addEventListener('keydown', onKey, true);
    return () => document.removeEventListener('keydown', onKey, true);
  }, [open, openId, photos]);

  if (!manage && photos.length === 0) return null;

  async function addFile(event: ChangeEvent<HTMLInputElement>) {
    const file = event.target.files?.[0];
    event.target.value = '';
    if (!file || !manage || busy) return;
    setError(undefined);
    setBusy(true);
    try {
      await manage.onAdd(file);
    } catch (err) {
      setError(problemText(err, UPLOAD_FAILED));
    } finally {
      setBusy(false);
    }
  }

  async function confirmDelete() {
    if (!pendingId || !manage || busy) return;
    setError(undefined);
    setBusy(true);
    try {
      await manage.onDelete(pendingId);
      setPendingId(null);
    } catch (err) {
      setPendingId(null);
      setError(problemText(err, DELETE_FAILED));
    } finally {
      setBusy(false);
    }
  }

  function closeViewer() {
    const trigger = triggerId.current;
    setOpenId(null);
    if (trigger) thumbs.current.get(trigger)?.focus();
  }

  function openPhoto(photoId: string) {
    triggerId.current = photoId;
    setOpenId(photoId);
  }

  return (
    <section className="mt-6">
      <h3 className="text-xs font-semibold tracking-[0.14em] text-warm-gray uppercase">Фото из поездок</h3>
      {photos.length > 0 ? (
        <ul className="mt-3 grid grid-cols-2 gap-2.5 sm:grid-cols-3">
          {photos.map((photo, index) => (
            <li key={photo.id} className="relative">
              <button
                type="button"
                ref={(node) => {
                  if (node) thumbs.current.set(photo.id, node);
                  else thumbs.current.delete(photo.id);
                }}
                className="block w-full overflow-hidden rounded-[18px] focus-visible:ring-2 focus-visible:ring-primary"
                onClick={() => openPhoto(photo.id)}
              >
                <img src={photo.url} alt={photoName(index)} className="aspect-[4/3] w-full object-cover" />
              </button>
              {manage ? (
                <button
                  type="button"
                  aria-label={`Удалить фото ${index + 1}`}
                  className="absolute top-2 right-2 grid h-8 w-8 place-items-center rounded-full bg-warm-white/95 text-dark shadow-card"
                  onClick={() => setPendingId(photo.id)}
                >
                  <Trash2 size={16} aria-hidden="true" />
                </button>
              ) : null}
            </li>
          ))}
          {manage && photos.length < TRIP_PHOTO_LIMIT ? (
            <li>
              <button
                type="button"
                className="flex aspect-[4/3] w-full flex-col items-center justify-center gap-2 rounded-[18px] border border-dashed border-sand bg-sand/60 text-sm text-dark focus-visible:ring-2 focus-visible:ring-primary"
                disabled={busy}
                onClick={() => inputRef.current?.click()}
              >
                <Plus size={18} aria-hidden="true" />
                Добавить фото
              </button>
            </li>
          ) : null}
        </ul>
      ) : (
        <button
          type="button"
          className="mt-3 flex min-h-28 w-full flex-col items-center justify-center gap-2 rounded-[18px] border border-dashed border-sand bg-sand/60 text-sm text-dark focus-visible:ring-2 focus-visible:ring-primary"
          disabled={busy}
          onClick={() => inputRef.current?.click()}
        >
          <Plus size={18} aria-hidden="true" />
          Добавить фото
        </button>
      )}
      {manage && photos.length >= TRIP_PHOTO_LIMIT ? (
        <p className="mt-3 text-sm text-warm-gray">Можно не больше 6 фото.</p>
      ) : null}
      {error ? (
        <p role="alert" className="mt-3 text-sm text-red-500">
          {error}
        </p>
      ) : null}
      {manage ? (
        <input
          ref={inputRef}
          type="file"
          accept="image/jpeg,image/png,image/webp"
          className="sr-only"
          tabIndex={-1}
          aria-hidden="true"
          onChange={addFile}
        />
      ) : null}

      <Modal
        isOpen={pendingId !== null}
        onClose={() => {
          if (!busy) setPendingId(null);
        }}
        title="Удалить фото?"
        dialogLabel="Удалить фото?"
        overlay="solid"
        size="sm"
      >
        <p className="text-sm text-dark">Снимок пропадёт из визитки и у клиентов.</p>
        <div className="mt-5 flex justify-end gap-2">
          <Button type="button" variant="ghost" onClick={() => setPendingId(null)} disabled={busy}>
            Отмена
          </Button>
          <Button type="button" variant="danger" onClick={confirmDelete} isLoading={busy}>
            Удалить
          </Button>
        </div>
      </Modal>

      {open
        ? createPortal(
            <div className="fixed inset-0 z-[60] flex items-center justify-center p-4">
              <button
                type="button"
                aria-label="Закрыть просмотр"
                className="absolute inset-0 bg-dark/70"
                onClick={closeViewer}
              />
              <div
                role="dialog"
                aria-modal="true"
                aria-label="Просмотр фото"
                className="relative z-10 max-h-full max-w-5xl"
              >
                <img
                  src={open.fullUrl || open.url}
                  alt={photoName(openIndex)}
                  className="max-h-[85vh] max-w-full rounded-[18px] object-contain"
                />
              </div>
            </div>,
            document.body,
          )
        : null}
    </section>
  );
}
