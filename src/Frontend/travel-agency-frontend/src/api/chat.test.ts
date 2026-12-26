import { AxiosError } from 'axios';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { apiClient } from './client';
import { ChatUploadError, deleteChatAttachment, getMediaFileStatuses, uploadChatAttachment } from './chatAttachment';
import {
  calendarDay,
  dayLabel,
  firstUnreadId,
  mapDtoToMessage,
  presenceLine,
  splitLinks,
  upsertMessage,
  withReadState,
  withScanStatuses,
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
    attachments: [],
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

  it('переносит вложения и не падает на неизвестных значениях', () => {
    const message = mapDtoToMessage({
      id: 'm1',
      text: 'смотрите',
      attachments: [
        {
          mediaId: 'file-1',
          fileName: 'Фото.jpg',
          sizeBytes: 12,
          contentType: 'image/jpeg',
          kind: 'image',
          scanStatus: 'clean',
        },
        { mediaId: 'file-2', fileName: 'a.exe', sizeBytes: 'много', contentType: 'application/octet-stream', kind: 'weird', scanStatus: '' },
        { fileName: 'без id' },
        null,
      ],
    });
    expect(message.attachments).toEqual([
      {
        mediaId: 'file-1',
        fileName: 'Фото.jpg',
        sizeBytes: 12,
        contentType: 'image/jpeg',
        kind: 'image',
        scanStatus: 'clean',
      },
      {
        mediaId: 'file-2',
        fileName: 'a.exe',
        sizeBytes: 0,
        contentType: 'application/octet-stream',
        kind: 'file',
        scanStatus: 'unknown',
      },
    ]);

    expect(mapDtoToMessage({ id: 'm2', text: '', attachments: 'нет' }).attachments).toEqual([]);
    const same = [message];
    expect(withScanStatuses(same, [{ id: 'file-1', scanStatus: 'clean' }])).toBe(same);
    const blocked = withScanStatuses(same, [{ id: 'file-1', scanStatus: 'blocked' }]);
    expect(blocked[0]?.attachments[0]).toMatchObject({ scanStatus: 'blocked', fileName: '' });
    expect(blocked[0]?.attachments[1]?.scanStatus).toBe('unknown');
    expect(withScanStatuses(same, [{ id: 'file-1', scanStatus: 'pending' }])).toBe(same);
    expect(withScanStatuses(same, [{ id: 'file-1', scanStatus: 'unknown' }])).toBe(same);
    const gone = withScanStatuses(
      [{ ...message, attachments: [{ ...message.attachments[0]!, scanStatus: 'unavailable' }] }],
      [{ id: 'file-1', scanStatus: 'pending' }],
    );
    expect(gone[0]?.attachments[0]?.scanStatus).toBe('unavailable');
    const blockedBack = withScanStatuses(blocked, [{ id: 'file-1', scanStatus: 'unknown' }]);
    expect(blockedBack[0]?.attachments[0]?.scanStatus).toBe('blocked');
  });

  it('явный unavailable остаётся недоступным, пустой статус не становится проверкой и не путается с удалением', () => {
    expect(mapDtoToMessage({
      id: 'gone',
      text: '',
      attachments: [{ mediaId: 'file-gone', fileName: 'Старое.jpg', sizeBytes: 8, contentType: 'image/jpeg', kind: 'image', scanStatus: 'unavailable' }],
    }).attachments[0]?.scanStatus).toBe('unavailable');
    expect(mapDtoToMessage({
      id: 'empty',
      text: '',
      attachments: [{ mediaId: 'file-empty', fileName: 'Пусто.jpg', sizeBytes: 8, contentType: 'image/jpeg', kind: 'image', scanStatus: '' }],
    }).attachments[0]?.scanStatus).toBe('unknown');
    expect(mapDtoToMessage({
      id: 'odd',
      text: '',
      attachments: [{ mediaId: 'file-odd', fileName: 'Странный.jpg', sizeBytes: 8, contentType: 'image/jpeg', kind: 'image', scanStatus: 'нет такого' }],
    }).attachments[0]?.scanStatus).toBe('unknown');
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
    expect(dayLabel('2026-03-01T10:00:00Z', NOW, ZONE)).toBe('1 марта');
    expect(dayLabel('2025-12-25T10:00:00Z', NOW, ZONE)).toMatch(/^25 декабря 2025/);

    const parts = splitLinks('Смотрите https://example.com/tour.');
    expect(parts.map((part) => part.value)).toEqual(['Смотрите ', 'https://example.com/tour', '.']);
  });
});

describe('загрузка вложения чата', () => {
  afterEach(() => {
    vi.restoreAllMocks();
  });

  it('шлёт файл с purpose, без clientId у клиента, и сообщает прогресс', async () => {
    const postForm = vi.spyOn(apiClient, 'postForm').mockImplementation(async (_url, _body, config) => {
      const progress = config?.onUploadProgress as ((event: { loaded: number; total: number }) => void) | undefined;
      progress?.({ loaded: 2, total: 4 });
      return {
        data: { id: 'file-1', fileName: 'a.txt', contentType: 'text/plain', sizeBytes: 4 },
        status: 201,
        statusText: 'Created',
        headers: {},
        config: {},
      };
    });
    const ratios: number[] = [];
    const signal = new AbortController().signal;
    const uploaded = await uploadChatAttachment(new File(['abcd'], 'a.txt', { type: 'text/plain' }), {
      signal,
      onProgress: (ratio) => ratios.push(ratio),
    });
    expect(uploaded).toMatchObject({ id: 'file-1', fileName: 'a.txt' });
    expect(ratios).toEqual([0.5]);
    expect(postForm.mock.calls[0]?.[0]).toBe('/media/upload');
    expect(postForm.mock.calls[0]?.[2]).toMatchObject({
      params: { purpose: 'chat-attachment' },
      signal,
    });
    expect(postForm.mock.calls[0]?.[1]).toBeInstanceOf(FormData);
  });

  it('менеджер указывает clientId', async () => {
    const postForm = vi.spyOn(apiClient, 'postForm').mockResolvedValue({
      data: { id: 'file-2', fileName: 'b.txt', contentType: 'text/plain', sizeBytes: 1 },
      status: 201,
      statusText: 'Created',
      headers: {},
      config: {},
    });
    await uploadChatAttachment(new File(['b'], 'b.txt'), { clientId: 'client-9' });
    expect(postForm.mock.calls[0]?.[2]).toMatchObject({
      params: { purpose: 'chat-attachment', clientId: 'client-9' },
    });
  });

  it('для режима «как файл» передаёт asFile', async () => {
    const postForm = vi.spyOn(apiClient, 'postForm').mockResolvedValue({
      data: { id: 'file-3', fileName: 'исходник.jpg', contentType: 'image/jpeg', sizeBytes: 8 },
      status: 201,
      statusText: 'Created',
      headers: {},
      config: {},
    });
    await uploadChatAttachment(new File(['jpeg-src'], 'исходник.jpg', { type: 'image/jpeg' }), { asFile: true });
    expect(postForm.mock.calls[0]?.[2]).toMatchObject({
      params: { purpose: 'chat-attachment', asFile: 'true' },
    });
  });

  it('429 и 503 отвечают текстом и не повторяют запрос сами', async () => {
    const limit = new AxiosError('limit');
    limit.response = { status: 429, data: {}, statusText: '', headers: {}, config: {} as never };
    const postForm = vi.spyOn(apiClient, 'postForm').mockRejectedValueOnce(limit);
    await expect(uploadChatAttachment(new File(['a'], 'a.txt'))).rejects.toMatchObject({
      message: 'Слишком много файлов за час. Попробуйте позже.',
      retry: true,
    });
    expect(postForm).toHaveBeenCalledTimes(1);

    const down = new AxiosError('down');
    down.response = { status: 503, data: {}, statusText: '', headers: {}, config: {} as never };
    postForm.mockRejectedValueOnce(down);
    const error = await uploadChatAttachment(new File(['a'], 'a.txt')).catch((caught: unknown) => caught);
    expect(error).toBeInstanceOf(ChatUploadError);
    expect(error).toMatchObject({
      message: 'Сервис файлов недоступен. Попробуйте ещё раз.',
      retry: true,
    });
    expect(postForm).toHaveBeenCalledTimes(2);
  });

  it('отмена не выглядит как ошибка сервиса, удаление молчит при сбое', async () => {
    const canceled = new AxiosError('canceled', 'ERR_CANCELED');
    vi.spyOn(apiClient, 'postForm').mockRejectedValue(canceled);
    await expect(uploadChatAttachment(new File(['a'], 'a.txt'))).rejects.toMatchObject({ canceled: true, retry: false });

    vi.spyOn(apiClient, 'delete').mockRejectedValue(new Error('нет'));
    await expect(deleteChatAttachment('file-1')).resolves.toBeUndefined();
  });

  it('статусы запрашивает пачками не больше 100 и неизвестное значение не читает как проверку', async () => {
    const get = vi.spyOn(apiClient, 'get').mockImplementation(async (_url, config) => {
      const ids = String((config?.params as { ids?: string } | undefined)?.ids ?? '').split(',').filter(Boolean);
      return {
        data: {
          files: ids.map((id) => ({ id, scanStatus: id === 'id-0' ? 'нет такого' : 'clean' })),
        },
        status: 200,
        statusText: 'OK',
        headers: {},
        config: {},
      };
    });
    const ids = Array.from({ length: 101 }, (_, index) => `id-${index}`);
    const result = await getMediaFileStatuses([...ids, 'id-1']);
    expect(get).toHaveBeenCalledTimes(2);
    const first = String((get.mock.calls[0]?.[1] as { params: { ids: string } }).params.ids).split(',');
    const second = String((get.mock.calls[1]?.[1] as { params: { ids: string } }).params.ids).split(',');
    expect(first).toHaveLength(100);
    expect(second).toEqual(['id-100']);
    expect(get.mock.calls[0]?.[0]).toBe('/media/files/status');
    expect(result.find((item) => item.id === 'id-0')?.scanStatus).toBe('unknown');
    expect(result.find((item) => item.id === 'id-1')?.scanStatus).toBe('clean');
    expect(result.filter((item) => item.id === 'id-1')).toHaveLength(1);
  });

  it('пропущенный в ответе статуса идентификатор считается недоступным', async () => {
    vi.spyOn(apiClient, 'get').mockResolvedValue({
      data: { files: [{ id: 'kept', scanStatus: 'clean' }] },
      status: 200,
      statusText: 'OK',
      headers: {},
      config: {},
    });
    const result = await getMediaFileStatuses(['kept', 'gone']);
    expect(result).toEqual([
      { id: 'kept', scanStatus: 'clean' },
      { id: 'gone', scanStatus: 'unavailable' },
    ]);
  });
});
