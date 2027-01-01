import { useState } from 'react';
import { Button, Select } from '@/components/ui';
import type { SupplyDictionaryItem } from '@/api/supplyDictionaries';
import {
  guestsLabel,
  hotelSummary,
  mealsLabel,
  resetHotelSearch,
  type HotelSearchState,
} from '@/utils/hotelSearchQuery';
import { moscowToday } from '@/utils/homeCalendar';
import ChoiceChip from './ChoiceChip';
import DatesNightsField from './DatesNightsField';
import FilterGroup from './FilterGroup';
import FilterSheet from './FilterSheet';
import GuestsField from './GuestsField';
import { useDesktopBar, usePhoneLayout } from './useHotelLayout';
import { useFilterGroups } from './useFilterGroups';

type HotelGroupId = 'trip' | 'meals';

const HOTEL_PAGE_DEFAULTS: Record<HotelGroupId, boolean> = {
  trip: true,
  meals: false,
};

const HOTEL_SHEET_DEFAULTS: Record<HotelGroupId, boolean> = {
  trip: true,
  meals: false,
};

interface HotelSearchPanelProps {
  value: HotelSearchState;
  cities: SupplyDictionaryItem[];
  meals: SupplyDictionaryItem[];
  countryName: string;
  onChange: (next: HotelSearchState) => void;
  onSearch: (next?: HotelSearchState) => void;
  onReset: () => void;
}

function HotelFields({
  value,
  cities,
  meals,
  inline,
  groups,
  onToggle,
  onStepClosed,
  dismissKey,
  onChange,
}: {
  value: HotelSearchState;
  cities: SupplyDictionaryItem[];
  meals: SupplyDictionaryItem[];
  inline: boolean;
  groups: Record<HotelGroupId, boolean>;
  onToggle: (id: HotelGroupId) => void;
  onStepClosed: () => void;
  dismissKey: number;
  onChange: (next: HotelSearchState) => void;
}) {
  const desktop = useDesktopBar();
  const cityName = cities.find((item) => item.id === value.departureCityId)?.name ?? 'Город';
  const tripSummary = `${cityName}, ${hotelSummary(value.dateFrom, value.dateTo, value.nightsFrom, value.nightsTo)}, ${guestsLabel(value.adults, value.childAges)}`;

  return (
    <div className="space-y-3">
      <FilterGroup title="Поездка" summary={tripSummary} expanded={groups.trip} onToggle={() => onToggle('trip')}>
        <div className={desktop && !inline ? 'grid grid-cols-3 gap-3' : 'grid gap-3'}>
          <Select
            label="Откуда"
            value={value.departureCityId}
            onChange={(departureCityId) => onChange({ ...value, departureCityId })}
            options={cities.map((item) => ({ value: item.id, label: item.name }))}
          />
          <DatesNightsField
            mode="hotel"
            dateFrom={value.dateFrom}
            dateTo={value.dateTo}
            nightsFrom={value.nightsFrom}
            nightsTo={value.nightsTo}
            inline={inline}
            onChange={(next) => onChange({ ...value, ...next })}
            onClosed={() => onStepClosed()}
            dismissKey={dismissKey}
          />
          <GuestsField
            adults={value.adults}
            childAges={value.childAges}
            meals={value.meals}
            mealOptions={meals}
            showMeals={false}
            inline={inline}
            onChange={({ adults, childAges }) => onChange({ ...value, adults, childAges })}
            onClosed={onStepClosed}
            dismissKey={dismissKey}
          />
        </div>
      </FilterGroup>
      <FilterGroup
        title="Питание"
        summary={mealsLabel(value.meals, meals)}
        expanded={groups.meals}
        onToggle={() => onToggle('meals')}
      >
        <div className="flex flex-wrap gap-2">
          <ChoiceChip pressed={value.meals.length === 0} onClick={() => onChange({ ...value, meals: [] })}>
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
                  })
                }
              >
                {meal.name}
              </ChoiceChip>
            );
          })}
        </div>
      </FilterGroup>
    </div>
  );
}

export default function HotelSearchPanel({
  value,
  cities,
  meals,
  countryName,
  onChange,
  onSearch,
  onReset,
}: HotelSearchPanelProps) {
  const phone = usePhoneLayout();
  const [sheetOpen, setSheetOpen] = useState(false);
  const [draft, setDraft] = useState(value);
  const cityName = cities.find((item) => item.id === value.departureCityId)?.name ?? 'Город';
  const pageGroups = useFilterGroups(HOTEL_PAGE_DEFAULTS);
  const sheetGroups = useFilterGroups(HOTEL_SHEET_DEFAULTS);
  const [pageDismiss, setPageDismiss] = useState(0);
  const [sheetDismiss, setSheetDismiss] = useState(0);

  const resetPage = () => {
    onReset();
    pageGroups.reset();
    setPageDismiss((current) => current + 1);
  };

  if (phone) {
    return (
      <div className="space-y-3 rounded-[16px] bg-white p-3 shadow-card">
        <p className="text-sm text-dark">
          {cityName}, {countryName}
        </p>
        <p className="text-sm text-warm-gray">
          {hotelSummary(value.dateFrom, value.dateTo, value.nightsFrom, value.nightsTo)}, {guestsLabel(value.adults, value.childAges)}
        </p>
        <div className="flex flex-col gap-2 min-[360px]:flex-row min-[360px]:flex-wrap">
          <Button
            type="button"
            variant="secondary"
            className="min-h-11 min-w-0 flex-1 whitespace-nowrap px-3"
            onClick={() => {
              setDraft(value);
              sheetGroups.reset();
              setSheetOpen(true);
            }}
          >
            Фильтры
          </Button>
          <Button type="button" variant="secondary" className="min-h-11 min-w-0 flex-1 whitespace-nowrap px-3" onClick={resetPage}>
            Сбросить
          </Button>
          <Button
            type="button"
            className="min-h-11 min-w-0 flex-1 whitespace-nowrap px-3 min-[360px]:basis-full"
            onClick={() => onSearch()}
          >
            Найти предложения
          </Button>
        </div>
        <FilterSheet
          open={sheetOpen}
          title="Фильтры"
          applyLabel="Найти предложения"
          onClose={() => setSheetOpen(false)}
          onReset={() => {
            setDraft(resetHotelSearch(draft, moscowToday()));
            sheetGroups.reset();
            setSheetDismiss((current) => current + 1);
          }}
          onApply={() => {
            onChange(draft);
            setSheetOpen(false);
            onSearch(draft);
          }}
        >
          <HotelFields
            value={draft}
            cities={cities}
            meals={meals}
            inline
            groups={sheetGroups.open}
            onToggle={sheetGroups.toggle}
            onStepClosed={() => sheetGroups.autoOpen('meals')}
            dismissKey={sheetDismiss}
            onChange={setDraft}
          />
        </FilterSheet>
      </div>
    );
  }

  return (
    <div className="space-y-3 rounded-[16px] bg-white p-4 shadow-card">
      <HotelFields
        value={value}
        cities={cities}
        meals={meals}
        inline={false}
        groups={pageGroups.open}
        onToggle={pageGroups.toggle}
        onStepClosed={() => pageGroups.autoOpen('meals')}
        dismissKey={pageDismiss}
        onChange={onChange}
      />
      <div className="flex flex-wrap gap-2">
        <Button type="button" className="whitespace-nowrap" onClick={() => onSearch()}>
          Найти предложения
        </Button>
        <Button type="button" variant="secondary" className="whitespace-nowrap" onClick={resetPage}>
          Сбросить
        </Button>
      </div>
    </div>
  );
}
