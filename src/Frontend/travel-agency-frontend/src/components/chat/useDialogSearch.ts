import { useEffect, useRef, useState } from 'react';
import { isCanceled, searchConversation } from '@/api/chat';

const DEBOUNCE_MS = 300;
export const DIALOG_QUERY_MAX = 100;

type Filter = { bookingId?: string | null; withoutBooking?: boolean };

export type DialogSearch = {
  open: boolean;
  query: string;
  loading: boolean;
  error: boolean;
  counter: string;
  currentId: string | null;
  openSearch: () => void;
  closeSearch: () => void;
  setQuery: (value: string) => void;
  go: (step: -1 | 1) => void;
  retry: () => void;
};

type Options = {
  conversationId: string | null;
  exists: boolean;
  filter: Filter;
  seed: string | null;
  showAround: (seq: number) => Promise<string | null>;
  cancelLocate: () => void;
  reload: () => void;
};

function counterText(index: number, seqs: number[], total: number): string {
  if (seqs.length === 0) return 'нет совпадений';
  const offset = total > seqs.length ? total - seqs.length : 0;
  return `${offset + index + 1} из ${total}`;
}

export function useDialogSearch({
  conversationId,
  exists,
  filter,
  seed,
  showAround,
  cancelLocate,
  reload,
}: Options): DialogSearch {
  const [open, setOpen] = useState(false);
  const [query, setQueryState] = useState('');
  const [debounced, setDebounced] = useState('');
  const [seqs, setSeqs] = useState<number[]>([]);
  const [total, setTotal] = useState(0);
  const [index, setIndex] = useState(0);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState(false);
  const [attempt, setAttempt] = useState(0);
  const restartPending = useRef(false);
  const [currentId, setCurrentId] = useState<string | null>(null);
  const [seenSeed, setSeenSeed] = useState('');
  const showAroundRef = useRef(showAround);
  const cancelLocateRef = useRef(cancelLocate);
  const reloadRef = useRef(reload);

  useEffect(() => {
    showAroundRef.current = showAround;
    cancelLocateRef.current = cancelLocate;
    reloadRef.current = reload;
  }, [cancelLocate, reload, showAround]);

  const seedKey = seed && conversationId ? `${conversationId}:${seed}` : '';
  if (seed && seedKey && seedKey !== seenSeed) {
    setSeenSeed(seedKey);
    setOpen(true);
    setQueryState(seed.slice(0, DIALOG_QUERY_MAX));
    setDebounced(seed.trim());
    setIndex(0);
    setSeqs([]);
    setTotal(0);
    setCurrentId(null);
    setLoading(seed.trim() !== '');
    setError(false);
    setAttempt((value) => value + 1);
  }

  useEffect(() => {
    const trimmed = query.trim();
    const timer = window.setTimeout(() => {
      setDebounced(trimmed);
      // Перезапуск после правки выполняется здесь же, с той же задержкой, что и обычный поиск.
      if (restartPending.current) {
        restartPending.current = false;
        if (trimmed !== '') setAttempt((value) => value + 1);
      }
    }, DEBOUNCE_MS);
    return () => window.clearTimeout(timer);
  }, [query]);

  useEffect(() => {
    if (!open || !conversationId || !exists || debounced === '') {
      return;
    }
    const controller = new AbortController();
    let stale = false;
    void searchConversation(conversationId, debounced, {
      bookingId: filter.bookingId,
      withoutBooking: filter.withoutBooking,
      signal: controller.signal,
    })
      .then((hit) => {
        if (stale) return;
        setSeqs(hit.seqs);
        setTotal(hit.total);
        setIndex(0);
        setLoading(false);
        setError(false);
      })
      .catch((caught: unknown) => {
        if (stale || isCanceled(caught)) return;
        setSeqs([]);
        setTotal(0);
        setLoading(false);
        setError(true);
      });
    return () => {
      stale = true;
      controller.abort();
    };
  }, [attempt, conversationId, debounced, exists, filter.bookingId, filter.withoutBooking, open]);

  const searching = open && debounced !== '' && Boolean(conversationId) && exists;
  const currentSeq = searching ? (seqs[index] ?? null) : null;

  useEffect(() => {
    if (currentSeq == null) return;
    let stale = false;
    void showAroundRef
      .current(currentSeq)
      .then((id) => {
        if (stale) return;
        setCurrentId(id);
        if (id != null) setError(false);
      })
      .catch(() => {
        if (!stale) setError(true);
      });
    return () => {
      stale = true;
      cancelLocateRef.current();
    };
  }, [attempt, currentSeq]);

  function openSearch() {
    setOpen(true);
  }

  function closeSearch() {
    setOpen(false);
    setQueryState('');
    setDebounced('');
    setSeqs([]);
    setTotal(0);
    setIndex(0);
    setCurrentId(null);
    setError(false);
    setLoading(false);
    cancelLocateRef.current();
    reloadRef.current();
  }

  function setQuery(value: string) {
    const next = value.slice(0, DIALOG_QUERY_MAX);
    setQueryState(next);
    setIndex(0);
    setSeqs([]);
    setCurrentId(null);
    cancelLocateRef.current();
    if (next.trim() === '') {
      setSeqs([]);
      setTotal(0);
      setCurrentId(null);
      setError(false);
      setLoading(false);
    } else {
      setLoading(true);
      // Запрос вернулся к уже применённому значению раньше, чем сработала задержка:
      // применённое значение не меняется, поэтому поиск перезапускается по окончании задержки.
      if (next.trim() === debounced) restartPending.current = true;
    }
  }

  function go(step: -1 | 1) {
    if (seqs.length === 0) return;
    setIndex((current) => {
      if (step > 0) return current + 1 >= seqs.length ? 0 : current + 1;
      return current <= 0 ? 0 : current - 1;
    });
  }

  const visibleSeqs = searching ? seqs : [];
  const counter = !searching ? '' : loading ? 'Идёт поиск' : error ? '' : counterText(index, visibleSeqs, total);

  return {
    open,
    query,
    loading: searching && loading,
    error: searching && error,
    counter,
    currentId: searching ? currentId : null,
    openSearch,
    closeSearch,
    setQuery,
    go,
    retry: () => {
      setLoading(true);
      setError(false);
      setAttempt((value) => value + 1);
    },
  };
}
