import { useState } from 'react';
import DateRangeCalendar from '@/components/common/DateRangeCalendar';
import { addCalendarDays, moscowToday } from '@/utils/homeCalendar';
import { NIGHTS_BUCKETS } from '@/utils/supplyLabels';
import {
  WEEK_ANY,
  nearestCatalogWeek,
  weekRangeFromDate,
} from '@/utils/hotelSearchQuery';
import ChoiceChip from './ChoiceChip';

interface CatalogDatesNightsProps {
  mode: 'catalog';
  weekFrom: string;
  nightsBucket: string;
  onChange: (next: { weekFrom: string; nightsBucket: string }) => void;
}

interface HotelDatesNightsProps {
  mode: 'hotel';
  dateFrom: string;
  dateTo: string;
  nightsFrom: number;
  nightsTo: number;
  onChange: (next: { dateFrom: string; dateTo: string; nightsFrom: number; nightsTo: number }) => void;
}

type DatesNightsFieldProps = CatalogDatesNightsProps | HotelDatesNightsProps;

export default function DatesNightsField(props: DatesNightsFieldProps) {
  const [picking, setPicking] = useState<{ from?: string; to?: string } | null>(null);
  const today = moscowToday();
  const nearest = nearestCatalogWeek(today);
  const nextMonday = addCalendarDays(nearest.monday, 7);

  if (props.mode === 'catalog') {
    return (
      <div className="flex flex-col gap-4 xl:flex-row xl:items-start">
        <div className="min-w-0 flex-1 space-y-4">
          <div>
            <p className="mb-2 text-xs font-semibold text-primary">Неделя вылета</p>
            <div className="flex flex-wrap gap-2">
              <ChoiceChip
                pressed={props.weekFrom === nearest.monday}
                onClick={() => props.onChange({ weekFrom: nearest.monday, nightsBucket: props.nightsBucket })}
              >
                Эта неделя
              </ChoiceChip>
              <ChoiceChip
                pressed={props.weekFrom === nextMonday}
                onClick={() => props.onChange({ weekFrom: nextMonday, nightsBucket: props.nightsBucket })}
              >
                Следующая неделя
              </ChoiceChip>
              <ChoiceChip
                pressed={props.weekFrom === addCalendarDays(nextMonday, 7)}
                onClick={() =>
                  props.onChange({ weekFrom: addCalendarDays(nextMonday, 7), nightsBucket: props.nightsBucket })
                }
              >
                Через две недели
              </ChoiceChip>
              <ChoiceChip
                pressed={props.weekFrom === WEEK_ANY}
                onClick={() => props.onChange({ weekFrom: WEEK_ANY, nightsBucket: props.nightsBucket })}
              >
                Любые даты
              </ChoiceChip>
            </div>
          </div>
          <div>
            <p className="mb-2 text-xs font-semibold text-primary">Ночей</p>
            <div className="flex flex-wrap gap-2">
              <ChoiceChip
                pressed={!props.nightsBucket}
                onClick={() => props.onChange({ weekFrom: props.weekFrom, nightsBucket: '' })}
              >
                Любая длительность
              </ChoiceChip>
              {NIGHTS_BUCKETS.map((item) => (
                <ChoiceChip
                  key={item.value}
                  pressed={props.nightsBucket === item.value}
                  onClick={() => props.onChange({ weekFrom: props.weekFrom, nightsBucket: item.value })}
                >
                  {item.label}
                </ChoiceChip>
              ))}
            </div>
          </div>
          <p className="text-xs text-warm-gray">Неделя и длительность определяют цену «от» в каталоге.</p>
        </div>
        <div className="min-w-0 max-w-full overflow-x-auto">
        <DateRangeCalendar
          key={props.weekFrom}
          mode="week"
          value={
            props.weekFrom === WEEK_ANY
              ? {}
              : { from: weekRangeFromDate(props.weekFrom).monday, to: weekRangeFromDate(props.weekFrom).sunday }
          }
          minDate={today}
          onChange={(range) => {
            if (!range.from) {
              props.onChange({ weekFrom: WEEK_ANY, nightsBucket: props.nightsBucket });
              return;
            }
            props.onChange({ weekFrom: weekRangeFromDate(range.from).monday, nightsBucket: props.nightsBucket });
          }}
          onClose={() => undefined}
          showReset={false}
        />
        </div>
      </div>
    );
  }

  return (
    <div className="flex flex-col gap-4 xl:flex-row xl:items-start">
      <div className="min-w-0 flex-1 space-y-4">
        <div className="flex flex-wrap gap-2">
          <ChoiceChip
            pressed={props.dateFrom === today && props.dateTo === addCalendarDays(today, 6)}
            onClick={() =>
              props.onChange({
                dateFrom: today,
                dateTo: addCalendarDays(today, 6),
                nightsFrom: props.nightsFrom,
                nightsTo: props.nightsTo,
              })
            }
          >
            Ближайшие 7 дней
          </ChoiceChip>
          <ChoiceChip
            pressed={props.dateFrom === nearest.displayFrom && props.dateTo === nearest.sunday}
            onClick={() =>
              props.onChange({
                dateFrom: nearest.displayFrom,
                dateTo: nearest.sunday,
                nightsFrom: props.nightsFrom,
                nightsTo: props.nightsTo,
              })
            }
          >
            Эта неделя
          </ChoiceChip>
          <ChoiceChip
            pressed={
              props.dateFrom === addCalendarDays(nearest.monday, 7) &&
              props.dateTo === addCalendarDays(nearest.sunday, 7)
            }
            onClick={() =>
              props.onChange({
                dateFrom: addCalendarDays(nearest.monday, 7),
                dateTo: addCalendarDays(nearest.sunday, 7),
                nightsFrom: props.nightsFrom,
                nightsTo: props.nightsTo,
              })
            }
          >
            Следующая неделя
          </ChoiceChip>
        </div>
        <div>
          <p className="mb-2 text-xs font-semibold text-primary">Ночей</p>
          <div className="flex flex-wrap gap-2">
            {NIGHTS_BUCKETS.map((item) => {
              const from = item.value === '1' ? 6 : item.value === '2' ? 9 : 12;
              const to = item.value === '1' ? 8 : item.value === '2' ? 11 : 14;
              return (
                <ChoiceChip
                  key={item.value}
                  pressed={props.nightsFrom === from && props.nightsTo === to}
                  onClick={() =>
                    props.onChange({
                      dateFrom: props.dateFrom,
                      dateTo: props.dateTo,
                      nightsFrom: from,
                      nightsTo: to,
                    })
                  }
                >
                  {item.label}
                </ChoiceChip>
              );
            })}
            <ChoiceChip
              pressed={props.nightsFrom === 7 && props.nightsTo === 7}
              onClick={() =>
                props.onChange({
                  dateFrom: props.dateFrom,
                  dateTo: props.dateTo,
                  nightsFrom: 7,
                  nightsTo: 7,
                })
              }
            >
              Точно 7
            </ChoiceChip>
          </div>
        </div>
        <div className="grid grid-cols-2 gap-3">
          <label className="text-sm text-dark">
            Ночей от
            <input
              aria-label="Ночей от"
              type="number"
              min={1}
              max={30}
              value={props.nightsFrom}
              onChange={(event) =>
                props.onChange({
                  dateFrom: props.dateFrom,
                  dateTo: props.dateTo,
                  nightsFrom: Number(event.target.value),
                  nightsTo: props.nightsTo,
                })
              }
              className="mt-1 min-h-11 w-full rounded-[12px] border border-sand px-3"
            />
          </label>
          <label className="text-sm text-dark">
            Ночей до
            <input
              aria-label="Ночей до"
              type="number"
              min={1}
              max={30}
              value={props.nightsTo}
              onChange={(event) =>
                props.onChange({
                  dateFrom: props.dateFrom,
                  dateTo: props.dateTo,
                  nightsFrom: props.nightsFrom,
                  nightsTo: Number(event.target.value),
                })
              }
              className="mt-1 min-h-11 w-full rounded-[12px] border border-sand px-3"
            />
          </label>
        </div>
      </div>
      <div className="min-w-0 max-w-full overflow-x-auto">
        <DateRangeCalendar
          mode="range"
          value={picking ?? { from: props.dateFrom, to: props.dateTo }}
          minDate={today}
          maxDate={addCalendarDays(today, 365)}
          onChange={(range) => {
            if (!range.from) {
              setPicking(null);
              return;
            }
            if (!range.to) {
              setPicking({ from: range.from });
              return;
            }
            setPicking(null);
            props.onChange({
              dateFrom: range.from,
              dateTo: range.to,
              nightsFrom: props.nightsFrom,
              nightsTo: props.nightsTo,
            });
          }}
          onClose={() => undefined}
          showReset={false}
        />
      </div>
    </div>
  );
}
