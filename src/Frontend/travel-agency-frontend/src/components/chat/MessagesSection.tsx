import { useCallback, useEffect, useLayoutEffect, useRef, useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import { Search, X } from 'lucide-react';
import { useAuthStore } from '@/store/authStore';
import { useWideScreen } from '@/components/common/useWideScreen';
import {
  ensureChatConnected,
  getConversation,
  getMyConversation,
  getUnread,
  isCanceled,
  listConversations,
  sendConversationMessage,
  sendMyMessage,
  subscribeChat,
  type ConversationListItem,
} from '@/api/chat';
import { dayLabel, userTimeZone, type ConversationDetails, type ThreadMessage } from '@/api/chatModel';
import { ThreadEmpty, ThreadError, ThreadLoading } from '@/components/thread/ThreadState';
import { useUnreadStore } from './unreadStore';
import ConversationPane, { type Viewer } from './ConversationPane';
import { adoptComposerDraft, draftKey } from '@/store/composerDraft';
import { hasRight, RIGHT } from '@/domain/rights';
import { useMessagesUiStore } from './messagesUiStore';
import { useChatViewportLock } from './useChatViewportLock';

type Audience = 'client' | 'staff';
type StaffTab = 'mine' | 'all';

function viewerOf(user: { id: string; firstName: string; lastName: string; avatar?: string; role: string }): Viewer {
  const role = user.role === 'admin' ? 'admin' : user.role === 'manager' ? 'manager' : 'client';
  return {
    id: user.id,
    name: `${user.firstName} ${user.lastName}`.trim(),
    avatar: user.avatar,
    role,
  };
}

function countLabel(count: number): string {
  if (count > 99) return '99+';
  return String(count);
}

function staffTab(search: URLSearchParams, role: string | undefined): StaffTab {
  const value = search.get('tab');
  if (value === 'all') return 'all';
  if (value !== null) return 'mine';
  return role === 'admin' ? 'all' : 'mine';
}

const LIST_QUIET_MS = 300;
const SEARCH_DEBOUNCE_MS = 300;
const SEARCH_MAX = 100;

function timeOf(value: string | null): number {
  if (!value) return 0;
  const parsed = Date.parse(value);
  return Number.isNaN(parsed) ? 0 : parsed;
}

function mergeConversations(current: ConversationListItem[], fresh: ConversationListItem[]): ConversationListItem[] {
  const byId = new Map(current.map((item) => [item.id, item]));
  for (const item of fresh) byId.set(item.id, item);
  return [...byId.values()].sort((left, right) => timeOf(right.lastMessageAt) - timeOf(left.lastMessageAt));
}

export default function MessagesSection({ audience }: { audience: Audience }) {
  const wide = useWideScreen();
  const user = useAuthStore((state) => state.user);
  const role = user?.role;
  const setSnapshot = useUnreadStore((state) => state.setSnapshot);
  const mine = useUnreadStore((state) => state.mine);
  const all = useUnreadStore((state) => state.all);
  const [params, setParams] = useSearchParams();
  const tab: StaffTab = staffTab(params, role);
  const selectedId = params.get('chat');
  const [details, setDetails] = useState<ConversationDetails | null>(null);
  const [items, setItems] = useState<ConversationListItem[]>([]);
  const [nextCursor, setNextCursor] = useState<string | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [moreError, setMoreError] = useState(false);
  const bookingJump = params.get('booking');
  const [phoneOpen, setPhoneOpen] = useState(false);
  const [openedForBooking, setOpenedForBooking] = useState<string | null>(null);
  if (bookingJump && details && openedForBooking !== bookingJump) {
    setOpenedForBooking(bookingJump);
    setPhoneOpen(true);
  }
  const [listVersion, setListVersion] = useState(0);
  const [loadedTab, setLoadedTab] = useState<StaffTab | null>(null);
  const [draftQuery, setDraftQuery] = useState('');
  const [appliedQuery, setAppliedQuery] = useState('');
  const [loadedQuery, setLoadedQuery] = useState('');
  // Автооткрытие первого чата допустимо только при первой загрузке списка и при смене
  // вкладки без запроса. Поиск по списку и его очистка сами чат не открывают.
  const [autoOpenAllowed, setAutoOpenAllowed] = useState(true);
  const [autoOpenTab, setAutoOpenTab] = useState(tab);
  // Смена вкладки любым способом, включая адрес и историю, снова разрешает автооткрытие,
  // если поле поиска пустое.
  if (tab !== autoOpenTab) {
    setAutoOpenTab(tab);
    setAutoOpenAllowed(draftQuery.trim() === '');
  }
  const [dialogSeed, setDialogSeed] = useState<string | null>(null);
  const [seededFor, setSeededFor] = useState<string | null>(null);
  if ((selectedId ?? null) !== seededFor) {
    setSeededFor(selectedId ?? null);
    setDialogSeed(selectedId ? appliedQuery.trim() || null : null);
  }
  const listLoad = useRef(0);
  const pageCount = useRef(0);
  const quietTimer = useRef<number | null>(null);
  const tabRef = useRef(tab);
  const cursorRef = useRef<string | null>(null);
  tabRef.current = tab;

  function putCursor(cursor: string | null) {
    cursorRef.current = cursor;
    setNextCursor(cursor);
  }

  const timeZone = userTimeZone();
  useChatViewportLock(true);

  useEffect(() => {
    const timer = window.setTimeout(() => setAppliedQuery(draftQuery.trim()), SEARCH_DEBOUNCE_MS);
    return () => window.clearTimeout(timer);
  }, [draftQuery]);

  useEffect(() => {
    if (!role) return;
    const controller = new AbortController();
    let cancelled = false;
    const load = ++listLoad.current;
    const switchingTab = audience === 'staff' && loadedTab !== null && loadedTab !== tab;
    const switchingQuery = audience === 'staff' && loadedTab !== null && loadedQuery !== appliedQuery;
    const reset = switchingTab || switchingQuery;
    const quiet = !reset && (audience === 'client' ? details !== null : items.length > 0);
    setError(null);
    if (reset) {
      setItems([]);
      putCursor(null);
      setLoadedTab(null);
      setMoreError(false);
      setLoading(true);
      pageCount.current = 0;
    } else if (!quiet) setLoading(true);
    const run = async () => {
      try {
        if (audience === 'client') {
          const conversation = await getMyConversation();
          if (cancelled) return;
          setDetails(conversation);
          setItems([]);
        } else {
          const page = await listConversations(
            tab,
            null,
            appliedQuery || null,
            controller.signal,
          );
          if (cancelled || load !== listLoad.current) return;
          if (quiet && pageCount.current > 1) {
            setItems((prev) => mergeConversations(prev, page.items));
          } else if (quiet) {
            setItems((prev) => mergeConversations(prev, page.items));
            putCursor(page.nextCursor);
          } else {
            setItems(page.items);
            putCursor(page.nextCursor);
            pageCount.current = 1;
          }
          setLoadedTab(tab);
          setLoadedQuery(appliedQuery);
        }
      } catch (error) {
        if (!cancelled && !isCanceled(error)) setError('Не удалось загрузить сообщения');
      } finally {
        if (!cancelled) setLoading(false);
      }
    };
    void run();
    return () => {
      cancelled = true;
      controller.abort();
    };
  }, [appliedQuery, audience, listVersion, role, tab]);

  useEffect(() => {
    if (!role) return;
    void getUnread()
      .then(setSnapshot)
      .catch(() => {});
    void ensureChatConnected().catch(() => {});
    return subscribeChat({
      onMessage: () => scheduleListRefresh(),
      onConversation: () => scheduleListRefresh(),
      onRead: () => {
        void getUnread().then(setSnapshot).catch(() => {});
      },
    });
  }, [role, setSnapshot]);

  useEffect(
    () => () => {
      if (quietTimer.current != null) window.clearTimeout(quietTimer.current);
    },
    [],
  );

  useEffect(() => {
    if (audience !== 'client' || !details?.id) return;
    adoptComposerDraft(draftKey(null, details.clientId), details.id);
  }, [audience, details?.clientId, details?.id]);

  useEffect(() => {
    if (!autoOpenAllowed || appliedQuery !== '' || draftQuery.trim() !== '') return;
    if (!wide || audience !== 'staff' || loading || loadedTab !== tab || loadedQuery !== appliedQuery || selectedId || items.length === 0) return;
    const id = items[0].id;
    setParams((prev) => {
      const next = new URLSearchParams(prev);
      const urlTab = staffTab(next, role);
      if (next.get('chat') || urlTab !== tab) return prev;
      next.set('chat', id);
      next.delete('booking');
      return next;
    }, { replace: true });
  }, [appliedQuery, audience, autoOpenAllowed, draftQuery, items, loadedQuery, loadedTab, loading, role, selectedId, setParams, tab, wide]);

  const showDialog = audience === 'client' ? wide || phoneOpen : wide || Boolean(selectedId);
  const showList = wide || !showDialog;
  const setPhoneDialogOpen = useMessagesUiStore((state) => state.setPhoneDialogOpen);

  useLayoutEffect(() => {
    setPhoneDialogOpen(!wide && showDialog);
    return () => setPhoneDialogOpen(false);
  }, [setPhoneDialogOpen, showDialog, wide]);

  const consumeBookingJump = useCallback(() => {
    setParams((prev) => {
      if (!prev.get('booking')) return prev;
      const next = new URLSearchParams(prev);
      next.delete('booking');
      return next;
    }, { replace: true });
  }, [setParams]);

  function selectChat(id: string) {
    setDialogSeed(appliedQuery.trim() || null);
    setParams((prev) => {
      const next = new URLSearchParams(prev);
      next.set('chat', id);
      if (prev.get('chat') !== id) next.delete('booking');
      return next;
    });
    setPhoneOpen(true);
  }

  function changeTab(nextTab: StaffTab) {
    if (nextTab === tab) return;
    setItems([]);
    putCursor(null);
    setLoadedTab(null);
    setMoreError(false);
    setLoading(true);
    pageCount.current = 0;
    setParams((prev) => {
      const next = new URLSearchParams(prev);
      next.set('tab', nextTab);
      next.delete('chat');
      next.delete('booking');
      return next;
    });
    setPhoneOpen(false);
  }

  function scheduleListRefresh() {
    if (quietTimer.current != null) window.clearTimeout(quietTimer.current);
    quietTimer.current = window.setTimeout(() => {
      quietTimer.current = null;
      setListVersion((value) => value + 1);
    }, LIST_QUIET_MS);
  }

  async function showMore() {
    if (!nextCursor) return;
    const requestedTab = tab;
    const requestedCursor = nextCursor;
    const load = listLoad.current;
    setMoreError(false);
    try {
      const page = await listConversations(requestedTab, requestedCursor, appliedQuery || null);
      if (requestedTab !== tabRef.current || load !== listLoad.current || requestedCursor !== cursorRef.current) return;
      setItems((prev) => {
        const known = new Set(prev.map((item) => item.id));
        return [...prev, ...page.items.filter((item) => !known.has(item.id))];
      });
      pageCount.current += 1;
      putCursor(page.nextCursor);
    } catch {
      if (requestedTab === tabRef.current && load === listLoad.current) setMoreError(true);
    }
  }

  function born(message: ThreadMessage) {
    if (details) adoptComposerDraft(draftKey(details.id, details.clientId), message.conversationId);
    setDetails((prev) =>
      prev
        ? { ...prev, id: message.conversationId, exists: true }
        : prev,
    );
    scheduleListRefresh();
  }

  if (!user) return <ThreadLoading />;

  const viewer = viewerOf(user);
  const selected = items.find((item) => item.id === selectedId) ?? null;

  return (
    <section
      aria-label="Сообщения"
      className="flex h-full min-h-0 flex-1 flex-col overflow-hidden bg-white touch-manipulation"
    >
      <h1 className="sr-only">Сообщения</h1>
      <div className="flex min-h-0 flex-1 overflow-hidden bg-white">
        {showList && (
          <div
            className={`flex min-h-0 flex-col border-sand ${wide ? 'w-[320px] shrink-0 border-r' : 'w-full'}`}
          >
            <div className="shrink-0 border-b border-sand px-4 py-3">
              <p className="font-heading text-base font-semibold text-dark">Сообщения</p>
              {audience === 'staff' && (
                <label className="relative mt-3 block">
                  <Search size={18} className="pointer-events-none absolute left-3 top-1/2 -translate-y-1/2 text-warm-gray" aria-hidden />
                  <input
                    value={draftQuery}
                    maxLength={SEARCH_MAX}
                    onChange={(event) => {
                      setDraftQuery(event.target.value);
                      if (event.target.value.trim() !== '') setAutoOpenAllowed(false);
                    }}
                    placeholder="Поиск чатов и сообщений"
                    aria-label="Поиск по чатам и сообщениям"
                    className="w-full rounded-xl border border-sand bg-cream py-2.5 pl-10 pr-10 text-base text-dark outline-none placeholder:text-warm-gray focus:border-primary focus:ring-2 focus:ring-primary/20 md:text-sm"
                  />
                  {draftQuery !== '' && (
                    <button
                      type="button"
                      aria-label="Очистить поиск"
                      className="absolute right-1 top-1/2 flex h-10 w-10 -translate-y-1/2 cursor-pointer items-center justify-center rounded-full text-warm-gray hover:bg-sand"
                      onClick={() => {
                        setDraftQuery('');
                        setAppliedQuery('');
                        setAutoOpenAllowed(false);
                      }}
                    >
                      <X size={16} aria-hidden />
                    </button>
                  )}
                </label>
              )}
              {audience === 'staff' && (
                <div className="mt-3 flex rounded-full bg-sand p-1" role="tablist" aria-label="Вкладки чатов">
                  <TabButton active={tab === 'mine'} count={mine} onClick={() => changeTab('mine')}>
                    Мои
                  </TabButton>
                  <TabButton active={tab === 'all'} count={all} onClick={() => changeTab('all')}>
                    Общие
                  </TabButton>
                </div>
              )}
              {audience === 'staff' && tab === 'all' && user.role === 'manager' && !hasRight(user.role, user.rights, RIGHT.othersClients) && (
                <p className="mt-3 text-sm text-warm-gray">
                  В «Общих» вы видите новых клиентов, у которых ещё нет заявки. Чаты клиентов, закреплённых за другими менеджерами, вам закрыты: за доступом обратитесь к администратору или главному менеджеру.
                </p>
              )}
            </div>
            <div className="flex min-h-0 flex-1 flex-col overflow-y-auto" aria-label="Список чатов">
              {loading ? (
                <ThreadLoading />
              ) : error ? (
                <ThreadError message={error} onRetry={() => setListVersion((value) => value + 1)} />
              ) : audience === 'client' ? (
                <ChatRow
                  title={details?.header.managerName || details?.header.title || 'Турагентство'}
                  preview={details?.exists ? 'Открыть диалог' : 'Напишите нам'}
                  active={showDialog}
                  unread={details?.unreadCount ?? 0}
                  onClick={() => setPhoneOpen(true)}
                />
              ) : items.length === 0 ? (
                appliedQuery ? (
                  <ThreadEmpty
                    title="Ничего не найдено"
                    text="Проверьте написание или поищите по другому слову"
                  />
                ) : (
                  <ThreadEmpty title="Пока нет переписок" text="Когда клиент напишет, диалог появится здесь." />
                )
              ) : (
                items.map((item) => (
                  <ChatRow
                    key={item.id}
                    title={item.clientName || 'Клиент'}
                    preview={item.lastMessageText}
                    when={item.lastMessageAt ? dayLabel(item.lastMessageAt, new Date(), timeZone) : ''}
                    subtitle={tab === 'all' && item.managerName ? `Менеджер: ${item.managerName}` : undefined}
                    active={item.id === selectedId}
                    unread={item.unreadCount}
                    onClick={() => selectChat(item.id)}
                  />
                ))
              )}
              {nextCursor && (
                <div className="flex items-center justify-center gap-3 p-3">
                  <button
                    type="button"
                    className="cursor-pointer text-sm font-medium text-primary"
                    onClick={() => void showMore()}
                  >
                    Показать ещё
                  </button>
                  {moreError && (
                    <button type="button" className="cursor-pointer text-sm font-medium text-primary" onClick={() => void showMore()}>
                      Повторить
                    </button>
                  )}
                </div>
              )}
            </div>
          </div>
        )}
        {showDialog && (
          <div className="flex min-h-0 min-w-0 flex-1 flex-col" aria-label="Диалог">
            {audience === 'client' && details ? (
              <ConversationPane
                key={details.id ?? 'new'}
                details={details}
                viewer={viewer}
                filter={{ kind: 'all' }}
                jumpBookingId={bookingJump}
                onJumpSettled={consumeBookingJump}
                showBack={!wide}
                onBack={() => setPhoneOpen(false)}
                emptyTitle="Турагентство"
                emptyText="Напишите в турагентство — менеджер ответит в этом диалоге."
                send={(input) => sendMyMessage(input)}
                onConversationBorn={born}
              />
            ) : audience === 'staff' && selectedId ? (
              <StaffDialog
                key={selectedId}
                conversationId={selectedId}
                hint={selected}
                viewer={viewer}
                jumpBookingId={bookingJump}
                onJumpSettled={consumeBookingJump}
                seedSearch={dialogSeed}
                showBack={!wide}
                onBack={() => {
                  setParams((prev) => {
                    const next = new URLSearchParams(prev);
                    next.delete('chat');
                    next.delete('booking');
                    return next;
                  });
                  setPhoneOpen(false);
                }}
              />
            ) : (
              <ThreadEmpty title="Выберите диалог" text="Список слева, переписка откроется здесь." />
            )}
          </div>
        )}
      </div>
    </section>
  );
}

function StaffDialog({
  conversationId,
  hint,
  viewer,
  jumpBookingId,
  onJumpSettled,
  seedSearch,
  showBack,
  onBack,
}: {
  conversationId: string;
  hint: ConversationListItem | null;
  viewer: Viewer;
  jumpBookingId: string | null;
  onJumpSettled: () => void;
  seedSearch: string | null;
  showBack: boolean;
  onBack: () => void;
}) {
  const [details, setDetails] = useState<ConversationDetails | null>(null);
  const [error, setError] = useState(false);
  const [attempt, setAttempt] = useState(0);

  useEffect(() => {
    let cancelled = false;
    void getConversation(conversationId)
      .then((conversation) => {
        if (!cancelled) setDetails(conversation);
      })
      .catch(() => {
        if (!cancelled) setError(true);
      });
    return () => {
      cancelled = true;
    };
  }, [attempt, conversationId]);

  if (error) {
    return (
      <ThreadError
        message="Не удалось открыть диалог"
        onRetry={() => {
          setError(false);
          setDetails(null);
          setAttempt((value) => value + 1);
        }}
      />
    );
  }
  if (!details) return <ThreadLoading />;

  return (
    <ConversationPane
      key={details.id ?? conversationId}
      details={{
        ...details,
        clientName: details.clientName || hint?.clientName || '',
        header: {
          ...details.header,
          managerName: details.header.managerName || hint?.managerName || null,
        },
      }}
      viewer={viewer}
      filter={{ kind: 'all' }}
      jumpBookingId={jumpBookingId}
      onJumpSettled={onJumpSettled}
      seedSearch={seedSearch}
      showBack={showBack}
      onBack={onBack}
      emptyTitle="Пока нет сообщений"
      emptyText="Напишите клиенту — сообщение появится в его диалоге с агентством."
      send={(input) => sendConversationMessage(conversationId, input)}
    />
  );
}

function TabButton({
  active,
  count,
  onClick,
  children,
}: {
  active: boolean;
  count: number;
  onClick: () => void;
  children: string;
}) {
  return (
    <button
      type="button"
      role="tab"
      aria-selected={active}
      onClick={onClick}
      className={`flex flex-1 cursor-pointer items-center justify-center gap-1.5 rounded-full px-3 py-1.5 text-sm font-medium ${
        active ? 'bg-white text-dark shadow-sm' : 'text-dark/60'
      }`}
    >
      {children}
      {count > 0 && (
        <span className="inline-flex min-w-5 items-center justify-center rounded-full bg-terracotta px-1.5 text-[11px] font-semibold text-white">
          {countLabel(count)}
        </span>
      )}
    </button>
  );
}

function ChatRow({
  title,
  preview,
  when,
  subtitle,
  active,
  unread,
  onClick,
}: {
  title: string;
  preview: string;
  when?: string;
  subtitle?: string;
  active: boolean;
  unread: number;
  onClick: () => void;
}) {
  return (
    <button
      type="button"
      onClick={onClick}
      aria-current={active ? 'true' : undefined}
      className={`flex w-full cursor-pointer flex-col gap-0.5 border-b border-sand px-4 py-3 text-left ${
        active ? 'bg-primary/5' : 'hover:bg-cream'
      }`}
    >
      <span className="flex items-center gap-2">
        <span className="min-w-0 flex-1 truncate text-sm font-semibold text-dark">{title}</span>
        {when && <span className="shrink-0 text-[11px] text-warm-gray">{when}</span>}
        {unread > 0 && (
          <span className="inline-flex min-w-5 items-center justify-center rounded-full bg-terracotta px-1.5 text-[11px] font-semibold text-white">
            <span className="sr-only">Непрочитанных: </span>
            {countLabel(unread)}
          </span>
        )}
      </span>
      {subtitle && <span className="truncate text-xs text-primary">{subtitle}</span>}
      <span className="truncate text-xs text-warm-gray">{preview}</span>
    </button>
  );
}
