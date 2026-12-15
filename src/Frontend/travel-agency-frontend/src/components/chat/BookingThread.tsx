import { useEffect, useState } from 'react';
import { useLocation } from 'react-router-dom';
import {
  getClientConversation,
  getMyConversation,
  sendConversationMessage,
  sendMyMessage,
  sendToClient,
} from '@/api/chat';
import type { ConversationDetails, ThreadMessage } from '@/api/chatModel';
import { ThreadError, ThreadLoading } from '@/components/thread/ThreadState';
import ConversationPane, { type Viewer } from './ConversationPane';
import { adoptComposerDraft, draftKey } from '@/store/composerDraft';

type BookingThreadProps = {
  bookingId: string;
  clientId: string;
  viewer: Viewer;
};

export default function BookingThread({ bookingId, clientId, viewer }: BookingThreadProps) {
  const { pathname } = useLocation();
  const clientView = viewer.role === 'client';
  const [details, setDetails] = useState<ConversationDetails | null>(null);
  const [error, setError] = useState(false);
  const [attempt, setAttempt] = useState(0);

  useEffect(() => {
    let cancelled = false;
    setError(false);
    const pending = clientView ? getMyConversation() : getClientConversation(clientId);
    pending
      .then((conversation) => {
        if (!cancelled) setDetails(conversation);
      })
      .catch(() => {
        if (!cancelled) setError(true);
      });
    return () => {
      cancelled = true;
    };
  }, [attempt, clientId, clientView]);

  useEffect(() => {
    if (!details?.id) return;
    adoptComposerDraft(draftKey(null, details.clientId), details.id);
  }, [details?.clientId, details?.id]);

  if (error) {
    return (
      <div className="flex h-full min-h-0 flex-1 flex-col">
        <ThreadError message="Не удалось открыть переписку" onRetry={() => setAttempt((value) => value + 1)} />
      </div>
    );
  }
  if (!details) {
    return (
      <div className="flex h-full min-h-0 flex-1 flex-col">
        <ThreadLoading />
      </div>
    );
  }

  const bookingQuery = `booking=${encodeURIComponent(bookingId)}`;
  const fullDialogHref = clientView
    ? `/dashboard/messages?${bookingQuery}`
    : pathname.startsWith('/admin')
      ? `/admin/messages?chat=${details.id ?? ''}&${bookingQuery}`
      : `/manager/messages?chat=${details.id ?? ''}&${bookingQuery}`;

  function born(message: ThreadMessage) {
    if (details) adoptComposerDraft(draftKey(details.id, details.clientId), message.conversationId);
    setDetails((prev) => (prev ? { ...prev, id: message.conversationId, exists: true } : prev));
  }

  return (
    <ConversationPane
      details={details}
      viewer={viewer}
      filter={{ kind: 'booking', bookingId }}
      lockBookingId={bookingId}
      fullDialogHref={details.id || clientView ? fullDialogHref : undefined}
      emptyTitle="По этой заявке пока пусто"
      emptyText="Сообщение попадёт в общий диалог и будет отмечено этой заявкой."
      onConversationBorn={born}
      send={(input) => {
        const body = { ...input, bookingId };
        if (clientView) return sendMyMessage(body);
        if (details.id) return sendConversationMessage(details.id, body);
        return sendToClient(clientId, body);
      }}
    />
  );
}
