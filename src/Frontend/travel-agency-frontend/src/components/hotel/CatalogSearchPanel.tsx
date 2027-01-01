import { useMemo } from 'react';
import { Button } from '@/components/ui';
import type { SupplyDictionaryItem } from '@/api/supplyDictionaries';
import {
  catalogSummary,
  guestsLabel,
  mealsLabel,
  quickCountries,
  resetCatalogExtras,
  starsLabel,
  type CatalogSearchState,
} from '@/utils/hotelSearchQuery';
import { moscowToday } from '@/utils/homeCalendar';
import ChoiceChip from './ChoiceChip';
import DatesNightsField from './DatesNightsField';
import FilterCardGrid from './FilterCardGrid';
import GuestsField from './GuestsField';
import { usePhoneLayout } from './useHotelLayout';
import { useFilterCards } from './useFilterCards';

const CATALOG_ORDER = ['from', 'to', 'when', 'who', 'resort', 'stars', 'meals'] as const;

const HINT_IDLE = 'Нажмите на любую карточку или начните с «Откуда»';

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
  const cards = useFilterCards(CATALOG_ORDER);
  const today = moscowToday();
  const chips = useMemo(() => quickCountries(countries), [countries]);
  const countryResorts = resorts.filter((item) => item.parentId === value.countryId);
  const cityName = cities.find((item) => item.id === value.departureCityId)?.name ?? 'Город';
  const countryName = countries.find((item) => item.id === value.countryId)?.name ?? 'Страна';
  const resortName = countryResorts.find((item) => item.id === value.resortId)?.name ?? 'Все курорты';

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
    cards.reset();
  };

  const chooseAndAdvance = (next: CatalogSearchState) => {
    onChange(next);
    cards.next();
  };

  return (
    <FilterCardGrid
      phone={phone}
      order={CATALOG_ORDER}
      openId={cards.openId}
      hintIdle={HINT_IDLE}
      onToggle={cards.toggle}
      onClose={cards.close}
      onNext={cards.next}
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
                    onClick={() => chooseAndAdvance({ ...value, departureCityId: city.id, page: 1 })}
                  >
                    {city.name}
                  </ChoiceChip>
                ))}
              </div>
            ),
          },
          {
            id: 'to',
            title: 'Куда',
            value: countryName,
            content: (
              <div className="flex flex-wrap gap-2">
                {countries.map((country) => (
                  <ChoiceChip
                    key={country.id}
                    pressed={value.countryId === country.id}
                    onClick={() =>
                      chooseAndAdvance({ ...value, countryId: country.id, resortId: '', page: 1 })
                    }
                  >
                    {country.name}
                  </ChoiceChip>
                ))}
              </div>
            ),
          },
          {
            id: 'when',
            title: 'Когда',
            value: catalogSummary(value.weekFrom, value.nightsBucket),
            content: (
              <DatesNightsField
                mode="catalog"
                weekFrom={value.weekFrom}
                nightsBucket={value.nightsBucket}
                onChange={({ weekFrom, nightsBucket }) => onChange({ ...value, weekFrom, nightsBucket, page: 1 })}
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
                catalogHint
                onChange={({ adults, childAges }) => onChange({ ...value, adults, childAges, page: 1 })}
              />
            ),
          },
        ],
        [
          {
            id: 'resort',
            title: 'Курорт и страны',
            value: resortName,
            size: 'm',
            content: (
              <div className="space-y-4">
                <div>
                  <p className="mb-2 text-xs font-semibold text-primary">Курорт</p>
                  <div className="flex flex-wrap gap-2">
                    <ChoiceChip
                      pressed={!value.resortId}
                      onClick={() => chooseAndAdvance({ ...value, resortId: '', page: 1 })}
                    >
                      Все курорты
                    </ChoiceChip>
                    {countryResorts.map((resort) => (
                      <ChoiceChip
                        key={resort.id}
                        pressed={value.resortId === resort.id}
                        onClick={() => chooseAndAdvance({ ...value, resortId: resort.id, page: 1 })}
                      >
                        {resort.name}
                      </ChoiceChip>
                    ))}
                  </div>
                </div>
                <div>
                  <p className="mb-2 text-xs font-semibold text-primary">Страна</p>
                  <div className="flex flex-wrap gap-2">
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
                </div>
              </div>
            ),
          },
          {
            id: 'stars',
            title: 'Звёзды',
            value: starsLabel(value.stars),
            content: (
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
                    onClick={() => chooseAndAdvance({ ...value, stars: item.value, page: 1 })}
                  >
                    {item.label}
                  </ChoiceChip>
                ))}
              </div>
            ),
          },
          {
            id: 'meals',
            title: 'Питание',
            value: mealsLabel(value.meals, meals),
            content: (
              <div className="space-y-3">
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
                <p className="text-xs text-warm-gray">Учитываются при поиске предложений в отеле</p>
              </div>
            ),
          },
        ],
      ]}
      footer={
        <Button type="button" variant="secondary" className="min-h-11 w-full whitespace-nowrap md:w-auto" onClick={resetPage}>
          Сбросить
        </Button>
      }
    />
  );
}
