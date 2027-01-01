import { Button } from '@/components/ui';
import type { SupplyDictionaryItem } from '@/api/supplyDictionaries';
import {
  guestsLabel,
  hotelSummary,
  mealsLabel,
  type HotelSearchState,
} from '@/utils/hotelSearchQuery';
import ChoiceChip from './ChoiceChip';
import DatesNightsField from './DatesNightsField';
import FilterCardGrid from './FilterCardGrid';
import GuestsField from './GuestsField';
import { usePhoneLayout } from './useHotelLayout';
import { useFilterCards } from './useFilterCards';

const HOTEL_ORDER = ['from', 'when', 'who', 'meals'] as const;

const HINT_IDLE = 'Нажмите на любую карточку или начните с «Откуда»';

interface HotelSearchPanelProps {
  value: HotelSearchState;
  cities: SupplyDictionaryItem[];
  meals: SupplyDictionaryItem[];
  countryName: string;
  onChange: (next: HotelSearchState) => void;
  onSearch: (next?: HotelSearchState) => void;
  onReset: () => void;
}

export default function HotelSearchPanel({
  value,
  cities,
  meals,
  onChange,
  onSearch,
  onReset,
}: HotelSearchPanelProps) {
  const phone = usePhoneLayout();
  const cards = useFilterCards(HOTEL_ORDER);
  const cityName = cities.find((item) => item.id === value.departureCityId)?.name ?? 'Город';

  const resetPage = () => {
    onReset();
    cards.reset();
  };

  const searchNow = () => {
    cards.close();
    onSearch();
  };

  return (
    <FilterCardGrid
      phone={phone}
      order={HOTEL_ORDER}
      openId={cards.openId}
      hintIdle={HINT_IDLE}
      onToggle={cards.toggle}
      onClose={cards.close}
      onNext={cards.next}
      lastAction={{ label: 'Найти предложения', onClick: searchNow }}
      rows={[
        [
          {
            id: 'from',
            title: 'Откуда',
            value: cityName,
            content: (
              <div className="flex flex-wrap gap-2">
                {cities.map((city) => (
                  <ChoiceChip
                    key={city.id}
                    pressed={value.departureCityId === city.id}
                    onClick={() => {
                      onChange({ ...value, departureCityId: city.id });
                      cards.next();
                    }}
                  >
                    {city.name}
                  </ChoiceChip>
                ))}
              </div>
            ),
          },
          {
            id: 'when',
            title: 'Когда',
            value: hotelSummary(value.dateFrom, value.dateTo, value.nightsFrom, value.nightsTo),
            content: (
              <DatesNightsField
                mode="hotel"
                dateFrom={value.dateFrom}
                dateTo={value.dateTo}
                nightsFrom={value.nightsFrom}
                nightsTo={value.nightsTo}
                onChange={(next) => onChange({ ...value, ...next })}
              />
            ),
          },
          {
            id: 'who',
            title: 'Кто едет',
            value: guestsLabel(value.adults, value.childAges),
            content: (
              <GuestsField
                adults={value.adults}
                childAges={value.childAges}
                meals={value.meals}
                mealOptions={meals}
                onChange={({ adults, childAges }) => onChange({ ...value, adults, childAges })}
              />
            ),
          },
          {
            id: 'meals',
            title: 'Питание',
            value: mealsLabel(value.meals, meals),
            content: (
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
            ),
          },
        ],
      ]}
      footer={
        <>
          <Button
            type="button"
            variant="secondary"
            className="min-h-11 w-full whitespace-nowrap md:w-auto"
            onClick={resetPage}
          >
            Сбросить
          </Button>
          <Button type="button" className="min-h-11 w-full whitespace-nowrap md:w-auto" onClick={() => onSearch()}>
            Найти предложения
          </Button>
        </>
      }
    />
  );
}
