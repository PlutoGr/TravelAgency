import { afterEach, describe, expect, it, vi } from 'vitest';
import {
  disconnectChat,
  ensureChatConnected,
  installChatHub,
  joinConversation,
  notifyTyping,
  resetChatHubForTests,
  subscribeChat,
} from './chat';
import type { ThreadMessage } from './chatModel';

type Handler = (...args: unknown[]) => void;

function fakeHub() {
  const handlers = new Map<string, Handler>();
  let reconnected: (() => void) | null = null;
  let state = 'Disconnected';
  const start = vi.fn(async () => {
    state = 'Connected';
  });
  const invoke = vi.fn(async (..._args: unknown[]) => undefined);
  const stop = vi.fn(async () => {
    state = 'Disconnected';
  });
  installChatHub(() => ({
    start,
    stop,
    invoke,
    on: (event, handler) => {
      handlers.set(event, handler as Handler);
    },
    onreconnected: (handler) => {
      reconnected = handler;
    },
    get state() {
      return state;
    },
  }));
  return {
    start,
    stop,
    invoke,
    reconnect: () => reconnected?.(),
    emit: (event: string, ...args: unknown[]) => handlers.get(event)?.(...args),
  };
}

describe('соединение чата', () => {
  afterEach(() => {
    vi.useRealTimers();
    resetChatHubForTests();
  });

  it('открывает одно соединение и шлёт Typing не чаще раза в 3 секунды', async () => {
    vi.useFakeTimers();
    vi.setSystemTime(new Date('2026-04-03T12:00:00Z'));
    const hub = fakeHub();

    await ensureChatConnected();
    await ensureChatConnected();
    expect(hub.start).toHaveBeenCalledTimes(1);

    await expect(notifyTyping('conv-1')).resolves.toBe(true);
    await expect(notifyTyping('conv-1')).resolves.toBe(false);
    expect(hub.invoke).toHaveBeenCalledTimes(1);
    expect(hub.invoke).toHaveBeenCalledWith('Typing', 'conv-1');

    vi.advanceTimersByTime(3000);
    await expect(notifyTyping('conv-1')).resolves.toBe(true);
    expect(hub.invoke).toHaveBeenCalledTimes(2);
  });

  it('после обрыва снова входит в открытый диалог', async () => {
    const hub = fakeHub();
    const seen: string[] = [];
    subscribeChat({ onReconnected: () => seen.push('again') });
    await joinConversation('conv-9');
    hub.reconnect();

    expect(hub.invoke.mock.calls.filter((call) => call[0] === 'JoinConversation')).toEqual([
      ['JoinConversation', 'conv-9'],
      ['JoinConversation', 'conv-9'],
    ]);
    expect(seen).toEqual(['again']);
  });

  it('после выхода останавливает сокет, следующее соединение новое', async () => {
    const first = fakeHub();
    await ensureChatConnected();
    await ensureChatConnected();
    expect(first.start).toHaveBeenCalledTimes(1);

    await disconnectChat();
    expect(first.stop).toHaveBeenCalledTimes(1);

    const second = fakeHub();
    await ensureChatConnected();
    expect(second.start).toHaveBeenCalledTimes(1);
    expect(first.start).toHaveBeenCalledTimes(1);
  });

  it('незавершённый вход после выхода не вызывает метод следующего соединения', async () => {
    let release: () => void = () => {};
    const gate = new Promise<void>((resolve) => {
      release = resolve;
    });
    const first = fakeHub();
    first.start.mockImplementation(() => gate);

    const pending = joinConversation('conv-1');
    await vi.waitFor(() => expect(first.start).toHaveBeenCalled());
    await disconnectChat();
    release();
    await pending;

    expect(first.invoke).not.toHaveBeenCalled();

    const second = fakeHub();
    await ensureChatConnected();
    expect(second.start).toHaveBeenCalledTimes(1);
    expect(first.invoke).not.toHaveBeenCalled();
    expect(second.invoke).not.toHaveBeenCalled();
  });

  it('запоздалый вход не снимает членство нового соединения', async () => {
    let release: () => void = () => {};
    const gate = new Promise<void>((resolve) => {
      release = resolve;
    });
    const first = fakeHub();
    first.start.mockImplementation(() => gate);

    const pending = joinConversation('conv-1');
    await vi.waitFor(() => expect(first.start).toHaveBeenCalled());
    await disconnectChat();

    const second = fakeHub();
    await joinConversation('conv-1');
    expect(second.invoke).toHaveBeenCalledWith('JoinConversation', 'conv-1');

    release();
    await pending;
    second.reconnect();

    expect(first.invoke).not.toHaveBeenCalled();
    expect(second.invoke.mock.calls.filter((call) => call[0] === 'JoinConversation')).toEqual([
      ['JoinConversation', 'conv-1'],
      ['JoinConversation', 'conv-1'],
    ]);
  });

  it('ошибка старого входа не снимает членство нового соединения', async () => {
    const first = fakeHub();
    let rejectInvoke: (error: Error) => void = () => {};
    const invokeGate = new Promise<never>((_resolve, reject) => {
      rejectInvoke = reject;
    });
    first.invoke.mockImplementation(() => invokeGate);

    const pending = joinConversation('conv-1');
    await vi.waitFor(() => expect(first.invoke).toHaveBeenCalledWith('JoinConversation', 'conv-1'));
    const stopping = disconnectChat();

    const second = fakeHub();
    await joinConversation('conv-1');
    rejectInvoke(new Error('stopped'));
    await pending;
    await stopping;
    second.reconnect();

    expect(second.invoke.mock.calls.filter((call) => call[0] === 'JoinConversation')).toEqual([
      ['JoinConversation', 'conv-1'],
      ['JoinConversation', 'conv-1'],
    ]);
  });

  it('живое сообщение переносит вложения и не падает на неизвестном виде', async () => {
    const hub = fakeHub();
    const seen: ThreadMessage[] = [];
    subscribeChat({
      onMessage: (_id, message) => {
        seen.push(message);
      },
    });
    await ensureChatConnected();
    hub.emit('MessageCreated', 'conv-1', {
      id: 'm1',
      conversationId: 'conv-1',
      seq: 2,
      text: 'смотрите',
      senderRole: 'client',
      attachments: [
        {
          mediaId: 'file-1',
          fileName: 'Фото.jpg',
          sizeBytes: 10,
          contentType: 'image/jpeg',
          kind: 'image',
          scanStatus: 'pending',
        },
        {
          mediaId: 'file-2',
          fileName: '<b>a.exe</b>',
          sizeBytes: 4,
          contentType: 'application/octet-stream',
          kind: 'script',
          scanStatus: null,
        },
      ],
    });

    expect(seen).toHaveLength(1);
    expect(seen[0]?.attachments[0]).toMatchObject({ mediaId: 'file-1', kind: 'image', scanStatus: 'pending' });
    expect(seen[0]?.attachments[1]).toMatchObject({
      fileName: '<b>a.exe</b>',
      kind: 'file',
      scanStatus: 'unavailable',
    });
  });

  it('ошибка входа в том же поколении снимает членство', async () => {
    const hub = fakeHub();
    hub.invoke.mockRejectedValueOnce(new Error('fail'));
    await expect(joinConversation('conv-1')).rejects.toThrow('fail');
    await joinConversation('conv-1');
    expect(hub.invoke).toHaveBeenCalledTimes(2);
  });
});
