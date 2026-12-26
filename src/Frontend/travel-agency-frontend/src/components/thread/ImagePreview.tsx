import { ChevronLeft, ChevronRight, Download, Minus, Plus, RotateCcw } from 'lucide-react';
import {
  useCallback,
  useEffect,
  useRef,
  useState,
  type MouseEvent as ReactMouseEvent,
  type PointerEvent as ReactPointerEvent,
} from 'react';
import { createPortal } from 'react-dom';
import { clockLabel, viewerWhenLabel } from '@/api/chatModel';
import { Avatar, CloseButton } from '@/components/ui';
import { mediaFeedPreviewSrcSet, mediaFeedPreviewUrl, mediaOriginalUrl } from '@/utils/media';
import type { ChatGalleryImage } from './chatGallery';

const MIN_SCALE = 1;
const MAX_SCALE = 4;
const SCALE_STEP = 0.5;
const SWIPE_PX = 48;

type ImagePreviewProps = {
  images: ChatGalleryImage[];
  index: number;
  timeZone: string;
  onIndexChange: (index: number) => void;
  onClose: () => void;
};

function clampScale(value: number): number {
  return Math.min(MAX_SCALE, Math.max(MIN_SCALE, Math.round(value * 100) / 100));
}

function focusableIn(root: HTMLElement): HTMLElement[] {
  return [...root.querySelectorAll<HTMLElement>('a[href], button:not([disabled]), [tabindex]:not([tabindex="-1"])')].filter(
    (node) => !node.hasAttribute('disabled') && node.tabIndex !== -1,
  );
}

export default function ImagePreview({ images, index, timeZone, onIndexChange, onClose }: ImagePreviewProps) {
  const current = images[index];
  const dialogRef = useRef<HTMLDivElement>(null);
  const stageRef = useRef<HTMLDivElement>(null);
  const [failed, setFailed] = useState(false);
  const [scale, setScale] = useState(MIN_SCALE);
  const [offset, setOffset] = useState({ x: 0, y: 0 });
  const drag = useRef<{
    pointerId: number;
    startX: number;
    startY: number;
    originX: number;
    originY: number;
  } | null>(null);
  const pointers = useRef(new Set<number>());
  const multiTouch = useRef(false);
  const skipClose = useRef(false);
  const gesture = useRef<{ onImage: boolean; moved: boolean } | null>(null);

  const [viewKey, setViewKey] = useState(current?.key ?? '');
  if (current && viewKey !== current.key) {
    setViewKey(current.key);
    setFailed(false);
    setScale(MIN_SCALE);
    setOffset({ x: 0, y: 0 });
  }

  useEffect(() => {
    const previous = document.body.style.overflow;
    document.body.style.overflow = 'hidden';
    return () => {
      document.body.style.overflow = previous;
    };
  }, []);

  useEffect(() => {
    const root = dialogRef.current;
    if (!root) return;
    const close = root.querySelector<HTMLElement>('[aria-label="Закрыть"]');
    (close ?? root).focus();
  }, []);

  const keepDialogFocus = useCallback(() => {
    window.requestAnimationFrame(() => {
      const root = dialogRef.current;
      if (!root) return;
      const active = document.activeElement;
      const lost =
        !active ||
        active === document.body ||
        !root.contains(active) ||
        (active instanceof HTMLButtonElement && active.disabled);
      if (lost) root.focus();
    });
  }, []);

  const goTo = useCallback(
    (next: number) => {
      if (next < 0 || next >= images.length || next === index) return;
      onIndexChange(next);
      keepDialogFocus();
    },
    [images.length, index, keepDialogFocus, onIndexChange],
  );

  const goPrev = useCallback(() => goTo(index - 1), [goTo, index]);
  const goNext = useCallback(() => goTo(index + 1), [goTo, index]);

  const clampOffset = useCallback((nextX: number, nextY: number, nextScale: number): { x: number; y: number } => {
    const stage = stageRef.current;
    const image = stage?.querySelector('img');
    if (!stage || !image || nextScale <= MIN_SCALE) return { x: 0, y: 0 };
    const maxX = Math.max(0, (image.clientWidth * nextScale - stage.clientWidth) / 2);
    const maxY = Math.max(0, (image.clientHeight * nextScale - stage.clientHeight) / 2);
    return {
      x: Math.min(maxX, Math.max(-maxX, nextX)),
      y: Math.min(maxY, Math.max(-maxY, nextY)),
    };
  }, []);

  const zoomBy = useCallback((delta: number) => {
    setScale((value) => {
      const next = clampScale(value + delta);
      setOffset((currentOffset) => clampOffset(currentOffset.x, currentOffset.y, next));
      return next;
    });
    keepDialogFocus();
  }, [clampOffset, keepDialogFocus]);

  const zoomTo = useCallback((value: number) => {
    const next = clampScale(value);
    setScale(next);
    setOffset((currentOffset) => clampOffset(currentOffset.x, currentOffset.y, next));
    keepDialogFocus();
  }, [clampOffset, keepDialogFocus]);

  useEffect(() => {
    function onKeyDown(event: KeyboardEvent) {
      if (event.key === 'Escape') {
        event.preventDefault();
        onClose();
        return;
      }
      if (event.ctrlKey || event.metaKey || event.altKey) return;
      if (event.key === 'ArrowLeft') {
        event.preventDefault();
        goPrev();
        return;
      }
      if (event.key === 'ArrowRight') {
        event.preventDefault();
        goNext();
        return;
      }
      if (event.key === '+' || event.key === '=') {
        event.preventDefault();
        zoomBy(SCALE_STEP);
        return;
      }
      if (event.key === '-' || event.key === '_') {
        event.preventDefault();
        zoomBy(-SCALE_STEP);
        return;
      }
      if (event.key === '0') {
        event.preventDefault();
        zoomTo(MIN_SCALE);
        return;
      }
      if (event.key !== 'Tab') return;
      const root = dialogRef.current;
      if (!root) return;
      const nodes = focusableIn(root);
      if (nodes.length === 0) {
        event.preventDefault();
        root.focus();
        return;
      }
      const first = nodes[0];
      const last = nodes[nodes.length - 1];
      const active = document.activeElement;
      if (event.shiftKey && (active === first || active === root)) {
        event.preventDefault();
        last.focus();
      } else if (!event.shiftKey && active === last) {
        event.preventDefault();
        first.focus();
      }
    }
    document.addEventListener('keydown', onKeyDown);
    return () => document.removeEventListener('keydown', onKeyDown);
  }, [goNext, goPrev, onClose, zoomBy, zoomTo]);

  useEffect(() => {
    const stage = stageRef.current;
    if (!stage) return;
    const onWheel = (event: WheelEvent) => {
      const factor = event.deltaMode === 1 ? 16 : event.deltaMode === 2 ? 800 : 1;
      const deltaX = event.deltaX * factor;
      const deltaY = event.deltaY * factor;
      if (deltaY === 0 || Math.abs(deltaX) > Math.abs(deltaY)) return;
      event.preventDefault();
      const step = Math.abs(deltaY) >= 40 ? SCALE_STEP : 0.15;
      zoomBy(deltaY < 0 ? step : -step);
    };
    stage.addEventListener('wheel', onWheel, { passive: false });
    return () => stage.removeEventListener('wheel', onWheel);
  }, [zoomBy]);

  if (!current) return null;

  const label = current.name.trim() || 'Изображение';
  const href = mediaOriginalUrl(current.id);
  const zoomed = scale > MIN_SCALE;
  const canPrev = index > 0;
  const canNext = index < images.length - 1;

  function onDoubleClick(event: { target: EventTarget | null }) {
    if ((event.target as HTMLElement | null)?.closest('button')) return;
    if (zoomed) zoomTo(MIN_SCALE);
    else zoomTo(2);
  }

  function releasePointer(target: HTMLDivElement, pointerId: number) {
    try {
      if (target.hasPointerCapture(pointerId)) target.releasePointerCapture(pointerId);
    } catch {
      /* Захват указателя мог не установиться. */
    }
  }

  function onPointerDown(event: ReactPointerEvent<HTMLDivElement>) {
    if (event.pointerType === 'mouse' && event.button !== 0) return;
    if ((event.target as HTMLElement).closest('button')) return;
    skipClose.current = false;
    gesture.current = {
      onImage: Boolean((event.target as HTMLElement).closest('img')),
      moved: false,
    };
    pointers.current.add(event.pointerId);
    if (pointers.current.size > 1) {
      multiTouch.current = true;
      drag.current = null;
      return;
    }
    multiTouch.current = false;
    drag.current = {
      pointerId: event.pointerId,
      startX: event.clientX,
      startY: event.clientY,
      originX: offset.x,
      originY: offset.y,
    };
    try {
      event.currentTarget.setPointerCapture(event.pointerId);
    } catch {
      /* В jsdom и у синтетических событий захват указателя может быть недоступен. */
    }
  }

  function onPointerMove(event: ReactPointerEvent<HTMLDivElement>) {
    const state = drag.current;
    if (!state || state.pointerId !== event.pointerId || multiTouch.current) return;
    const dx = event.clientX - state.startX;
    const dy = event.clientY - state.startY;
    if (Math.abs(dx) > 4 || Math.abs(dy) > 4) {
      if (gesture.current) gesture.current.moved = true;
    }
    if (zoomed) {
      setOffset(clampOffset(state.originX + dx, state.originY + dy, scale));
    }
  }

  function finishSwipe(dx: number, dy: number) {
    if (zoomed || multiTouch.current) return;
    if (Math.abs(dx) < SWIPE_PX || Math.abs(dx) < Math.abs(dy)) return;
    if (dx < 0) goNext();
    else goPrev();
    skipClose.current = true;
    if (gesture.current) gesture.current.moved = true;
  }

  function endPointer(event: ReactPointerEvent<HTMLDivElement>, navigate: boolean) {
    pointers.current.delete(event.pointerId);
    const state = drag.current;
    releasePointer(event.currentTarget, event.pointerId);
    if (!state || state.pointerId !== event.pointerId) {
      if (pointers.current.size === 0) multiTouch.current = false;
      return;
    }
    const dx = event.clientX - state.startX;
    const dy = event.clientY - state.startY;
    drag.current = null;
    if (navigate) finishSwipe(dx, dy);
    if (pointers.current.size === 0) multiTouch.current = false;
  }

  function onPointerUp(event: ReactPointerEvent<HTMLDivElement>) {
    endPointer(event, true);
  }

  function onPointerCancel(event: ReactPointerEvent<HTMLDivElement>) {
    endPointer(event, false);
    gesture.current = null;
  }

  const album = images.filter((image) => image.messageKey === current.messageKey);
  const when = current.createdAt ? viewerWhenLabel(current.createdAt, timeZone) : '';
  const clock = current.createdAt ? clockLabel(current.createdAt, timeZone) : '';
  const author = current.authorName.trim() || 'Сообщение';

  function onStageClick(event: ReactMouseEvent<HTMLDivElement>) {
    if ((event.target as HTMLElement | null)?.closest('button, a')) return;
    if (skipClose.current) {
      skipClose.current = false;
      gesture.current = null;
      return;
    }
    const currentGesture = gesture.current;
    gesture.current = null;
    if (!currentGesture || currentGesture.onImage || currentGesture.moved) return;
    onClose();
  }

  const iconButton =
    'inline-flex h-11 w-11 items-center justify-center rounded-full text-white transition-colors hover:bg-white/15 focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-white disabled:cursor-not-allowed disabled:opacity-40';

  return createPortal(
    <div className="fixed inset-0 z-50">
      <div
        ref={dialogRef}
        role="dialog"
        aria-modal="true"
        aria-label="Просмотр изображения"
        tabIndex={-1}
        className="relative flex h-dvh w-full flex-col bg-dark/95 outline-none"
      >
        <p className="sr-only" aria-live="polite">
          {index + 1} из {images.length}
        </p>
        <div
          ref={stageRef}
          data-testid="chat-image-stage"
          data-scale={String(scale)}
          className="relative flex min-h-0 flex-1 items-center justify-center overflow-hidden touch-none"
          onClick={onStageClick}
          onDoubleClick={onDoubleClick}
          onPointerDown={onPointerDown}
          onPointerMove={onPointerMove}
          onPointerUp={onPointerUp}
          onPointerCancel={onPointerCancel}
        >
          {failed ? (
            <p className="px-4 py-8 text-center text-sm text-white/80">Не удалось показать изображение.</p>
          ) : (
            <img
              src={href}
              alt={label}
              draggable={false}
              className="max-h-full max-w-full select-none object-contain"
              style={{
                transform: `translate(${offset.x}px, ${offset.y}px) scale(${scale})`,
                cursor: zoomed ? 'grab' : 'zoom-in',
              }}
              onError={() => setFailed(true)}
            />
          )}

          {images.length > 1 && (
            <>
              <button
                type="button"
                aria-label="Предыдущее фото"
                disabled={!canPrev}
                onClick={goPrev}
                className="absolute left-2 top-1/2 z-10 flex h-11 w-11 -translate-y-1/2 items-center justify-center rounded-full bg-white/15 text-white transition-colors hover:bg-white/25 focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-white disabled:cursor-not-allowed disabled:opacity-40 sm:left-4"
              >
                <ChevronLeft size={22} aria-hidden />
              </button>
              <button
                type="button"
                aria-label="Следующее фото"
                disabled={!canNext}
                onClick={goNext}
                className="absolute right-2 top-1/2 z-10 flex h-11 w-11 -translate-y-1/2 items-center justify-center rounded-full bg-white/15 text-white transition-colors hover:bg-white/25 focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-white disabled:cursor-not-allowed disabled:opacity-40 sm:right-4"
              >
                <ChevronRight size={22} aria-hidden />
              </button>
            </>
          )}
        </div>

        <div className="grid grid-cols-[minmax(0,1fr)_auto] items-center gap-x-3 gap-y-2 px-3 pt-2 pb-[max(0.75rem,env(safe-area-inset-bottom))] sm:grid-cols-[minmax(8rem,1fr)_minmax(0,2fr)_auto] sm:px-5">
          <div className="col-start-1 row-start-1 flex min-w-0 items-center gap-2 text-white">
            <Avatar name={author} src={current.avatarSrc} size="sm" />
            <div className="min-w-0">
              <p className="truncate text-sm font-medium">{author}</p>
              {when ? (
                <p className="truncate text-xs text-white/70">
                  <span className="sm:hidden">{clock}</span>
                  <span className="hidden sm:inline">{when}</span>
                </p>
              ) : null}
            </div>
          </div>
          {album.length > 1 ? (
            <div
              className="col-span-2 row-start-2 flex min-w-0 items-center justify-center gap-1 overflow-x-auto sm:col-span-1 sm:col-start-2 sm:row-start-1"
              role="group"
              aria-label="Фото этого сообщения"
            >
              {album.map((image) => {
                const active = image.key === current.key;
                const galleryIndex = images.findIndex((item) => item.key === image.key);
                return (
                  <button
                    key={image.key}
                    type="button"
                    aria-label={`Показать фото ${image.name}`}
                    aria-current={active ? 'true' : undefined}
                    onClick={() => goTo(galleryIndex)}
                    className={`h-11 w-11 shrink-0 overflow-hidden rounded-md focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-white ${
                      active ? 'ring-2 ring-white' : 'opacity-70 hover:opacity-100'
                    }`}
                  >
                    <img
                      src={mediaFeedPreviewUrl(image.id)}
                      srcSet={mediaFeedPreviewSrcSet(image.id)}
                      sizes="44px"
                      alt=""
                      className="h-full w-full object-cover"
                    />
                  </button>
                );
              })}
            </div>
          ) : (
            <div className="hidden sm:col-start-2 sm:row-start-1 sm:block" />
          )}
          <div className="col-start-2 row-start-1 flex shrink-0 items-center justify-self-end sm:col-start-3">
            <button
              type="button"
              aria-label="Уменьшить"
              disabled={scale <= MIN_SCALE}
              onClick={() => zoomBy(-SCALE_STEP)}
              className={iconButton}
            >
              <Minus size={18} aria-hidden />
            </button>
            <button
              type="button"
              aria-label="Исходный масштаб"
              disabled={!zoomed}
              onClick={() => zoomTo(MIN_SCALE)}
              className={iconButton}
            >
              <RotateCcw size={18} aria-hidden />
            </button>
            <button
              type="button"
              aria-label="Увеличить"
              disabled={scale >= MAX_SCALE}
              onClick={() => zoomBy(SCALE_STEP)}
              className={iconButton}
            >
              <Plus size={18} aria-hidden />
            </button>
            <a
              href={href}
              download={label}
              aria-label="Скачать"
              className={iconButton}
            >
              <Download size={18} aria-hidden />
            </a>
            <CloseButton variant="overlay" onClick={onClose} />
          </div>
        </div>
      </div>
    </div>,
    document.body,
  );
}
