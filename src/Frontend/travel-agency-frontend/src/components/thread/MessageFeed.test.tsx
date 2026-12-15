import { useState } from 'react';
import { afterEach, describe, expect, it } from 'vitest';
import { fireEvent, render, screen } from '@testing-library/react';
import MessageFeed, { type FeedMessage } from './MessageFeed';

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
});
