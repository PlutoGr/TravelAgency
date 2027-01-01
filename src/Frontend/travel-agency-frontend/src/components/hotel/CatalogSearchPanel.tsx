import { useMemo, useState } from 'react';
import { Button, Select } from '@/components/ui';
import type { SupplyDictionaryItem } from '@/api/supplyDictionaries';
import {
  catalogDirectionSummary,
  catalogHotelSummary,
  catalogSummary,
  extraCatalogFilterCount,
  guestsLabel,
  quickCountries,
  resetCatalogExtras,
  type CatalogSearchState,
} from '@/utils/hotelSearchQuery';
import { moscowToday } from '@/utils/homeCalendar';
import ChoiceChip from './ChoiceChip';
import DatesNightsField from './DatesNightsField';
import FilterGroup from './FilterGroup';
import FilterSheet from './FilterSheet';
import GuestsField from './GuestsField';
import { usePhoneLayout } from './useHotelLayout';
import { useFilterGroups } from './useFilterGroups';

type CatalogGroupId = 'direction' | 'when' | 'who' | 'hotel';

const CATALOG_PAGE_DEFAULTS: Record<CatalogGroupId, boolean> = {
  direction: true,
  when: true,
  who: false,
  hotel: false,
};

const CATALOG_SHEET_DEFAULTS: Record<CatalogGroupId, boolean> = {
  direction: true,
  when: false,
  who: false,
  hotel: false,
};

interface CatalogSearchPanelProps {
  value: CatalogSearchState;
  countries: SupplyDictionaryItem[];
  cities: SupplyDictionaryItem[];
  resorts: SupplyDictionaryItem[];
  meals: SupplyDictionaryItem[];
  dictionariesError: boolean;
  onRetryDictionaries: () => void;
  onChange: (next: CatalogSearchState) => void;
}

function CatalogFields({
  value,
  countries,
  cities,
  resorts,
  meals,
  chips,
  inline,
  groups,
  onToggle,
  onDatesClosed,
  onGuestsClosed,
  dismissKey,
  onChange,
}: Omit<CatalogSearchPanelProps, 'dictionariesError' | 'onRetryDictionaries'> & {
  chips: SupplyDictionaryItem[];
  inline: boolean;
  groups: Record<CatalogGroupId, boolean>;
  onToggle: (id: CatalogGroupId) => void;
  onDatesClosed: (changed: boolean) => void;
  onGuestsClosed: () => void;
  dismissKey: number;
}) {
  const countryResorts = resorts.filter((item) => item.parentId === value.countryId);
  const cityName = cities.find((item) => item.id === value.departureCityId)?.name ?? 'Город';
  const countryName = countries.find((item) => item.id === value.countryId)?.name ?? 'Страна';
  const resortName = countryResorts.find((item) => item.id === value.resortId)?.name ?? '';

  return (
    <div className="space-y-3">
      <div className={!inline ? 'grid gap-3 lg:grid-cols-[minmax(0,3fr)_minmax(22rem,1.6fr)] lg:items-start' : 'space-y-3'}>
        <div className={!inline ? 'min-w-0' : undefined}>
          <FilterGroup
            title="Направление"
            summary={catalogDirectionSummary(cityName, countryName, resortName)}
            expanded={groups.direction}
            onToggle={() => onToggle('direction')}
          >
            <div className={!inline ? 'grid gap-3 sm:grid-cols-2 lg:grid-cols-3' : 'grid gap-3 sm:grid-cols-2'}>
              <Select
                label="Откуда"
                value={value.departureCityId}
                onChange={(departureCityId) => onChange({ ...value, departureCityId, page: 1 })}
                options={cities.map((item) => ({ value: item.id, label: item.name }))}
              />
              <Select
                label="Куда"
                value={value.countryId}
                onChange={(countryId) => onChange({ ...value, countryId, resortId: '', page: 1 })}
                options={countries.map((item) => ({ value: item.id, label: item.name }))}
              />
              <Select
                label="Курорт"
                placeholder="Все курорты"
                value={value.resortId}
                disabled={!value.countryId}
                onChange={(resortId) => onChange({ ...value, resortId, page: 1 })}
                options={[{ value: '', label: 'Все курорты' }, ...countryResorts.map((item) => ({ value: item.id, label: item.name }))]}
              />
            </div>
            <div className="mt-3 flex flex-wrap items-center gap-2">
              {chips.map((country) => (
                <ChoiceChip
                  key={country.id}
                  pressed={value.countryId === country.id}
                  onClick={() => onChange({ ...value, countryId: country.id, resortId: '', page: 1 })}
                >
                  {country.name}
                </ChoiceChip>
              ))}
            </div>
          </FilterGroup>
        </div>

        <FilterGroup
          title="Когда"
          summary={catalogSummary(value.weekFrom, value.nightsBucket)}
          expanded={groups.when}
          onToggle={() => onToggle('when')}
        >
          <DatesNightsField
            mode="catalog"
            weekFrom={value.weekFrom}
            nightsBucket={value.nightsBucket}
            inline={inline}
          onChange={({ weekFrom, nightsBucket }) => onChange({ ...value, weekFrom, nightsBucket, page: 1 })}
          onClosed={onDatesClosed}
          dismissKey={dismissKey}
        />
        </FilterGroup>
      </div>

      <div className={inline ? 'space-y-3' : 'grid gap-3 md:grid-cols-2'}>
        <FilterGroup
          title="Кто едет"
          summary={guestsLabel(value.adults, value.childAges)}
          expanded={groups.who}
          onToggle={() => onToggle('who')}
        >
          <GuestsField
            adults={value.adults}
            childAges={value.childAges}
            meals={value.meals}
            mealOptions={meals}
            showMeals={false}
            catalogHint
            inline={inline}
            onChange={({ adults, childAges }) => onChange({ ...value, adults, childAges, page: 1 })}
            onClosed={onGuestsClosed}
            dismissKey={dismissKey}
          />
        </FilterGroup>
        <FilterGroup
          title="Отель"
          summary={catalogHotelSummary(value.stars, value.meals, meals)}
          expanded={groups.hotel}
          onToggle={() => onToggle('hotel')}
        >
          <div className="space-y-3">
            <div>
              <p className="mb-1.5 text-xs font-medium text-primary">Звёзды</p>
              <div className="flex flex-wrap items-end gap-2">
                {[
                  { value: '', label: 'Любые' },
                  { value: '3', label: '3★' },
                  { value: '4', label: '4★' },
                  { value: '5', label: '5★' },
                ].map((item) => (
                  <ChoiceChip
                    key={item.label}
                    pressed={value.stars === item.value}
                    className="min-h-[50px]"
                    onClick={() => onChange({ ...value, stars: item.value, page: 1 })}
                  >
                    {item.label}
                  </ChoiceChip>
                ))}
              </div>
            </div>
            <div>
              <p className="mb-1.5 text-xs font-medium text-primary">Питание</p>
              <div className="flex flex-wrap gap-2">
                <ChoiceChip
                  pressed={value.meals.length === 0}
                  onClick={() => onChange({ ...value, meals: [], page: 1 })}
                >
                  Любое питание
                </ChoiceChip>
                {meals.map((meal) => {
                  const pressed = value.meals.includes(meal.id);
                  return (
                    <ChoiceChip
                      key={meal.id}
                      pressed={pressed}
                      onClick={() =>
                        onChange({
                          ...value,
                          meals: pressed ? value.meals.filter((id) => id !== meal.id) : [...value.meals, meal.id],
                          page: 1,
                        })
                      }
                    >
                      {meal.name}
                    </ChoiceChip>
                  );
                })}
              </div>
            </div>
            <p className="text-xs text-warm-gray">Учитываются при поиске предложений в отеле</p>
          </div>
        </FilterGroup>
      </div>
    </div>
  );
}

export default function CatalogSearchPanel({
  value,
  countries,
  cities,
  resorts,
  meals,
  dictionariesError,
  onRetryDictionaries,
  onChange,
}: CatalogSearchPanelProps) {
  const phone = usePhoneLayout();
  const [sheetOpen, setSheetOpen] = useState(false);
  const [draft, setDraft] = useState(value);
  const today = moscowToday();
  const extras = extraCatalogFilterCount(value, today);
  const chips = useMemo(() => quickCountries(countries), [countries]);
  const countryName = countries.find((item) => item.id === value.countryId)?.name ?? 'Страна';
  const cityName = cities.find((item) => item.id === value.departureCityId)?.name ?? 'Город';
  const pageGroups = useFilterGroups(CATALOG_PAGE_DEFAULTS);
  const sheetGroups = useFilterGroups(CATALOG_SHEET_DEFAULTS);
  const [pageDismiss, setPageDismiss] = useState(0);
  const [sheetDismiss, setSheetDismiss] = useState(0);

  if (dictionariesError) {
    return (
      <div role="alert" className="rounded-[16px] border border-terracotta/30 bg-terracotta/5 px-4 py-3 text-sm">
        <p>Не удалось загрузить справочники</p>
        <Button className="mt-3" variant="secondary" size="sm" onClick={onRetryDictionaries}>
          Повторить
        </Button>
      </div>
    );
  }

  const resetPage = () => {
    onChange(resetCatalogExtras(value, today));
    pageGroups.reset();
    setPageDismiss((current) => current + 1);
  };

  if (phone) {
    return (
      <div className="space-y-3">
        <div className="rounded-[16px] bg-white p-3 shadow-card">
          <p className="text-sm text-dark">
            {cityName}, {countryName}
          </p>
          <p className="text-sm text-warm-gray">{catalogSummary(value.weekFrom, value.nightsBucket)}</p>
          <p className="text-sm text-warm-gray">{guestsLabel(value.adults, value.childAges)}</p>
          {value.stars || value.meals.length > 0 ? (
            <p className="text-sm text-warm-gray">{catalogHotelSummary(value.stars, value.meals, meals)}</p>
          ) : null}
          <div className="mt-3 flex gap-2">
            <Button
              type="button"
              className="min-h-11 flex-1 whitespace-nowrap"
              onClick={() => {
                setDraft(value);
                sheetGroups.reset();
                setSheetOpen(true);
              }}
            >
              {extras > 0 ? `Фильтры, ${extras}` : 'Фильтры'}
            </Button>
            <Button type="button" variant="secondary" className="min-h-11 whitespace-nowrap" onClick={resetPage}>
              Сбросить
            </Button>
          </div>
        </div>
        <div className="flex flex-wrap items-center gap-2">
          {chips.map((country) => (
            <ChoiceChip
              key={country.id}
              pressed={value.countryId === country.id}
              onClick={() => onChange({ ...value, countryId: country.id, resortId: '', page: 1 })}
            >
              {country.name}
            </ChoiceChip>
          ))}
        </div>
        <FilterSheet
          open={sheetOpen}
          title="Фильтры"
          applyLabel="Показать отели"
          onClose={() => setSheetOpen(false)}
          onReset={() => {
            setDraft(resetCatalogExtras(draft, today));
            sheetGroups.reset();
            setSheetDismiss((current) => current + 1);
          }}
          onApply={() => {
            onChange({ ...draft, page: 1 });
            setSheetOpen(false);
          }}
        >
          <CatalogFields
            value={draft}
            countries={countries}
            cities={cities}
            resorts={resorts}
            meals={meals}
            chips={chips}
            inline
            groups={sheetGroups.open}
            onToggle={sheetGroups.toggle}
            onDatesClosed={(changed) => {
              if (changed) sheetGroups.autoOpen('who');
            }}
            onGuestsClosed={() => sheetGroups.autoOpen('hotel')}
            dismissKey={sheetDismiss}
            onChange={setDraft}
          />
        </FilterSheet>
      </div>
    );
  }

  return (
    <div className="space-y-3 rounded-[16px] bg-white p-4 shadow-card">
      <CatalogFields
        value={value}
        countries={countries}
        cities={cities}
        resorts={resorts}
        meals={meals}
        chips={chips}
        inline={false}
        groups={pageGroups.open}
        onToggle={pageGroups.toggle}
        onDatesClosed={(changed) => {
          if (changed) pageGroups.autoOpen('who');
        }}
        onGuestsClosed={() => pageGroups.autoOpen('hotel')}
        dismissKey={pageDismiss}
        onChange={onChange}
      />
      <div className="flex justify-end">
        <Button type="button" variant="secondary" onClick={resetPage}>
          Сбросить
        </Button>
      </div>
    </div>
  );
}
