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
});
