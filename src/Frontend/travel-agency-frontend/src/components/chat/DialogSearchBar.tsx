import { useEffect, useId, useRef, type KeyboardEvent, type RefObject } from 'react';
import { ArrowDown, ArrowUp, Search } from 'lucide-react';
import CloseButton from '@/components/ui/CloseButton';
import { DIALOG_QUERY_MAX, type DialogSearch } from './useDialogSearch';

export function DialogSearchBar({
  search,
  openerRef,
}: {
  search: DialogSearch;
  openerRef: RefObject<HTMLButtonElement | null>;
}) {
  const statusId = useId();
  const inputRef = useRef<HTMLInputElement>(null);
  const closeRef = useRef(search.closeSearch);

  useEffect(() => {
    closeRef.current = search.closeSearch;
  }, [search.closeSearch]);

  useEffect(() => {
    if (!search.open) return;
    inputRef.current?.focus();
    function onKey(event: globalThis.KeyboardEvent) {
      if (event.key !== 'Escape' || event.defaultPrevented) return;
      const target = event.target;
      if (target instanceof Element && target.closest('[role="dialog"]')) return;
      event.preventDefault();
      closeRef.current();
      window.requestAnimationFrame(() => openerRef.current?.focus());
    }
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, [openerRef, search.open]);

  if (!search.open) return null;

  function finish() {
    search.closeSearch();
    window.requestAnimationFrame(() => openerRef.current?.focus());
  }

  function onKeyDown(event: KeyboardEvent<HTMLDivElement>) {
    if (event.key === 'Escape') {
      event.preventDefault();
      event.stopPropagation();
      finish();
      return;
    }
    if (event.key === 'Enter') {
      event.preventDefault();
      search.go(event.shiftKey ? -1 : 1);
      return;
    }
    if (event.key === 'ArrowUp') {
      event.preventDefault();
      search.go(-1);
    }
    if (event.key === 'ArrowDown') {
      event.preventDefault();
      search.go(1);
    }
  }

  return (
    <div
      className="flex shrink-0 flex-wrap items-center gap-1 border-b border-sand bg-white px-2 py-2 md:gap-2 md:px-3"
      onKeyDown={onKeyDown}
    >
      <Search size={18} className="shrink-0 text-warm-gray" aria-hidden />
      <input
        ref={inputRef}
        value={search.query}
        onChange={(event) => search.setQuery(event.target.value)}
        maxLength={DIALOG_QUERY_MAX}
        aria-label="Поиск в диалоге"
        placeholder="Поиск в диалоге"
        className="min-w-0 flex-1 bg-transparent text-base text-dark outline-none placeholder:text-warm-gray focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-primary md:text-sm"
      />
      <span id={statusId} className="min-w-0 max-w-[9.5rem] truncate text-xs text-warm-gray" aria-live="polite" aria-atomic="true">
        {search.error ? 'Не удалось выполнить поиск' : search.counter}
      </span>
      <button
        type="button"
        aria-label="Предыдущее совпадение"
        className="flex h-10 w-10 shrink-0 cursor-pointer items-center justify-center rounded-full text-dark/70 hover:bg-sand"
        onClick={() => search.go(-1)}
      >
        <ArrowUp size={16} aria-hidden />
      </button>
      <button
        type="button"
        aria-label="Следующее совпадение"
        className="flex h-10 w-10 shrink-0 cursor-pointer items-center justify-center rounded-full text-dark/70 hover:bg-sand"
        onClick={() => search.go(1)}
      >
        <ArrowDown size={16} aria-hidden />
      </button>
      {search.error && (
        <button type="button" className="shrink-0 cursor-pointer text-sm font-medium text-primary" onClick={search.retry}>
          Повторить
        </button>
      )}
      <CloseButton aria-label="Закрыть поиск" className="shrink-0" onClick={finish} />
    </div>
  );
}
