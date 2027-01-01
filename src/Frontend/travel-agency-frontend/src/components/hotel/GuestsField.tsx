import { useEffect, useId, useRef, useState } from 'react';
import SearchPopup from '@/components/common/SearchPopup';
import { useWideScreen } from '@/components/common/useWideScreen';
import type { SupplyDictionaryItem } from '@/api/supplyDictionaries';
import { guestsLabel } from '@/utils/hotelSearchQuery';
import ChoiceChip from './ChoiceChip';
import SearchFieldButton from './SearchFieldButton';

interface GuestsFieldProps {
  adults: number;
  childAges: number[];
  meals: string[];
  mealOptions: SupplyDictionaryItem[];
  showMeals?: boolean;
  catalogHint?: boolean;
  inline?: boolean;
  onChange: (next: { adults: number; childAges: number[]; meals: string[] }) => void;
  onClosed?: () => void;
  dismissKey?: number;
}

export default function GuestsField({
  adults,
  childAges,
  meals,
  mealOptions,
  showMeals = true,
  catalogHint = false,
  inline = false,
  onChange,
  onClosed,
  dismissKey,
}: GuestsFieldProps) {
  const wide = useWideScreen();
  const popupId = useId();
  const anchorRef = useRef<HTMLDivElement>(null);
  const buttonRef = useRef<HTMLButtonElement>(null);
  const [open, setOpen] = useState(false);
  const dismissSeen = useRef(dismissKey);
  const label = showMeals && catalogHint ? 'Туристы и питание' : 'Туристы';

  function close() {
    setOpen(false);
    buttonRef.current?.focus();
    onClosed?.();
  }

  function toggle() {
    if (open) {
      close();
      return;
    }
    setOpen(true);
  }

  useEffect(() => {
    if (dismissKey === undefined || dismissSeen.current === dismissKey) return;
    dismissSeen.current = dismissKey;
    setOpen(false);
  }, [dismissKey]);

  const mealText =
    meals.length === 0
      ? 'любое питание'
      : mealOptions
          .filter((item) => meals.includes(item.id))
          .map((item) => item.name)
          .join(', ');

  const panel = (
    <div className="space-y-4 p-2">
      <div className="flex items-center justify-between gap-3">
        <span className="text-sm text-dark">Взрослые</span>
        <div className="flex items-center gap-2">
          <button
            type="button"
            aria-label="Убрать взрослого"
            className="min-h-11 min-w-11 rounded-[12px] border border-sand"
            disabled={adults <= 1}
            onClick={() => onChange({ adults: Math.max(1, adults - 1), childAges, meals })}
          >
            −
          </button>
          <span className="w-6 text-center">{adults}</span>
          <button
            type="button"
            aria-label="Добавить взрослого"
            className="min-h-11 min-w-11 rounded-[12px] border border-sand"
            disabled={adults >= 6}
            onClick={() => onChange({ adults: Math.min(6, adults + 1), childAges, meals })}
          >
            +
          </button>
        </div>
      </div>
      {childAges.map((age, index) => (
        <label key={index} className="flex items-center justify-between gap-3 text-sm text-dark">
          Возраст ребёнка {index + 1}
          <select
            aria-label={`Возраст ребёнка ${index + 1}`}
            value={age}
            onChange={(event) =>
              onChange({
                adults,
                childAges: childAges.map((item, i) => (i === index ? Number(event.target.value) : item)),
                meals,
              })
            }
            className="min-h-11 rounded-[12px] border border-sand px-3"
          >
            {Array.from({ length: 18 }, (_, value) => (
              <option key={value} value={value}>
                {value}
              </option>
            ))}
          </select>
        </label>
      ))}
      <div className="flex flex-wrap gap-2">
        {childAges.length < 3 ? (
          <button
            type="button"
            className="min-h-11 rounded-[12px] border border-sand px-3 text-sm"
            onClick={() => onChange({ adults, childAges: [...childAges, 7], meals })}
          >
            Добавить ребёнка
          </button>
        ) : null}
        {childAges.length > 0 ? (
          <button
            type="button"
            className="min-h-11 rounded-[12px] border border-sand px-3 text-sm"
            onClick={() => onChange({ adults, childAges: childAges.slice(0, -1), meals })}
          >
            Убрать ребёнка
          </button>
        ) : null}
      </div>
      {showMeals ? (
        <div>
          <p className="mb-2 text-sm font-medium text-dark">Питание</p>
          <div className="flex flex-wrap gap-2">
            <ChoiceChip pressed={meals.length === 0} onClick={() => onChange({ adults, childAges, meals: [] })}>
              Любое питание
            </ChoiceChip>
            {mealOptions.map((meal) => {
              const pressed = meals.includes(meal.id);
              return (
                <ChoiceChip
                  key={meal.id}
                  pressed={pressed}
                  onClick={() =>
                    onChange({
                      adults,
                      childAges,
                      meals: pressed ? meals.filter((id) => id !== meal.id) : [...meals, meal.id],
                    })
                  }
                >
                  {meal.name}
                </ChoiceChip>
              );
            })}
          </div>
        </div>
      ) : null}
      {catalogHint ? (
        <p className="text-xs text-warm-gray">Учитываются при поиске предложений в отеле</p>
      ) : null}
    </div>
  );

  return (
    <div ref={anchorRef} className="min-w-0">
      <SearchFieldButton
        ref={buttonRef}
        label={label}
        value={showMeals ? `${guestsLabel(adults, childAges)}, ${mealText}` : guestsLabel(adults, childAges)}
        aria-expanded={open}
        onClick={toggle}
      />
      {open && inline ? <div className="mt-2 rounded-[16px] border border-sand bg-cream">{panel}</div> : null}
      {open && !inline ? (
        <SearchPopup id={popupId} wide={wide} anchorRef={anchorRef} dialog label={label} onClose={close}>
          {panel}
        </SearchPopup>
      ) : null}
    </div>
  );
}
