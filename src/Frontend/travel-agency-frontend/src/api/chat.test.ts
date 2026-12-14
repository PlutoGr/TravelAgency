import { describe, expect, it } from 'vitest';
import {
  calendarDay,
  dayLabel,
  firstUnreadId,
  mapDtoToMessage,
  presenceLine,
  splitLinks,
  upsertMessage,
  withReadState,
  type ThreadMessage,
} from './chatModel';

const NOW = new Date('2026-04-03T15:00:00Z');
const ZONE = 'UTC';

function message(patch: Partial<ThreadMessage> & Pick<ThreadMessage, 'id' | 'text'>): ThreadMessage {
  return {
    conversationId: 'conv-1',
    seq: 1,
    clientMessageId: null,
    bookingId: null,
    senderId: 'client-1',
    senderName: 'Тест',
    senderRole: 'client',
    kind: 'Human',
    createdAt: '2026-04-02T10:00:00Z',
    delivery: 'sent',
    ...patch,
  };
}

describe('mapDtoToMessage', () => {
  it('сохраняет admin и system отдельно от client и не копирует чужие поля', () => {
    const base = {
      id: 'm1',
      bookingId: 'b1',
      senderId: 'u1',
      senderName: 'Имя',
      text: 'текст',
      createdAt: '2026-01-01T00:00:00Z',
    };

    expect(mapDtoToMessage({ ...base, senderRole: 'Manager' }).senderRole).toBe('manager');
    expect(mapDtoToMessage({ ...base, senderRole: 'Admin' }).senderRole).toBe('admin');
    expect(mapDtoToMessage({ ...base, senderRole: 'admin' }).senderRole).toBe('admin');
    expect(mapDtoToMessage({ ...base, senderRole: 'SYSTEM' }).senderRole).toBe('system');
    expect(mapDtoToMessage({ ...base, senderRole: 'Client' }).senderRole).toBe('client');
    expect(mapDtoToMessage({ ...base, notes: ['тайна'] } as never)).not.toHaveProperty('notes');
  });
});

describe('сведение сообщений', () => {
  it('два одинаковых текста с разными clientMessageId остаются двумя, эхо с тем же id не плодит третье', () => {
    const first = message({ id: 'local:a', text: 'Привет', clientMessageId: 'a', seq: 0, delivery: 'sending' });
    const second = message({ id: 'local:b', text: 'Привет', clientMessageId: 'b', seq: 0, delivery: 'sending' });
    const listed = upsertMessage(upsertMessage([], first), second);
    expect(listed).toHaveLength(2);

    const echo = message({ id: 'srv-a', text: 'Привет', clientMessageId: 'a', seq: 4, delivery: 'sent' });
    const merged = upsertMessage(listed, echo);
    expect(merged).toHaveLength(2);
    expect(merged.find((item) => item.clientMessageId === 'a')?.id).toBe('srv-a');

    expect(upsertMessage(merged, echo)).toHaveLength(2);
  });
});

describe('прочтение и присутствие', () => {
  it('курсор собеседника переводит своё сообщение в прочитано, неизвестное присутствие не рисует строку', () => {
    const own = message({ id: 'm1', text: 'да', seq: 3, senderId: 'client-1' });
    const read = withReadState([own], 'client-1', true, 3, 0);
    expect(read[0]?.delivery).toBe('read');

    const fresh = firstUnreadId(
      [own, message({ id: 'm2', text: 'ответ', seq: 4, senderId: 'manager-1', senderRole: 'manager' })],
      true,
      'client-1',
      3,
    );
    expect(fresh).toBe('m2');

    expect(presenceLine({ known: false, online: false, lastSeenAt: null }, NOW, ZONE)).toBeNull();
    expect(presenceLine({ known: true, online: true, lastSeenAt: null }, NOW, ZONE)).toBe('в сети');
    expect(
      presenceLine({ known: true, online: false, lastSeenAt: '2026-04-03T09:30:00Z' }, NOW, ZONE),
    ).toBe('был в сети сегодня в 09:30');
    expect(
      presenceLine({ known: true, online: false, lastSeenAt: '2026-04-02T09:30:00Z' }, NOW, ZONE),
    ).toBe('был в сети вчера в 09:30');
  });
});

describe('дни и ссылки', () => {
  it('делит дни в заданной зоне и отделяет ссылку от хвоста', () => {
    expect(calendarDay('2026-04-03T23:30:00Z', 'UTC')).toBe('2026-04-03');
    expect(calendarDay('2026-04-03T23:30:00Z', 'Europe/Moscow')).toBe('2026-04-04');
    expect(dayLabel('2026-04-03T10:00:00Z', NOW, ZONE)).toBe('Сегодня');
    expect(dayLabel('2026-04-02T10:00:00Z', NOW, ZONE)).toBe('Вчера');
    expect(dayLabel('2026-03-01T10:00:00Z', NOW, ZONE)).toContain('2026');

    const parts = splitLinks('Смотрите https://example.com/tour.');
    expect(parts.map((part) => part.value)).toEqual(['Смотрите ', 'https://example.com/tour', '.']);
  });
});
