import { useState } from 'react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen } from '@testing-library/react';
import MessageFeed, { type FeedMessage, type MessageFeedHandle, type ThreadFileView } from './MessageFeed';

const originals = ['scrollTop', 'scrollHeight', 'clientHeight', 'offsetTop'].map((key) => [
  key,
  Object.getOwnPropertyDescriptor(HTMLElement.prototype, key),
]) as [string, PropertyDescriptor | undefined][];

function installScroll() {
  const tops = new WeakMap<HTMLElement, number>();
  let height = 500;
  Object.defineProperty(HTMLElement.prototype, 'scrollTop', {
    configurable: true,
    get() {
      return tops.get(this) ?? 0;
    },
    set(value: number) {
      tops.set(this, value);
    },
  });
  Object.defineProperty(HTMLElement.prototype, 'scrollHeight', {
    configurable: true,
    get() {
      return height;
    },
  });
  Object.defineProperty(HTMLElement.prototype, 'clientHeight', {
    configurable: true,
    get() {
      return 100;
    },
  });
  Object.defineProperty(HTMLElement.prototype, 'offsetTop', {
    configurable: true,
    get() {
      return this.hasAttribute('data-new-boundary') ? 240 : 0;
    },
  });
  return {
    setHeight(value: number) {
      height = value;
    },
  };
}

function message(id: string, own = false): FeedMessage {
  return {
    id,
    authorId: own ? 'me' : 'them',
    authorName: own ? 'Я' : 'Собеседник',
    text: id,
    createdAt: '2026-04-03T10:00:00Z',
    own,
  };
}

function feed(messages: FeedMessage[], extra: Partial<Parameters<typeof MessageFeed>[0]> = {}) {
  return (
    <MessageFeed
      messages={messages}
      timeZone="UTC"
      now={new Date('2026-04-03T15:00:00Z')}
      {...extra}
    />
  );
}

describe('лента сообщений', () => {
  afterEach(() => {
    for (const [key, descriptor] of originals) {
      if (descriptor) Object.defineProperty(HTMLElement.prototype, key, descriptor);
      else delete HTMLElement.prototype[key as keyof HTMLElement];
    }
  });

  it('при открытии встаёт на границу новых сообщений', () => {
    installScroll();
    render(feed([message('старое'), message('новое')], { newFromId: 'новое' }));
    expect(screen.getByTestId('chat-message-list').scrollTop).toBe(240);
  });

  it('карточка без границы новых сообщений открывается на последнем', () => {
    installScroll();
    render(feed([{ ...message('карточка'), content: <p>Заявка</p> }]));
    expect(screen.getByTestId('chat-message-list').scrollTop).toBe(500);
    expect(screen.getByText('Заявка')).toBeInTheDocument();
    expect(screen.queryByText('Собеседник')).not.toBeInTheDocument();
  });

  it('без границы новых сообщений открывается на последнем', () => {
    installScroll();
    render(feed([message('одно'), message('два')]));
    expect(screen.getByTestId('chat-message-list').scrollTop).toBe(500);
    expect(screen.getByText('Сегодня')).toBeInTheDocument();
    expect(screen.getAllByText('10:00').length).toBeGreaterThan(0);
  });

  it('чужое сообщение прокручивает вниз только у нижнего края', () => {
    installScroll();
    const view = render(feed([message('одно')]));
    const list = screen.getByTestId('chat-message-list');
    list.scrollTop = 20;
    fireEvent.scroll(list);
    view.rerender(feed([message('одно'), message('чужое')]));
    expect(list.scrollTop).toBe(20);

    list.scrollTop = 500;
    fireEvent.scroll(list);
    view.rerender(feed([message('одно'), message('чужое'), message('ещё')]));
    expect(list.scrollTop).toBe(500);
  });

  it('своё сообщение прокручивает вниз всегда', () => {
    installScroll();
    const view = render(feed([message('одно')]));
    const list = screen.getByTestId('chat-message-list');
    list.scrollTop = 20;
    fireEvent.scroll(list);
    view.rerender(feed([message('одно'), message('моё', true)]));
    expect(list.scrollTop).toBe(500);
  });

  it('вставка перед неотправленным не сбрасывает прокрутку', () => {
    installScroll();
    const view = render(feed([message('одно'), message('черновик', true)], { newFromId: 'одно' }));
    const list = screen.getByTestId('chat-message-list');
    list.scrollTop = 20;
    fireEvent.scroll(list);
    view.rerender(feed([message('одно'), message('чужое'), message('черновик', true)], { newFromId: 'одно' }));
    expect(list.scrollTop).toBe(20);

    list.scrollTop = 500;
    fireEvent.scroll(list);
    view.rerender(
      feed([message('одно'), message('чужое'), message('ещё'), message('черновик', true)], { newFromId: 'одно' }),
    );
    expect(list.scrollTop).toBe(500);
  });

  it('подтверждение своего сообщения не утаскивает ленту вниз', () => {
    installScroll();
    const pending = message('local:черновик', true);
    const view = render(feed([message('одно'), pending], { newFromId: 'одно' }));
    const list = screen.getByTestId('chat-message-list');
    list.scrollTop = 20;
    fireEvent.scroll(list);
    view.rerender(
      feed([message('одно'), message('чужое'), message('сервер', true)], { newFromId: 'одно' }),
    );
    expect(list.scrollTop).toBe(20);
  });

  it('«Раньше» сохраняет место по разнице высоты', () => {
    const metrics = installScroll();
    function Harness() {
      const [messages, setMessages] = useState([message('позднее')]);
      return feed(messages, {
        hasMoreBefore: true,
        onLoadOlder: () => {
          metrics.setHeight(800);
          setMessages([message('раннее'), message('позднее')]);
        },
      });
    }
    render(<Harness />);
    const list = screen.getByTestId('chat-message-list');
    list.scrollTop = 40;
    fireEvent.scroll(list);
    fireEvent.click(screen.getByRole('button', { name: 'Раньше' }));
    expect(list.scrollTop).toBe(340);
    expect(screen.getByText('раннее')).toBeInTheDocument();
  });

  it('показывает картинку, файл, блокировку и возврат к строке, не сдвигая прокрутку', () => {
    installScroll();
    const image: ThreadFileView = {
      id: 'pic',
      name: 'Отель.jpg',
      sizeBytes: 2048,
      contentType: 'image/jpeg',
      kind: 'image',
      scanStatus: 'clean',
    };
    const svg: ThreadFileView = {
      id: 'svg',
      name: '<img src=x onerror=alert(1)>.svg',
      sizeBytes: 40,
      contentType: 'image/svg+xml',
      kind: 'image',
      scanStatus: 'clean',
    };
    const blocked: ThreadFileView = {
      id: 'bad',
      name: '',
      sizeBytes: 10,
      contentType: 'application/octet-stream',
      scanStatus: 'blocked',
      kind: 'file',
    };
    const pending: ThreadFileView = {
      id: 'wait',
      name: 'Договор.pdf',
      sizeBytes: 1536,
      contentType: 'application/pdf',
      kind: 'file',
      scanStatus: 'pending',
    };
    const withFiles = (status: ThreadFileView['scanStatus']): FeedMessage => ({
      ...message('одно'),
      text: 'смотрите',
      files: [{ ...pending, scanStatus: status }],
    });
    const view = render(feed([{ ...message('одно'), text: '', files: [image, svg, blocked, pending] }]));
    const list = screen.getByTestId('chat-message-list');
    expect(screen.getByRole('button', { name: 'Открыть фото Отель.jpg' })).toBeInTheDocument();
    const asFile = render(
      feed([
        {
          ...message('как-файл'),
          text: '',
          files: [{ ...image, id: 'raw', name: 'Исходник.jpg', kind: 'file' }],
        },
      ]),
    );
    expect(screen.queryByRole('button', { name: 'Открыть фото Исходник.jpg' })).not.toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Скачать Исходник.jpg' })).toHaveAttribute('href', '/api/v1/media/raw');
    asFile.unmount();
    const preview = document.querySelector('img');
    expect(preview).toHaveAttribute('src', '/api/v1/media/pic/preview');
    expect(preview).toHaveAttribute(
      'srcset',
      '/api/v1/media/pic/preview 200w, /api/v1/media/pic/preview?size=feed-lg 800w',
    );
    expect(preview).toHaveAttribute('sizes', '320px');
    fireEvent.error(preview!);
    expect(screen.queryByRole('button', { name: 'Открыть фото Отель.jpg' })).not.toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Скачать Отель.jpg' })).toHaveAttribute('href', '/api/v1/media/pic');

    const copy: ThreadFileView = { ...image, id: 'same', name: 'Повтор.jpg' };
    const copies = render(
      feed([
        { ...message('копия-1'), text: '', files: [copy] },
        { ...message('копия-2'), text: '', files: [copy] },
      ]),
    );
    const firstPreview = copies.container.querySelector('img');
    fireEvent.error(firstPreview!);
    expect(screen.getAllByRole('button', { name: 'Открыть фото Повтор.jpg' })).toHaveLength(1);
    fireEvent.click(screen.getByRole('button', { name: 'Открыть фото Повтор.jpg' }));
    expect(screen.getByText('1 из 1')).toBeInTheDocument();
    copies.unmount();
    expect(screen.getByText('<img src=x onerror=alert(1)>.svg')).toBeInTheDocument();
    expect(document.querySelector('img[src="x"]')).toBeNull();
    expect(document.querySelector('iframe')).toBeNull();
    expect(screen.getByText('Файл')).toBeInTheDocument();
    expect(screen.getByText(/Заблокирован/)).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: /bad|Файл/ })).not.toBeInTheDocument();
    expect(screen.getByText(/Проверяется/)).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Скачать Договор.pdf' })).not.toBeInTheDocument();
    expect(screen.getByText('Договор.pdf').className).toContain('truncate');

    list.scrollTop = 20;
    fireEvent.scroll(list);
    view.rerender(feed([withFiles('clean')]));
    expect(list.scrollTop).toBe(20);

    const albumImage = (id: string, name: string, scanStatus: ThreadFileView['scanStatus'] = 'clean'): ThreadFileView => ({
      id,
      name,
      sizeBytes: 2048,
      contentType: 'image/jpeg',
      kind: 'image',
      scanStatus,
    });
    view.rerender(
      feed([
        {
          ...message('альбом'),
          text: 'подпись альбома',
          files: [
            albumImage('a1', 'Раз.jpg'),
            albumImage('a2', 'Два.jpg', 'pending'),
            albumImage('a3', 'Три.jpg', 'blocked'),
            { ...svg, id: 'svg-2' },
          ],
        },
      ]),
    );
    const album = screen.getByRole('group', { name: 'Альбом, фото: 3' });
    expect(album.querySelectorAll('button')).toHaveLength(1);
    expect(screen.getByRole('button', { name: 'Открыть фото Раз.jpg' })).toBeInTheDocument();
    const albumPreview = album.querySelector('img');
    expect(albumPreview).toHaveAttribute('src', '/api/v1/media/a1/preview');
    expect(albumPreview).toHaveAttribute(
      'srcset',
      '/api/v1/media/a1/preview 200w, /api/v1/media/a1/preview?size=feed-lg 800w',
    );
    expect(albumPreview).toHaveAttribute('sizes', '160px');
    expect(screen.getByLabelText('Два.jpg. Проверяется. Скачать пока нельзя')).toBeInTheDocument();
    expect(screen.getByLabelText('Три.jpg. Заблокирован. Файл недоступен')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Открыть фото Два.jpg' })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Открыть фото Три.jpg' })).not.toBeInTheDocument();
    expect(screen.getByText('<img src=x onerror=alert(1)>.svg')).toBeInTheDocument();
    const caption = screen.getByText('подпись альбома');
    expect(album.compareDocumentPosition(caption) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Открыть фото Раз.jpg' }));
    expect(screen.getByRole('dialog', { name: 'Просмотр изображения' })).toBeInTheDocument();
  });

  it('крупный просмотр закрывается по Escape и предлагает скачать оригинал', () => {
    installScroll();
    render(
      feed([
        {
          ...message('одно'),
          text: '',
          files: [
            {
              id: 'pic',
              name: 'Отель.jpg',
              sizeBytes: 2048,
              contentType: 'image/jpeg',
              kind: 'image',
              scanStatus: 'clean',
            },
          ],
        },
      ]),
    );
    fireEvent.click(screen.getByRole('button', { name: 'Открыть фото Отель.jpg' }));
    const dialog = screen.getByRole('dialog', { name: 'Просмотр изображения' });
    expect(dialog.querySelector('img')).toHaveAttribute('src', '/api/v1/media/pic');
    expect(screen.getByRole('link', { name: 'Скачать' })).toHaveAttribute('href', '/api/v1/media/pic');
    expect(screen.getByText('1 из 1')).toBeInTheDocument();
    expect(screen.queryByText('Отель.jpg')).not.toBeInTheDocument();
    expect(screen.queryByText('2 КБ')).not.toBeInTheDocument();
    expect(screen.getByRole('img', { name: 'Отель.jpg' })).toBeInTheDocument();
    fireEvent.keyDown(document, { key: 'Escape' });
    expect(screen.queryByRole('dialog', { name: 'Просмотр изображения' })).not.toBeInTheDocument();
  });

  it('листает картинки диалога стрелками, клавишами и свайпом, пропуская проверку и блокировку', () => {
    installScroll();
    const photo = (id: string, name: string, scanStatus: ThreadFileView['scanStatus'] = 'clean'): ThreadFileView => ({
      id,
      name,
      sizeBytes: id === 'c' ? 4096 : 2048,
      contentType: 'image/jpeg',
      kind: 'image',
      scanStatus,
    });
    render(
      feed([
        { ...message('первое'), text: '', files: [photo('a', 'Первое.jpg')] },
        {
          ...message('альбом'),
          text: '',
          files: [
            photo('b', 'Альбом.jpg'),
            photo('b2', 'Альбом 2.jpg'),
            photo('wait', 'Ждёт.jpg', 'pending'),
            photo('bad', 'Плохое.jpg', 'blocked'),
          ],
        },
        { ...message('третье'), text: '', files: [photo('c', 'Третье.jpg')] },
      ]),
    );

    fireEvent.click(screen.getByRole('button', { name: 'Открыть фото Альбом.jpg' }));
    expect(screen.getByText('2 из 4')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Скачать' })).toHaveAttribute('href', '/api/v1/media/b');
    expect(screen.queryByRole('button', { name: 'Открыть фото Ждёт.jpg' })).not.toBeInTheDocument();

    fireEvent.click(screen.getByRole('button', { name: 'Следующее фото' }));
    expect(screen.getByText('3 из 4')).toBeInTheDocument();
    expect(screen.getByRole('img', { name: 'Альбом 2.jpg' })).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Следующее фото' }));
    expect(screen.getByText('4 из 4')).toBeInTheDocument();
    expect(screen.getByRole('img', { name: 'Третье.jpg' })).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Скачать' })).toHaveAttribute('href', '/api/v1/media/c');
    expect(screen.queryByText('4 КБ')).not.toBeInTheDocument();

    fireEvent.keyDown(document, { key: 'ArrowLeft' });
    expect(screen.getByText('3 из 4')).toBeInTheDocument();
    fireEvent.keyDown(document, { key: 'ArrowLeft' });
    fireEvent.keyDown(document, { key: 'ArrowLeft' });
    expect(screen.getByText('1 из 4')).toBeInTheDocument();
    expect(screen.getByRole('img', { name: 'Первое.jpg' })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Предыдущее фото' })).toBeDisabled();

    const stage = screen.getByTestId('chat-image-stage');
    fireEvent.pointerDown(stage, { clientX: 180, clientY: 40, pointerId: 1, pointerType: 'touch' });
    fireEvent.pointerUp(stage, { clientX: 40, clientY: 44, pointerId: 1, pointerType: 'touch' });
    expect(screen.getByText('2 из 4')).toBeInTheDocument();
    fireEvent.pointerDown(stage, { clientX: 40, clientY: 40, pointerId: 1, pointerType: 'touch' });
    fireEvent.pointerUp(stage, { clientX: 190, clientY: 38, pointerId: 1, pointerType: 'touch' });
    expect(screen.getByText('1 из 4')).toBeInTheDocument();
  });

  it('увеличивает картинку и сбрасывает масштаб при листании и по кнопке 100%', () => {
    installScroll();
    const photo = (id: string, name: string): ThreadFileView => ({
      id,
      name,
      sizeBytes: 2048,
      contentType: 'image/jpeg',
      kind: 'image',
      scanStatus: 'clean',
    });
    render(
      feed([
        { ...message('первое'), text: '', files: [photo('a', 'Первое.jpg')] },
        { ...message('второе'), text: '', files: [photo('b', 'Второе.jpg')] },
      ]),
    );
    fireEvent.click(screen.getByRole('button', { name: 'Открыть фото Первое.jpg' }));
    const stage = screen.getByTestId('chat-image-stage');
    expect(stage).toHaveAttribute('data-scale', '1');

    fireEvent.click(screen.getByRole('button', { name: 'Увеличить' }));
    expect(stage).toHaveAttribute('data-scale', '1.5');
    fireEvent.click(screen.getByRole('button', { name: 'Уменьшить' }));
    expect(stage).toHaveAttribute('data-scale', '1');

    fireEvent.click(screen.getByRole('button', { name: 'Увеличить' }));
    fireEvent.click(screen.getByRole('button', { name: 'Исходный масштаб' }));
    expect(stage).toHaveAttribute('data-scale', '1');

    fireEvent.wheel(stage, { deltaY: -80 });
    expect(stage).toHaveAttribute('data-scale', '1.5');
    fireEvent.doubleClick(stage);
    expect(stage).toHaveAttribute('data-scale', '1');

    fireEvent.click(screen.getByRole('button', { name: 'Увеличить' }));
    fireEvent.pointerDown(stage, { clientX: 180, clientY: 40, pointerId: 1, pointerType: 'touch' });
    fireEvent.pointerMove(stage, { clientX: 40, clientY: 44, pointerId: 1, pointerType: 'touch' });
    fireEvent.pointerUp(stage, { clientX: 40, clientY: 44, pointerId: 1, pointerType: 'touch' });
    expect(screen.getByText('1 из 2')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Следующее фото' }));
    expect(screen.getByText('2 из 2')).toBeInTheDocument();
    expect(screen.getByTestId('chat-image-stage')).toHaveAttribute('data-scale', '1');
  });

  it('после закрытия галереи оставляет ленту на том же месте', () => {
    installScroll();
    render(
      feed([
        {
          ...message('одно'),
          text: '',
          files: [
            {
              id: 'pic',
              name: 'Отель.jpg',
              sizeBytes: 2048,
              contentType: 'image/jpeg',
              kind: 'image',
              scanStatus: 'clean',
            },
          ],
        },
      ]),
    );
    const list = screen.getByTestId('chat-message-list');
    list.scrollTop = 36;
    fireEvent.scroll(list);
    fireEvent.click(screen.getByRole('button', { name: 'Открыть фото Отель.jpg' }));
    expect(screen.getByRole('dialog', { name: 'Просмотр изображения' })).toBeInTheDocument();
    fireEvent.keyDown(document, { key: 'Escape' });
    expect(screen.queryByRole('dialog', { name: 'Просмотр изображения' })).not.toBeInTheDocument();
    expect(list.scrollTop).toBe(36);
  });

  it('не листает галерею по отменённому жесту и не увеличивает фото двойным кликом по стрелке', () => {
    installScroll();
    const photo = (id: string, name: string): ThreadFileView => ({
      id,
      name,
      sizeBytes: 2048,
      contentType: 'image/jpeg',
      kind: 'image',
      scanStatus: 'clean',
    });
    render(
      feed([
        { ...message('первое'), text: '', files: [photo('a', 'Первое.jpg')] },
        { ...message('второе'), text: '', files: [photo('b', 'Второе.jpg')] },
        { ...message('третье'), text: '', files: [photo('c', 'Третье.jpg')] },
      ]),
    );
    fireEvent.click(screen.getByRole('button', { name: 'Открыть фото Первое.jpg' }));
    const stage = screen.getByTestId('chat-image-stage');
    fireEvent.pointerDown(stage, { clientX: 180, clientY: 40, pointerId: 1, pointerType: 'touch' });
    fireEvent.pointerCancel(stage, { clientX: 40, clientY: 44, pointerId: 1, pointerType: 'touch' });
    expect(screen.getByText('1 из 3')).toBeInTheDocument();

    const next = screen.getByRole('button', { name: 'Следующее фото' });
    fireEvent.click(next);
    fireEvent.click(next);
    fireEvent.doubleClick(next);
    expect(screen.getByText('3 из 3')).toBeInTheDocument();
    expect(screen.getByTestId('chat-image-stage')).toHaveAttribute('data-scale', '1');
  });

  it('открывает повтор файла в том сообщении, где нажали, и не открывает галерею снова после пропажи картинки', () => {
    installScroll();
    const photo = (scanStatus: ThreadFileView['scanStatus'] = 'clean'): ThreadFileView => ({
      id: 'same',
      name: 'Повтор.jpg',
      sizeBytes: 2048,
      contentType: 'image/jpeg',
      kind: 'image',
      scanStatus,
    });
    const view = render(
      feed([
        { ...message('первое'), text: '', files: [photo()] },
        { ...message('второе'), text: '', files: [photo()] },
      ]),
    );
    const buttons = screen.getAllByRole('button', { name: 'Открыть фото Повтор.jpg' });
    fireEvent.click(buttons[1]);
    expect(screen.getByText('2 из 2')).toBeInTheDocument();
    fireEvent.keyDown(document, { key: 'Escape' });

    fireEvent.click(buttons[0]);
    expect(screen.getByRole('dialog', { name: 'Просмотр изображения' })).toBeInTheDocument();
    fireEvent.keyDown(document, { key: 'Escape' });
    view.unmount();

    const single = render(
      feed([{ ...message('одно'), text: '', files: [photo()] }]),
    );
    fireEvent.click(screen.getByRole('button', { name: 'Открыть фото Повтор.jpg' }));
    expect(screen.getByRole('dialog', { name: 'Просмотр изображения' })).toBeInTheDocument();
    single.rerender(feed([{ ...message('одно'), text: '', files: [photo('pending')] }]));
    expect(screen.queryByRole('dialog', { name: 'Просмотр изображения' })).not.toBeInTheDocument();
    single.rerender(feed([{ ...message('одно'), text: '', files: [photo()] }]));
    expect(screen.queryByRole('dialog', { name: 'Просмотр изображения' })).not.toBeInTheDocument();
  });

  it('не закрывает галерею, когда локальное сообщение сменяется подтверждённым', () => {
    installScroll();
    const photo: ThreadFileView = {
      id: 'pic',
      name: 'Отель.jpg',
      sizeBytes: 2048,
      contentType: 'image/jpeg',
      kind: 'image',
      scanStatus: 'clean',
    };
    const view = render(
      feed([{ ...message('local:черновик', true), clientMessageId: 'черновик', text: '', files: [photo] }]),
    );
    fireEvent.click(screen.getByRole('button', { name: 'Открыть фото Отель.jpg' }));
    expect(screen.getByRole('dialog', { name: 'Просмотр изображения' })).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Увеличить' }));
    expect(screen.getByTestId('chat-image-stage')).toHaveAttribute('data-scale', '1.5');
    view.rerender(feed([{ ...message('сервер', true), clientMessageId: 'черновик', text: '', files: [photo] }]));
    expect(screen.getByRole('dialog', { name: 'Просмотр изображения' })).toBeInTheDocument();
    expect(screen.getByText('1 из 1')).toBeInTheDocument();
    expect(screen.getByTestId('chat-image-stage')).toHaveAttribute('data-scale', '1.5');
    fireEvent.keyDown(document, { key: 'Escape' });
    expect(screen.getByRole('button', { name: 'Открыть фото Отель.jpg' })).toHaveFocus();
  });

  it('не перескакивает на другую копию файла, если раньше в ленте появился тот же файл', () => {
    installScroll();
    const photo: ThreadFileView = {
      id: 'same',
      name: 'Повтор.jpg',
      sizeBytes: 2048,
      contentType: 'image/jpeg',
      kind: 'image',
      scanStatus: 'clean',
    };
    const view = render(
      feed([
        { ...message('первое'), text: '', files: [photo] },
        { ...message('второе'), text: '', files: [photo] },
      ]),
    );
    fireEvent.click(screen.getAllByRole('button', { name: 'Открыть фото Повтор.jpg' })[1]);
    expect(screen.getByText('2 из 2')).toBeInTheDocument();
    view.rerender(
      feed([
        { ...message('раньше'), text: '', files: [photo] },
        { ...message('первое'), text: '', files: [photo] },
        { ...message('второе'), text: '', files: [photo] },
      ]),
    );
    expect(screen.getByText('3 из 3')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Увеличить' }));
    expect(screen.getByTestId('chat-image-stage')).toHaveAttribute('data-scale', '1.5');
    view.rerender(
      feed([
        { ...message('ещё раньше'), text: '', files: [photo] },
        { ...message('раньше'), text: '', files: [photo] },
        { ...message('первое'), text: '', files: [photo] },
        { ...message('второе'), text: '', files: [photo] },
      ]),
    );
    expect(screen.getByText('4 из 4')).toBeInTheDocument();
    expect(screen.getByTestId('chat-image-stage')).toHaveAttribute('data-scale', '1.5');
  });

  it('закрывает галерею, если локальная картинка пропала, и не открывает прежнюю копию', () => {
    installScroll();
    const photo: ThreadFileView = {
      id: 'same',
      name: 'Повтор.jpg',
      sizeBytes: 2048,
      contentType: 'image/jpeg',
      kind: 'image',
      scanStatus: 'clean',
    };
    const view = render(
      feed([
        { ...message('первое'), text: '', files: [photo] },
        { ...message('local:черновик', true), clientMessageId: 'черновик', text: '', files: [photo] },
      ]),
    );
    fireEvent.click(screen.getAllByRole('button', { name: 'Открыть фото Повтор.jpg' })[1]);
    expect(screen.getByText('2 из 2')).toBeInTheDocument();
    view.rerender(feed([{ ...message('первое'), text: '', files: [photo] }]));
    expect(screen.queryByRole('dialog', { name: 'Просмотр изображения' })).not.toBeInTheDocument();
  });

  it('после листания возвращает фокус на кнопку, с которой открыли галерею', () => {
    installScroll();
    const photo = (id: string, name: string): ThreadFileView => ({
      id,
      name,
      sizeBytes: 2048,
      contentType: 'image/jpeg',
      kind: 'image',
      scanStatus: 'clean',
    });
    render(
      feed([
        { ...message('первое'), text: '', files: [photo('one', 'Раз.jpg')] },
        { ...message('второе'), text: '', files: [photo('two', 'Два.jpg')] },
      ]),
    );
    fireEvent.click(screen.getByRole('button', { name: 'Открыть фото Раз.jpg' }));
    fireEvent.click(screen.getByRole('button', { name: 'Следующее фото' }));
    expect(screen.getByText('2 из 2')).toBeInTheDocument();
    fireEvent.keyDown(document, { key: 'Escape' });
    expect(screen.getByRole('button', { name: 'Открыть фото Раз.jpg' })).toHaveFocus();
  });

  it('не перехватывает масштаб браузера и горизонтальную прокрутку колесом', () => {
    installScroll();
    render(
      feed([
        {
          ...message('одно'),
          text: '',
          files: [
            {
              id: 'pic',
              name: 'Отель.jpg',
              sizeBytes: 2048,
              contentType: 'image/jpeg',
              kind: 'image',
              scanStatus: 'clean',
            },
          ],
        },
      ]),
    );
    fireEvent.click(screen.getByRole('button', { name: 'Открыть фото Отель.jpg' }));
    const stage = screen.getByTestId('chat-image-stage');
    fireEvent.keyDown(document, { key: '+', ctrlKey: true });
    expect(stage).toHaveAttribute('data-scale', '1');
    fireEvent.wheel(stage, { deltaX: 80, deltaY: 0 });
    expect(stage).toHaveAttribute('data-scale', '1');
    fireEvent.wheel(stage, { deltaY: -3, deltaMode: 1 });
    expect(stage).toHaveAttribute('data-scale', '1.5');
  });

  it('сообщает только видимые проверяемые вложения', () => {
    installScroll();
    const captureRef = { current: null as MessageFeedHandle | null };
    const rects = vi.spyOn(HTMLElement.prototype, 'getBoundingClientRect').mockImplementation(function rectOf(this: HTMLElement) {
      if (this.dataset.pendingMedia === 'seen') {
        return { x: 0, y: 10, top: 10, bottom: 40, left: 0, right: 80, width: 80, height: 30, toJSON() { return {}; } } as DOMRect;
      }
      if (this.dataset.testid === 'chat-message-list') {
        return { x: 0, y: 0, top: 0, bottom: 100, left: 0, right: 100, width: 100, height: 100, toJSON() { return {}; } } as DOMRect;
      }
      return { x: 0, y: 0, top: 0, bottom: 0, left: 0, right: 0, width: 0, height: 0, toJSON() { return {}; } } as DOMRect;
    });
    render(
      feed(
        [
          {
            ...message('одно'),
            text: '',
            files: [
              {
                id: 'seen',
                name: 'a.pdf',
                sizeBytes: 10,
                contentType: 'application/pdf',
                kind: 'file',
                scanStatus: 'pending',
              },
              {
                id: 'clean',
                name: 'b.pdf',
                sizeBytes: 10,
                contentType: 'application/pdf',
                kind: 'file',
                scanStatus: 'clean',
              },
            ],
          },
        ],
        { captureRef },
      ),
    );
    expect(captureRef.current?.visiblePendingIds()).toEqual(['seen']);
    rects.mockRestore();
  });

  it('недоступный файл в строке и в альбоме без индикатора, его нельзя открыть и скачать', () => {
    installScroll();
    const gone: ThreadFileView = {
      id: 'gone',
      name: 'Старое.jpg',
      sizeBytes: 2048,
      contentType: 'image/jpeg',
      kind: 'image',
      scanStatus: 'unavailable',
    };
    render(
      feed([
        {
          ...message('одно'),
          text: '',
          files: [gone],
        },
      ]),
    );
    expect(screen.getByText('Старое.jpg')).toBeInTheDocument();
    expect(screen.getByText('Файл недоступен')).toBeInTheDocument();
    expect(screen.queryByText(/Проверяется/)).not.toBeInTheDocument();
    expect(document.querySelector('.animate-spin')).toBeNull();
    expect(screen.queryByRole('button', { name: 'Открыть фото Старое.jpg' })).not.toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Скачать Старое.jpg' })).not.toBeInTheDocument();

    render(
      feed([
        {
          ...message('альбом'),
          text: '',
          files: [
            { ...gone, id: 'keep', name: 'Живое.jpg', scanStatus: 'clean' },
            { ...gone, id: 'lost', name: 'Пропало.jpg' },
          ],
        },
      ]),
    );
    expect(screen.getByRole('group', { name: 'Альбом, фото: 2' })).toBeInTheDocument();
    expect(screen.getByLabelText('Пропало.jpg. Файл недоступен')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Открыть фото Пропало.jpg' })).not.toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Открыть фото Живое.jpg' })).toBeInTheDocument();
  });

  it('пустой статус показывает неизвестное состояние с повтором и не крутит проверку', () => {
    installScroll();
    const onRetryScan = vi.fn();
    render(
      feed(
        [
          {
            ...message('одно'),
            text: '',
            files: [
              {
                id: 'unknown',
                name: 'Живой.pdf',
                sizeBytes: 10,
                contentType: 'application/pdf',
                kind: 'file',
                scanStatus: 'unknown',
              },
            ],
          },
        ],
        { onRetryScan },
      ),
    );
    expect(screen.getByText('Статус неизвестен')).toBeInTheDocument();
    expect(screen.queryByText(/Проверяется/)).not.toBeInTheDocument();
    expect(screen.queryByText('Файл недоступен')).not.toBeInTheDocument();
    expect(document.querySelector('.animate-spin')).toBeNull();
    fireEvent.click(screen.getByRole('button', { name: 'Повторить' }));
    expect(onRetryScan).toHaveBeenCalledWith('unknown');
  });

  it('затянувшаяся проверка показывает понятное состояние и кнопку повтора', () => {
    installScroll();
    const onRetryScan = vi.fn();
    render(
      feed(
        [
          {
            ...message('одно'),
            text: '',
            files: [
              {
                id: 'slow',
                name: 'Долгий.pdf',
                sizeBytes: 10,
                contentType: 'application/pdf',
                kind: 'file',
                scanStatus: 'stalled',
              },
            ],
          },
        ],
        { onRetryScan },
      ),
    );
    expect(screen.getByText('Проверка затянулась')).toBeInTheDocument();
    expect(screen.queryByText(/Проверяется/)).not.toBeInTheDocument();
    expect(document.querySelector('.animate-spin')).toBeNull();
    fireEvent.click(screen.getByRole('button', { name: 'Повторить' }));
    expect(onRetryScan).toHaveBeenCalledWith('slow');
  });

  it('подсвечивает совпадение текстом и не вставляет разметку из сообщения', () => {
    installScroll();
    render(
      feed(
        [
          {
            ...message('одно'),
            text: 'слово <b>тур</b>',
          },
        ],
        { searchQuery: 'тур', searchCurrentId: 'одно' },
      ),
    );
    expect(screen.getByTestId('chat-message-list').textContent).toContain('слово <b>тур</b>');
    expect(document.querySelector('mark')?.textContent).toBe('тур');
    expect(document.querySelector('b')).toBeNull();
  });
  it('подсветка заявки вне окна не мешает прокрутке к совпадению поиска', () => {
    installScroll();
    const scrollIntoView = vi.fn();
    Element.prototype.scrollIntoView = scrollIntoView;
    render(
      feed([message('совпадение')], {
        highlight: { id: 'карточка-вне-окна', token: 1 },
        searchQuery: 'совпадение',
        searchCurrentId: 'совпадение',
      }),
    );
    expect(scrollIntoView).toHaveBeenCalled();
  });
  it('возврат к сообщению заявки прокручивает, даже если номер подсветки совпал с номером поиска', () => {
    installScroll();
    const scrollIntoView = vi.fn();
    Element.prototype.scrollIntoView = scrollIntoView;
    const scrolledTo = (id: string) =>
      scrollIntoView.mock.instances.some(
        (node) => node instanceof Element && node.getAttribute('data-message-id') === id,
      );
    const view = render(
      feed([message('совпадение')], {
        highlight: { id: 'карточка', token: 1 },
        searchQuery: 'совпадение',
        searchCurrentId: 'совпадение',
      }),
    );
    expect(scrolledTo('совпадение')).toBe(true);
    scrollIntoView.mockClear();
    view.rerender(
      feed([message('карточка'), message('совпадение')], {
        highlight: { id: 'карточка', token: 1 },
        searchQuery: 'совпадение',
        searchCurrentId: 'совпадение',
      }),
    );
    expect(scrolledTo('карточка')).toBe(true);
  });
});
