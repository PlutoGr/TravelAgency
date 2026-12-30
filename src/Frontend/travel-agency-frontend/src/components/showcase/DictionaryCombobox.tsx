import { useId, useLayoutEffect, useMemo, useRef, useState, type KeyboardEvent } from 'react';
import { createPortal } from 'react-dom';
import clsx from 'clsx';
import type { SupplyDictionaryItem } from '@/api/supplyDictionaries';

interface DictionaryComboboxProps {
  id: string;
  label: string;
  items: readonly SupplyDictionaryItem[];
  selectedId: string | null;
  text: string;
  onTextChange: (text: string) => void;
  onSelect: (item: SupplyDictionaryItem | null) => void;
  placeholder?: string;
  emptyOption?: string;
  invalid?: boolean;
  error?: string;
  disabled?: boolean;
}

export default function DictionaryCombobox({
  id,
  label,
  items,
  selectedId,
  text,
  onTextChange,
  onSelect,
  placeholder = 'Начните печатать и выберите из списка',
  emptyOption,
  invalid = false,
  error,
  disabled = false,
}: DictionaryComboboxProps) {
  const listId = useId();
  const errorId = `${id}-error`;
  const anchorRef = useRef<HTMLDivElement>(null);
  const [open, setOpen] = useState(false);
  const [active, setActive] = useState(0);
  const [box, setBox] = useState({
    top: 0,
    bottom: 0,
    left: 0,
    width: 0,
    maxHeight: 192,
    placeBelow: true,
  });

  const filtered = useMemo(() => {
    const query = text.trim().toLowerCase();
    const matched = query ? items.filter((item) => item.name.toLowerCase().includes(query)) : [...items];
    return matched;
  }, [items, text]);

  const options = emptyOption ? [{ id: '', name: emptyOption, parentId: null }, ...filtered] : filtered;

  useLayoutEffect(() => {
    if (!open) return;
    function place() {
      const rect = anchorRef.current?.getBoundingClientRect();
      if (!rect) return;
      const viewport = window.visualViewport;
      const viewTop = viewport?.offsetTop ?? 0;
      const viewLeft = viewport?.offsetLeft ?? 0;
      const viewHeight = viewport?.height ?? window.innerHeight;
      const viewWidth = viewport?.width ?? window.innerWidth;
      const gap = 4;
      const margin = 8;
      const preferred = 192;
      const spaceBelow = viewTop + viewHeight - rect.bottom - gap - margin;
      const spaceAbove = rect.top - viewTop - gap - margin;
      const placeBelow = spaceBelow >= 120 || spaceBelow >= spaceAbove;
      const available = Math.max(placeBelow ? spaceBelow : spaceAbove, 96);
      const width = Math.min(rect.width, Math.max(viewWidth - margin * 2, 0));
      const left = Math.min(Math.max(rect.left, viewLeft + margin), viewLeft + viewWidth - margin - width);
      setBox({
        top: rect.bottom + gap,
        bottom: window.innerHeight - rect.top + gap,
        left,
        width,
        maxHeight: Math.min(preferred, available),
        placeBelow,
      });
    }
    place();
    window.addEventListener('resize', place);
    window.addEventListener('scroll', place, true);
    window.visualViewport?.addEventListener('resize', place);
    window.visualViewport?.addEventListener('scroll', place);
    return () => {
      window.removeEventListener('resize', place);
      window.removeEventListener('scroll', place, true);
      window.visualViewport?.removeEventListener('resize', place);
      window.visualViewport?.removeEventListener('scroll', place);
    };
  }, [open, text, options.length]);

  function choose(item: SupplyDictionaryItem | null) {
    onSelect(item);
    onTextChange(item?.name ?? '');
    setOpen(false);
  }

  function onKeyDown(event: KeyboardEvent<HTMLInputElement>) {
    if (event.key === 'ArrowDown') {
      event.preventDefault();
      setOpen(true);
      setActive((current) => Math.min(current + 1, Math.max(options.length - 1, 0)));
    } else if (event.key === 'ArrowUp') {
      event.preventDefault();
      setOpen(true);
      setActive((current) => Math.max(current - 1, 0));
    } else if (event.key === 'Enter' && open && options[active]) {
      event.preventDefault();
      const option = options[active];
      choose(option.id ? option : null);
    } else if (event.key === 'Escape') {
      event.preventDefault();
      event.stopPropagation();
      setOpen(false);
    }
  }

  return (
    <div className="relative" ref={anchorRef}>
      <label htmlFor={id} className="mb-1.5 block text-xs font-medium text-warm-gray">
        {label}
      </label>
      <input
        id={id}
        role="combobox"
        aria-expanded={open}
        aria-controls={listId}
        aria-autocomplete="list"
        aria-invalid={invalid || undefined}
        aria-describedby={error ? errorId : undefined}
        autoComplete="off"
        disabled={disabled}
        value={text}
        placeholder={placeholder}
        onFocus={() => setOpen(true)}
        onChange={(event) => {
          const next = event.target.value;
          onTextChange(next);
          setOpen(true);
          setActive(0);
          const selected = items.find((item) => item.id === selectedId);
          if (!selected || selected.name !== next) onSelect(null);
        }}
        onBlur={() => {
          window.setTimeout(() => setOpen(false), 120);
        }}
        onKeyDown={onKeyDown}
        className={clsx(
          'w-full rounded-[12px] border bg-white px-4 py-2.5 text-sm text-dark outline-none placeholder:text-warm-gray focus:border-primary focus:ring-2 focus:ring-primary/10',
          invalid ? 'border-red-400' : 'border-sand',
        )}
      />
      {open && !disabled &&
        createPortal(
          <ul
            id={listId}
            role="listbox"
            style={{
              top: box.placeBelow ? box.top : undefined,
              bottom: box.placeBelow ? undefined : box.bottom,
              left: box.left,
              width: box.width,
              maxHeight: box.maxHeight,
            }}
            className="fixed z-[60] overflow-auto rounded-[12px] border border-sand bg-white py-1 shadow-card"
          >
            {options.length === 0 && <li className="px-4 py-2 text-sm text-warm-gray">Ничего не найдено</li>}
            {options.map((item, index) => (
              <li key={item.id || 'empty'}>
                <button
                  type="button"
                  role="option"
                  aria-selected={item.id ? item.id === selectedId : !selectedId}
                  className={clsx(
                    'w-full px-4 py-2 text-left text-sm hover:bg-sand',
                    index === active ? 'bg-sand' : 'bg-white',
                  )}
                  onMouseDown={(event) => event.preventDefault()}
                  onClick={() => choose(item.id ? item : null)}
                >
                  {item.name}
                </button>
              </li>
            ))}
          </ul>,
          document.body,
        )}
      {error && (
        <p id={errorId} className="mt-1 text-sm text-red-500">
          {error}
        </p>
      )}
    </div>
  );
}
