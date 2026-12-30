import { afterEach, describe, expect, it, vi } from 'vitest';
import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import DictionaryCombobox from './DictionaryCombobox';

const ITEMS = [
  { id: '1', name: 'Турция', parentId: null },
  { id: '2', name: 'Египет', parentId: null },
];

function rect(top: number, height: number): DOMRect {
  return {
    top,
    bottom: top + height,
    left: 16,
    right: 300,
    width: 284,
    height,
    x: 16,
    y: top,
    toJSON() {
      return {};
    },
  };
}

describe('DictionaryCombobox', () => {
  afterEach(() => {
    vi.restoreAllMocks();
  });

  it('держит список в видимой области, если поле у нижнего края', async () => {
    const user = userEvent.setup();
    Object.defineProperty(window, 'innerHeight', { configurable: true, value: 400 });
    Object.defineProperty(window, 'innerWidth', { configurable: true, value: 390 });
    vi.spyOn(HTMLElement.prototype, 'getBoundingClientRect').mockImplementation(function place(this: HTMLElement) {
      if (this.querySelector('[role="combobox"]')) return rect(340, 44);
      return rect(0, 0);
    });

    render(
      <DictionaryCombobox
        id="country"
        label="Страна"
        items={ITEMS}
        selectedId={null}
        text=""
        onTextChange={() => {}}
        onSelect={() => {}}
      />,
    );
    await user.click(screen.getByRole('combobox', { name: 'Страна' }));
    const list = await screen.findByRole('listbox');
    const style = list.style;
    const top = style.top ? Number.parseFloat(style.top) : Number.NaN;
    const bottom = style.bottom ? Number.parseFloat(style.bottom) : Number.NaN;
    const maxHeight = style.maxHeight ? Number.parseFloat(style.maxHeight) : 192;
    const listBottom = Number.isFinite(top) ? top + maxHeight : window.innerHeight - bottom;
    const listTop = Number.isFinite(top) ? top : window.innerHeight - bottom - maxHeight;

    expect(listTop).toBeGreaterThanOrEqual(0);
    expect(listBottom).toBeLessThanOrEqual(window.innerHeight);
    expect(screen.getByRole('option', { name: 'Турция' })).toBeInTheDocument();
  });
});
