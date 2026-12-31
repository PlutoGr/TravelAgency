import { useState } from 'react';
import { Button, Select } from '@/components/ui';
import type { SupplyDictionaryItem } from '@/api/supplyDictionaries';
import { guestsLabel, hotelSummary, resetHotelSearch, type HotelSearchState } from '@/utils/hotelSearchQuery';
import { moscowToday } from '@/utils/homeCalendar';
import ChoiceChip from './ChoiceChip';
import DatesNightsField from './DatesNightsField';
import FilterSheet from './FilterSheet';
import GuestsField from './GuestsField';
import { useDesktopBar, usePhoneLayout } from './useHotelLayout';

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
  onChange,
}: {
  value: HotelSearchState;
  cities: SupplyDictionaryItem[];
  meals: SupplyDictionaryItem[];
  inline: boolean;
  onChange: (next: HotelSearchState) => void;
}) {
  const desktop = useDesktopBar();
  return (
    <div className="space-y-3">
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
        />
        <GuestsField
          adults={value.adults}
          childAges={value.childAges}
          meals={value.meals}
          mealOptions={meals}
          showMeals={false}
          inline={inline}
          onChange={({ adults, childAges }) => onChange({ ...value, adults, childAges })}
        />
      </div>
      <div>
        <p className="mb-1.5 text-xs font-medium text-primary">Питание</p>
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
      </div>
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

  if (phone) {
    return (
      <div className="space-y-3 rounded-[16px] bg-white p-3 shadow-card">
        <p className="text-sm text-dark">
          {cityName}, {countryName}
        </p>
        <p className="text-sm text-warm-gray">
          {hotelSummary(value.dateFrom, value.dateTo, value.nightsFrom, value.nightsTo)}, {guestsLabel(value.adults, value.childAges)}
        </p>
        <div className="flex flex-wrap gap-2">
          <Button
            type="button"
            variant="secondary"
            className="min-h-11 flex-1"
            onClick={() => {
              setDraft(value);
              setSheetOpen(true);
            }}
          >
            Фильтры
          </Button>
          <Button type="button" className="min-h-11 flex-1" onClick={() => onSearch()}>
            Найти предложения
          </Button>
        </div>
        <FilterSheet
          open={sheetOpen}
          title="Фильтры"
          applyLabel="Найти предложения"
          onClose={() => setSheetOpen(false)}
          onReset={() => setDraft(resetHotelSearch(draft, moscowToday()))}
          onApply={() => {
            onChange(draft);
            setSheetOpen(false);
            onSearch(draft);
          }}
        >
          <HotelFields value={draft} cities={cities} meals={meals} inline onChange={setDraft} />
        </FilterSheet>
      </div>
    );
  }

  return (
    <div className="space-y-3 rounded-[16px] bg-white p-4 shadow-card">
      <div className="flex flex-wrap items-end gap-3">
        <div className="min-w-0 flex-1">
          <HotelFields value={value} cities={cities} meals={meals} inline={false} onChange={onChange} />
        </div>
      </div>
      <div className="flex flex-wrap gap-2">
        <Button type="button" onClick={() => onSearch()}>
          Найти предложения
        </Button>
        <Button type="button" variant="secondary" onClick={onReset}>
          Сбросить
        </Button>
      </div>
    </div>
  );
}
