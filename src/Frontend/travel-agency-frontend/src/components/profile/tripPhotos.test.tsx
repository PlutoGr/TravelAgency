import { useState } from 'react';
import { describe, expect, it, vi } from 'vitest';
import { fireEvent, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import ManagerShortCard from '@/components/booking/ManagerShortCard';
import type { ManagerPublicCard, ManagerTripPhoto } from '@/api/managerCard';
import { renderPage } from '@/test/render';
import ManagerCardWorkspace from './ManagerCardWorkspace';

function photo(id: string): ManagerTripPhoto {
  return { id, url: `/media/${id}/w800`, fullUrl: `/media/${id}/w1600` };
}

function card(photos: ManagerTripPhoto[] = []): ManagerPublicCard {
  return {
    id: 'manager-1',
    displayName: 'Марина Иванова',
    position: null,
    tourismSince: null,
    about: null,
    tags: [],
    photos,
  };
}

function WorkspaceHarness({
  initial = card(),
  onAdd,
  onDelete,
}: {
  initial?: ManagerPublicCard;
  onAdd?: (file: File) => Promise<void>;
  onDelete?: (photoId: string) => Promise<void>;
}) {
  const [current, setCurrent] = useState(initial);
  return (
    <ManagerCardWorkspace
      personName="Марина Иванова"
      card={current}
      phase="ready"
      locked={false}
      onRetry={() => undefined}
      onSave={async () => undefined}
      onAddPhoto={
        onAdd ??
        (async (file) => {
          if (file.name === 'bad.jpg') throw new Error('Сервер не принял файл');
          setCurrent((prev) => ({
            ...prev,
            photos: [...(prev.photos ?? []), photo(`new-${(prev.photos ?? []).length + 1}`)],
          }));
        })
      }
      onDeletePhoto={
        onDelete ??
        (async (photoId) => {
          setCurrent((prev) => ({
            ...prev,
            photos: (prev.photos ?? []).filter((item) => item.id !== photoId),
          }));
        })
      }
    />
  );
}

function tripItem() {
  const section = screen.getByRole('region', { name: 'Ваша визитка' });
  return within(section).getByText('Фото из поездок').closest('li') as HTMLElement;
}

describe('фото из поездок', () => {
  it('ТК-14 пустая своя визитка зовёт добавить фото и не отмечает пункт', () => {
    renderPage(<WorkspaceHarness />);

    expect(screen.getByRole('button', { name: 'Добавить фото' })).toBeInTheDocument();
    expect(screen.queryByText(/пока нет снимков/i)).not.toBeInTheDocument();
    expect(tripItem()).not.toHaveTextContent('✓');
    expect(screen.getByText('0 из 6')).toBeInTheDocument();
  });

  it('ТК-15 успешный снимок попадает в сетку, ошибка второго не меняет её', async () => {
    renderPage(<WorkspaceHarness />);
    const input = document.querySelector('input[type="file"]') as HTMLInputElement;

    fireEvent.change(input, { target: { files: [new File(['a'], 'ok.jpg', { type: 'image/jpeg' })] } });

    expect(await screen.findByRole('img', { name: 'Фото из поездки 1' })).toBeInTheDocument();
    expect(tripItem()).toHaveTextContent('✓');
    expect(screen.getByText('1 из 6')).toBeInTheDocument();

    fireEvent.change(input, { target: { files: [new File(['b'], 'bad.jpg', { type: 'image/jpeg' })] } });

    expect(await screen.findByRole('alert')).toHaveTextContent('Сервер не принял файл');
    expect(screen.getAllByRole('img', { name: /Фото из поездки/ })).toHaveLength(1);
  });

  it('ТК-16 удаление спрашивает подтверждение', async () => {
    const onDelete = vi.fn(async () => undefined);
    const view = renderPage(<DeleteHarness onDelete={onDelete} />);

    fireEvent.click(screen.getByRole('button', { name: 'Удалить фото 1' }));
    const dialog = await screen.findByRole('dialog', { name: 'Удалить фото?' });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Отмена' }));

    expect(onDelete).not.toHaveBeenCalled();
    expect(screen.getByRole('img', { name: 'Фото из поездки 1' })).toBeInTheDocument();

    fireEvent.click(screen.getByRole('button', { name: 'Удалить фото 1' }));
    fireEvent.click(within(await screen.findByRole('dialog', { name: 'Удалить фото?' })).getByRole('button', { name: 'Удалить' }));

    expect(onDelete).toHaveBeenCalledWith('keep');
    expect(await screen.findByText('0 из 6')).toBeInTheDocument();
    expect(screen.queryByRole('img', { name: 'Фото из поездки 1' })).not.toBeInTheDocument();
    view.unmount();
  });

  it('ошибка типа или размера показывает русский текст из errors', async () => {
    renderPage(
      <WorkspaceHarness
        onAdd={async () => {
          throw {
            response: {
              data: {
                detail: 'One or more validation errors occurred.',
                errors: { file: ['Файл больше 5 МБ.'] },
              },
            },
          };
        }}
      />,
    );
    const input = document.querySelector('input[type="file"]') as HTMLInputElement;
    fireEvent.change(input, { target: { files: [new File(['a'], 'big.jpg', { type: 'image/jpeg' })] } });

    expect(await screen.findByRole('alert')).toHaveTextContent('Файл больше 5 МБ.');
    expect(screen.queryByText(/One or more validation errors/)).not.toBeInTheDocument();
  });

  it('несовпадение типа файла показывает русский текст, а не английскую фразу Media', async () => {
    renderPage(
      <WorkspaceHarness
        onAdd={async () => {
          throw {
            response: {
              data: {
                detail: 'One or more validation errors occurred.',
                errors: { FileContent: ['File content does not match declared content type.'] },
              },
            },
          };
        }}
      />,
    );
    const input = document.querySelector('input[type="file"]') as HTMLInputElement;
    fireEvent.change(input, { target: { files: [new File(['a'], 'note.jpg', { type: 'image/jpeg' })] } });

    expect(await screen.findByRole('alert')).toHaveTextContent('Файл не похож на изображение. Подходят JPG, PNG или WebP.');
    expect(screen.queryByText(/File content does not match/)).not.toBeInTheDocument();
  });

  it('ошибка удаления видна после закрытия окна и не говорит о загрузке', async () => {
    renderPage(
      <DeleteHarness
        onDelete={async () => {
          throw { response: { data: { detail: 'One or more validation errors occurred.' } } };
        }}
      />,
    );

    fireEvent.click(screen.getByRole('button', { name: 'Удалить фото 1' }));
    fireEvent.click(within(await screen.findByRole('dialog', { name: 'Удалить фото?' })).getByRole('button', { name: 'Удалить' }));

    expect(await screen.findByRole('alert')).toHaveTextContent('Не удалось удалить фото. Попробуйте ещё раз.');
    await waitFor(() => expect(screen.queryByRole('dialog', { name: 'Удалить фото?' })).not.toBeInTheDocument());
    expect(screen.getByRole('img', { name: 'Фото из поездки 1' })).toBeInTheDocument();
  });

  it('ТК-17 шесть снимков без слота добавления', () => {
    const photos = Array.from({ length: 6 }, (_, index) => photo(`p${index + 1}`));
    renderPage(<WorkspaceHarness initial={card(photos)} />);

    expect(screen.queryByRole('button', { name: 'Добавить фото' })).not.toBeInTheDocument();
    expect(screen.getByText('Можно не больше 6 фото.')).toBeInTheDocument();
    expect(screen.getAllByRole('img', { name: /Фото из поездки/ })).toHaveLength(6);
  });

  it('ТК-18 клиент видит ту же сетку, а пустую галерею не видит', async () => {
    const withPhotos = renderPage(
      <ManagerShortCard
        userId="manager-1"
        onClose={() => undefined}
        loadCard={async () => card([photo('sea'), photo('mount')])}
      />,
    );
    expect(await screen.findByRole('img', { name: 'Фото из поездки 1' })).toHaveAttribute('src', '/media/sea/w800');
    expect(screen.getByRole('img', { name: 'Фото из поездки 2' })).toHaveAttribute('src', '/media/mount/w800');
    expect(screen.queryByRole('button', { name: 'Добавить фото' })).not.toBeInTheDocument();
    withPhotos.unmount();

    renderPage(
      <ManagerShortCard userId="manager-2" onClose={() => undefined} loadCard={async () => card()} />,
    );
    expect(await screen.findByTestId('manager-card-name')).toBeInTheDocument();
    expect(screen.queryByRole('heading', { name: 'Фото из поездок' })).not.toBeInTheDocument();
    expect(screen.queryByText(/пока нет снимков/i)).not.toBeInTheDocument();
  });

  it('ТК-19 просмотр с клавиатуры листается и возвращает фокус', async () => {
    const user = userEvent.setup();
    renderPage(
      <ManagerShortCard
        userId="manager-1"
        onClose={() => undefined}
        loadCard={async () => card([photo('sea'), photo('mount'), photo('city')])}
      />,
    );
    const opener = await screen.findByRole('button', { name: 'Фото из поездки 1' });
    opener.focus();
    await user.keyboard('{Enter}');

    const dialog = await screen.findByRole('dialog', { name: 'Просмотр фото' });
    expect(dialog).toHaveFocus();
    expect(within(dialog).getByRole('button', { name: 'Закрыть просмотр' })).toBeVisible();
    expect(within(dialog).getByRole('button', { name: 'Следующее фото' })).toBeVisible();
    expect(within(dialog).getByRole('img', { name: 'Фото из поездки 1' })).toBeInTheDocument();
    await user.click(within(dialog).getByRole('button', { name: 'Следующее фото' }));
    expect(within(dialog).getByRole('img', { name: 'Фото из поездки 2' })).toBeInTheDocument();
    await user.keyboard('{ArrowLeft}');
    expect(within(dialog).getByRole('img', { name: 'Фото из поездки 1' })).toBeInTheDocument();
    for (let step = 0; step < 6; step += 1) {
      await user.tab({ shift: true });
      expect(screen.getByRole('button', { name: 'Закрыть' })).not.toHaveFocus();
    }
    expect(screen.getByRole('dialog', { name: 'Просмотр фото' })).toBeInTheDocument();
    await user.keyboard('{Escape}');

    expect(screen.queryByRole('dialog', { name: 'Просмотр фото' })).not.toBeInTheDocument();
    expect(opener).toHaveFocus();
    expect(screen.getByRole('dialog', { name: 'Карточка менеджера' })).toBeInTheDocument();
  });
});

function DeleteHarness({ onDelete }: { onDelete: (photoId: string) => Promise<void> }) {
  const [current, setCurrent] = useState(card([photo('keep')]));
  return (
    <ManagerCardWorkspace
      personName="Марина Иванова"
      card={current}
      phase="ready"
      locked={false}
      onRetry={() => undefined}
      onSave={async () => undefined}
      onAddPhoto={async () => undefined}
      onDeletePhoto={async (photoId) => {
        await onDelete(photoId);
        setCurrent(card());
      }}
    />
  );
}
