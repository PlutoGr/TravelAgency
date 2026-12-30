import { useMemo, useState } from 'react';
import { Button, Modal } from '@/components/ui';
import { DateField } from '@/components/common';
import type { ShowcaseDirection } from '@/api/showcase';
import type { SupplyDictionaryItem } from '@/api/supplyDictionaries';
import {
  defaultDepartureRange,
  dictionaryName,
  validateDirectionForm,
  type DirectionFormErrors,
} from '@/domain/showcase';
import DictionaryCombobox from './DictionaryCombobox';

export interface ShowcaseFormSubmit {
  countryId: string;
  departureCityId: string;
  resortId: string | null;
  departureFrom: string;
  departureTo: string;
  validUntil: string | null;
  note: string | null;
  enabled: boolean;
}

interface ShowcaseFormModalProps {
  open: boolean;
  direction: ShowcaseDirection | null;
  countries: readonly SupplyDictionaryItem[];
  cities: readonly SupplyDictionaryItem[];
  resorts: readonly SupplyDictionaryItem[];
  saving: boolean;
  formError: string | null;
  onClose: () => void;
  onSubmit: (values: ShowcaseFormSubmit) => void;
}

export default function ShowcaseFormModal({
  open,
  direction,
  countries,
  cities,
  resorts,
  saving,
  formError,
  onClose,
  onSubmit,
}: ShowcaseFormModalProps) {
  const editing = Boolean(direction);
  const defaults = defaultDepartureRange();
  const [countryId, setCountryId] = useState<string | null>(direction?.countryId ?? null);
  const [cityId, setCityId] = useState<string | null>(direction?.departureCityId ?? null);
  const [resortId, setResortId] = useState<string | null>(direction?.resortId ?? null);
  const [countryText, setCountryText] = useState(
    direction ? dictionaryName(countries, direction.countryId, '') : '',
  );
  const [cityText, setCityText] = useState(direction ? dictionaryName(cities, direction.departureCityId, '') : '');
  const [resortText, setResortText] = useState(
    direction?.resortId ? dictionaryName(resorts, direction.resortId, '') : '',
  );
  const [departureFrom, setDepartureFrom] = useState(direction?.departureFrom ?? defaults.from);
  const [departureTo, setDepartureTo] = useState(direction?.departureTo ?? defaults.to);
  const [validUntil, setValidUntil] = useState<string | undefined>(direction?.validUntil ?? undefined);
  const [note, setNote] = useState(direction?.note ?? '');
  const [enabled, setEnabled] = useState(direction?.enabled ?? true);
  const [errors, setErrors] = useState<DirectionFormErrors>({});

  const countryResorts = useMemo(
    () => resorts.filter((item) => item.parentId === (direction?.countryId ?? countryId)),
    [resorts, countryId, direction?.countryId],
  );

  function submit() {
    const nextErrors = validateDirectionForm({
      countryId,
      departureCityId: cityId,
      resortId,
      departureFrom,
      departureTo,
      validUntil: validUntil ?? null,
      note,
      enabled,
      countryText,
      cityText,
      resortText,
      editing,
    });
    setErrors(nextErrors);
    if (Object.keys(nextErrors).length > 0) return;
    if (!editing && (!countryId || !cityId)) return;
    onSubmit({
      countryId: countryId ?? direction!.countryId,
      departureCityId: cityId ?? direction!.departureCityId,
      resortId,
      departureFrom,
      departureTo,
      validUntil: validUntil ?? null,
      note: note.trim() ? note.trim() : null,
      enabled,
    });
  }

  return (
    <Modal
      isOpen={open}
      onClose={onClose}
      title={editing ? 'Изменить направление' : 'Новое направление'}
      size="md"
      dialogLabel={editing ? 'Изменить направление' : 'Новое направление'}
      scrollable
    >
      <p className="mb-4 text-sm text-warm-gray">
        Страна, город вылета и курорт выбираются только из справочника: начните печатать, подсказки
        отфильтруются, выбрать можно только вариант из списка.
      </p>
      <div className="space-y-3">
        {editing ? (
          <>
            <p className="text-sm text-dark">
              <span className="block text-xs font-medium text-warm-gray">Страна</span>
              {dictionaryName(countries, direction?.countryId, 'Страна')}
            </p>
            <p className="text-sm text-dark">
              <span className="block text-xs font-medium text-warm-gray">Город вылета</span>
              {dictionaryName(cities, direction?.departureCityId, 'Город')}
            </p>
          </>
        ) : (
          <>
            <DictionaryCombobox
              id="showcase-country"
              label="Страна"
              items={countries}
              selectedId={countryId}
              text={countryText}
              onTextChange={setCountryText}
              onSelect={(item) => {
                setCountryId(item?.id ?? null);
                setResortId(null);
                setResortText('');
              }}
              invalid={Boolean(errors.countryId)}
              error={errors.countryId}
            />
            <DictionaryCombobox
              id="showcase-city"
              label="Город вылета"
              items={cities}
              selectedId={cityId}
              text={cityText}
              onTextChange={setCityText}
              onSelect={(item) => setCityId(item?.id ?? null)}
              invalid={Boolean(errors.departureCityId)}
              error={errors.departureCityId}
            />
          </>
        )}
        <DictionaryCombobox
          id="showcase-resort"
          label="Курорт (необязательно)"
          items={countryResorts}
          selectedId={resortId}
          text={resortText}
          onTextChange={setResortText}
          onSelect={(item) => setResortId(item?.id ?? null)}
          placeholder="Все курорты страны"
          emptyOption="Все курорты страны"
          invalid={Boolean(errors.resortId)}
          error={errors.resortId}
        />
        <div>
          <p className="mb-1.5 text-xs font-medium text-warm-gray">Даты вылета</p>
          <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
            <div>
              <p className="mb-1 text-xs text-warm-gray">с</p>
              <DateField
                id="showcase-from"
                ariaLabel="Даты вылета, с"
                value={departureFrom}
                onChange={(value) => value && setDepartureFrom(value)}
                invalid={Boolean(errors.departureFrom)}
              />
            </div>
            <div>
              <p className="mb-1 text-xs text-warm-gray">по</p>
              <DateField
                id="showcase-to"
                ariaLabel="Даты вылета, по"
                value={departureTo}
                onChange={(value) => value && setDepartureTo(value)}
                invalid={Boolean(errors.departureTo)}
                describedBy={errors.departureTo ? 'showcase-to-error' : undefined}
              />
            </div>
          </div>
          {(errors.departureFrom || errors.departureTo) && (
            <p id="showcase-to-error" className="mt-1 text-sm text-red-500">
              {errors.departureTo ?? errors.departureFrom}
            </p>
          )}
          <p className="mt-2 text-sm text-warm-gray">
            Только даты, без времени. По умолчанию с сегодняшнего дня и на 14 дней вперёд. Чем шире
            диапазон, тем больше запросов уходит на сбор цен.
          </p>
        </div>
        <div>
          <p className="mb-1.5 text-xs font-medium text-warm-gray">Актуально до</p>
          <DateField
            id="showcase-until"
            ariaLabel="Актуально до"
            value={validUntil}
            onChange={setValidUntil}
            placeholder="Можно не указывать"
          />
          {validUntil && (
            <Button type="button" size="sm" variant="ghost" className="mt-2" onClick={() => setValidUntil(undefined)}>
              Очистить срок
            </Button>
          )}
          <p className="mt-1 text-sm text-warm-gray">После этой даты направление выключается само. Можно не указывать.</p>
        </div>
        <div>
          <label htmlFor="showcase-note" className="mb-1.5 block text-xs font-medium text-warm-gray">
            Заметка
          </label>
          <textarea
            id="showcase-note"
            rows={2}
            value={note}
            onChange={(event) => setNote(event.target.value)}
            placeholder="Например: новогодние праздники"
            className="w-full rounded-[12px] border border-sand bg-white px-4 py-2.5 text-sm text-dark outline-none placeholder:text-warm-gray focus:border-primary focus:ring-2 focus:ring-primary/10"
          />
          {errors.note && <p className="mt-1 text-sm text-red-500">{errors.note}</p>}
        </div>
        <div className="flex items-center justify-between gap-3">
          <span className="text-sm text-dark">Обновлять цены «от»</span>
          <button
            type="button"
            role="switch"
            aria-checked={enabled}
            aria-label="Обновлять цены «от»"
            onClick={() => setEnabled((current) => !current)}
            className={`relative h-6 w-11 shrink-0 rounded-full transition-colors ${enabled ? 'bg-primary' : 'bg-sand'}`}
          >
            <span
              className={`absolute top-0.5 left-0.5 h-5 w-5 rounded-full bg-white shadow-card transition-transform ${
                enabled ? 'translate-x-5' : 'translate-x-0'
              }`}
            />
          </button>
        </div>
        {formError && (
          <p role="alert" className="text-sm text-red-500">
            {formError}
          </p>
        )}
        <div className="flex justify-end gap-2 pt-2">
          <Button type="button" variant="secondary" onClick={onClose} disabled={saving}>
            Отмена
          </Button>
          <Button type="button" onClick={submit} isLoading={saving}>
            Сохранить
          </Button>
        </div>
      </div>
    </Modal>
  );
}
