import { useEffect, useId, useRef, type ReactNode } from 'react';
import { ChevronDown } from 'lucide-react';
import clsx from 'clsx';
import { Button } from '@/components/ui';
import { useDesktopBar } from './useHotelLayout';

export interface FilterCardItem<T extends string> {
  id: T;
  title: string;
  value: string;
  size?: 's' | 'm';
  content: ReactNode;
}

interface FilterCardGridProps<T extends string> {
  rows: FilterCardItem<T>[][];
  order: readonly T[];
  openId: T | null;
  phone: boolean;
  hintIdle: string;
  onToggle: (id: T) => void;
  onClose: () => void;
  onNext: () => void;
  lastAction?: { label: string; onClick: () => void };
  footer: ReactNode;
}

const FOCUSABLE =
  'button:not([disabled]), [href], input:not([disabled]), select:not([disabled]), textarea:not([disabled]), [tabindex]:not([tabindex="-1"])';

function firstControl(root: HTMLElement | null): HTMLElement | undefined {
  if (!root) return undefined;
  return Array.from(root.querySelectorAll<HTMLElement>(FOCUSABLE)).find((node) => node.tabIndex !== -1);
}

function cardSpan(size: 's' | 'm' | undefined, columns: number): number {
  if (columns < 2) return 1;
  return size === 'm' ? Math.min(2, columns) : 1;
}

function splitVisualRows<T extends string>(items: FilterCardItem<T>[], columns: number): FilterCardItem<T>[][] {
  const lines: FilterCardItem<T>[][] = [];
  let current: FilterCardItem<T>[] = [];
  let used = 0;
  for (const item of items) {
    const span = cardSpan(item.size, columns);
    if (current.length > 0 && used + span > columns) {
      lines.push(current);
      current = [];
      used = 0;
    }
    current.push(item);
    used += span;
  }
  if (current.length > 0) lines.push(current);
  return lines;
}

function spokenValue(value: string): string {
  return value.replace(/\n/g, ', ');
}

function CardFace({
  title,
  value,
  expanded,
  controls,
  buttonRef,
  onToggle,
}: {
  title: string;
  value: string;
  expanded: boolean;
  controls: string;
  buttonRef: (node: HTMLButtonElement | null) => void;
  onToggle: () => void;
}) {
  return (
    <button
      ref={buttonRef}
      type="button"
      aria-expanded={expanded}
      aria-controls={controls}
      aria-label={`${title}: ${spokenValue(value)}`}
      onClick={onToggle}
      className={clsx(
        'flex h-[94px] w-full items-start justify-between gap-3 px-5 py-4 text-left',
        'focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-primary',
      )}
    >
      <span className="min-w-0">
        <span data-filter-title className="mb-1 block text-xs font-semibold text-primary">
          {title}
        </span>
        <span data-filter-value className="block whitespace-pre-line text-base leading-[21px] text-dark">
          {value}
        </span>
      </span>
      <span
        aria-hidden="true"
        className={clsx(
          'mt-1 flex h-7 w-7 shrink-0 items-center justify-center rounded-full',
          expanded ? 'bg-primary text-white' : 'bg-sand text-primary',
        )}
      >
        <ChevronDown size={16} className={clsx('transition-transform', expanded && 'rotate-180')} />
      </span>
    </button>
  );
}

export default function FilterCardGrid<T extends string>({
  rows,
  order,
  openId,
  phone,
  hintIdle,
  onToggle,
  onClose,
  onNext,
  lastAction,
  footer,
}: FilterCardGridProps<T>) {
  const baseId = useId();
  const contentRef = useRef<HTMLDivElement>(null);
  const buttons = useRef(new Map<T, HTMLButtonElement>());
  const lastOpenId = useRef<T | null>(null);
  const desktop = useDesktopBar();
  const columns = phone ? 1 : desktop ? 4 : 2;
  const lines = splitVisualRows(rows.flat(), columns);
  const openItem = lines.flat().find((item) => item.id === openId) ?? null;
  const stepIndex = openId ? order.indexOf(openId) : -1;
  const hint =
    openItem && stepIndex >= 0 ? `Шаг ${stepIndex + 1} из ${order.length}: ${openItem.title}` : hintIdle;
  const isLast = Boolean(openId && order[order.length - 1] === openId);

  useEffect(() => {
    if (openId) {
      lastOpenId.current = openId;
      const frame = window.requestAnimationFrame(() => {
        firstControl(contentRef.current)?.focus();
      });
      return () => window.cancelAnimationFrame(frame);
    }
    const closed = lastOpenId.current;
    lastOpenId.current = null;
    const active = document.activeElement;
    const focusLost = !active || active === document.body || !document.contains(active);
    if (closed && focusLost) buttons.current.get(closed)?.focus();
  }, [openId, phone]);

  useEffect(() => {
    if (!openId) return;
    function onKey(event: KeyboardEvent) {
      if (event.key !== 'Escape') return;
      event.preventDefault();
      const current = openId;
      onClose();
      if (current) buttons.current.get(current)?.focus();
    }
    document.addEventListener('keydown', onKey, true);
    return () => document.removeEventListener('keydown', onKey, true);
  }, [openId, onClose]);

  function panelBody(item: FilterCardItem<T>) {
    const last = isLast && lastAction;
    return (
      <div ref={contentRef} className="flex min-w-0 flex-col gap-4">
        {item.content}
        <div className="flex justify-end">
          {last ? (
            <Button type="button" className="min-h-11 whitespace-nowrap" onClick={lastAction.onClick}>
              {lastAction.label}
            </Button>
          ) : (
            <Button type="button" className="min-h-11 whitespace-nowrap" onClick={onNext}>
              Далее
            </Button>
          )}
        </div>
      </div>
    );
  }

  return (
    <div className="flex flex-col gap-4" data-filter-grid>
      {lines.map((row, rowIndex) => {
        const openInRow = row.find((item) => item.id === openId) ?? null;
        return (
          <div key={row.map((item) => item.id).join('-')} className="flex flex-col gap-4">
            <div
              data-filter-row={rowIndex}
              className="grid grid-cols-1 items-stretch gap-4 md:grid-cols-2 lg:grid-cols-4"
            >
              {row.map((item) => {
                const expanded = item.id === openId;
                const panelId = `${baseId}-${item.id}`;
                return (
                  <section
                    key={item.id}
                    data-filter-card={item.id}
                    data-filter-size={item.size ?? 's'}
                    className={clsx(
                      'min-w-0 rounded-[16px] border bg-white shadow-card',
                      item.size === 'm' ? 'md:col-span-2' : 'col-span-1',
                      expanded ? 'border-primary bg-primary/5 shadow-[0_0_0_1px_#2C5282]' : 'border-sand',
                    )}
                  >
                    <CardFace
                      title={item.title}
                      value={item.value}
                      expanded={expanded}
                      controls={panelId}
                      buttonRef={(node) => {
                        if (node) buttons.current.set(item.id, node);
                        else buttons.current.delete(item.id);
                      }}
                      onToggle={() => onToggle(item.id)}
                    />
                    {phone && expanded ? (
                      <div id={panelId} className="border-t border-sand px-5 pb-4 pt-3">
                        {panelBody(item)}
                      </div>
                    ) : null}
                  </section>
                );
              })}
            </div>
            {!phone && openInRow ? (
              <section
                id={`${baseId}-${openInRow.id}`}
                data-filter-editor={openInRow.id}
                className="grid gap-6 rounded-[16px] border border-primary bg-white p-5 shadow-[0_0_0_1px_#2C5282] md:grid-cols-[minmax(12rem,16rem)_minmax(0,1fr)]"
              >
                <div>
                  <p className="mb-1 text-xs font-semibold text-primary">{openInRow.title}</p>
                  <p className="whitespace-pre-line text-lg leading-6 text-dark">{openInRow.value}</p>
                  <p className="mt-3 text-xs text-warm-gray">
                    Выберите значение и нажмите «Далее», чтобы перейти к следующей карточке
                  </p>
                </div>
                {panelBody(openInRow)}
              </section>
            ) : null}
          </div>
        );
      })}
      <div className="flex flex-col gap-3 md:flex-row md:items-center">
        <p className="text-sm text-warm-gray md:mr-auto">{hint}</p>
        <div className="flex flex-col gap-2 md:flex-row md:justify-end">{footer}</div>
      </div>
    </div>
  );
}
