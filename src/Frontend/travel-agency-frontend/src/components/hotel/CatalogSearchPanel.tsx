import { useMemo, useState } from 'react';
import { Button, Select } from '@/components/ui';
import type { SupplyDictionaryItem } from '@/api/supplyDictionaries';
import {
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
import FilterSheet from './FilterSheet';
import GuestsField from './GuestsField';
import { useDesktopBar, usePhoneLayout } from './useHotelLayout';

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
  inline,
  onChange,
}: Omit<CatalogSearchPanelProps, 'dictionariesError' | 'onRetryDictionaries'> & { inline: boolean }) {
  const countryResorts = resorts.filter((item) => item.parentId === value.countryId);
  const desktop = useDesktopBar();

  return (
    <div className="space-y-3">
      <div className={desktop && !inline ? 'grid grid-cols-4 gap-3' : 'grid gap-3 sm:grid-cols-2'}>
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
        <DatesNightsField
          mode="catalog"
          weekFrom={value.weekFrom}
          nightsBucket={value.nightsBucket}
          inline={inline}
          onChange={({ weekFrom, nightsBucket }) => onChange({ ...value, weekFrom, nightsBucket, page: 1 })}
        />
      </div>
      <div className={desktop && !inline ? 'flex flex-wrap items-start gap-3' : 'space-y-3'}>
        <div>
          <p className="mb-1.5 text-xs font-medium text-primary">Звёзды</p>
          <div className="flex flex-wrap gap-2">
            {[
              { value: '', label: 'Любые' },
              { value: '3', label: '3★' },
              { value: '4', label: '4★' },
              { value: '5', label: '5★' },
            ].map((item) => (
              <ChoiceChip
                key={item.label}
                pressed={value.stars === item.value}
                onClick={() => onChange({ ...value, stars: item.value, page: 1 })}
              >
                {item.label}
              </ChoiceChip>
            ))}
          </div>
        </div>
        <div className="min-w-[16rem] flex-1">
          <GuestsField
            adults={value.adults}
            childAges={value.childAges}
            meals={value.meals}
            mealOptions={meals}
            catalogHint
            inline={inline}
            onChange={({ adults, childAges, meals: nextMeals }) =>
              onChange({ ...value, adults, childAges, meals: nextMeals, page: 1 })
            }
          />
        </div>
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

  const countryChips = (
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
      {!phone ? (
        <Button
          type="button"
          variant="secondary"
          className="ml-auto"
          onClick={() => onChange(resetCatalogExtras(value, today))}
        >
          Сбросить
        </Button>
      ) : null}
    </div>
  );

  if (phone) {
    return (
      <div className="space-y-3">
        <div className="rounded-[16px] bg-white p-3 shadow-card">
          <p className="text-sm text-dark">
            {cityName}, {countryName}
          </p>
          <p className="text-sm text-warm-gray">{catalogSummary(value.weekFrom, value.nightsBucket)}</p>
          <p className="text-sm text-warm-gray">{guestsLabel(value.adults, value.childAges)}</p>
          <div className="mt-3 flex gap-2">
            <Button
              type="button"
              className="min-h-11 flex-1"
              onClick={() => {
                setDraft(value);
                setSheetOpen(true);
              }}
            >
              {extras > 0 ? `Фильтры, ${extras}` : 'Фильтры'}
            </Button>
            <Button
              type="button"
              variant="secondary"
              className="min-h-11"
              onClick={() => onChange(resetCatalogExtras(value, today))}
            >
              Сбросить
            </Button>
          </div>
        </div>
        {countryChips}
        <FilterSheet
          open={sheetOpen}
          title="Фильтры"
          applyLabel="Показать отели"
          onClose={() => setSheetOpen(false)}
          onReset={() => setDraft(resetCatalogExtras(draft, today))}
          onApply={() => {
            onChange({ ...draft, page: 1 });
            setSheetOpen(false);
          }}
        >
          <div className="space-y-3">
            <div className="flex flex-wrap gap-2">
              {chips.map((country) => (
                <ChoiceChip
                  key={country.id}
                  pressed={draft.countryId === country.id}
                  onClick={() => setDraft({ ...draft, countryId: country.id, resortId: '', page: 1 })}
                >
                  {country.name}
                </ChoiceChip>
              ))}
            </div>
            <CatalogFields
              value={draft}
              countries={countries}
              cities={cities}
              resorts={resorts}
              meals={meals}
              inline
              onChange={setDraft}
            />
          </div>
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
        inline={false}
        onChange={onChange}
      />
      {countryChips}
    </div>
  );
}
