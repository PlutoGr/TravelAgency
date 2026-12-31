export const PRICE_ON_REQUEST = 'цена по запросу поиска';

export const NIGHTS_BUCKETS = [
  { value: '1', label: '6–8 ночей' },
  { value: '2', label: '9–11 ночей' },
  { value: '3', label: '12–14 ночей' },
] as const;

export function availabilityLabel(value: string | null | undefined): string {
  switch (value) {
    case 'available':
      return 'Есть в наличии';
    case 'on_request':
      return 'По запросу';
    case 'none':
      return 'Нет мест';
    case 'unknown':
      return 'Наличие уточняется';
    default:
      return 'Наличие уточняется';
  }
}

export function nightsBucketLabel(bucket: number): string {
  return NIGHTS_BUCKETS.find((item) => item.value === String(bucket))?.label ?? `${bucket}`;
}

export function normalizePlace(value: string): string {
  return value.trim().toLocaleLowerCase('ru').replace(/ё/g, 'е').replace(/\s+/g, ' ');
}

export function todayIso(now = new Date()): string {
  const year = now.getFullYear();
  const month = String(now.getMonth() + 1).padStart(2, '0');
  const day = String(now.getDate()).padStart(2, '0');
  return `${year}-${month}-${day}`;
}

export function addDaysIso(iso: string, days: number): string {
  const [year, month, day] = iso.split('-').map(Number);
  const date = new Date(year!, month! - 1, day!);
  date.setDate(date.getDate() + days);
  const y = date.getFullYear();
  const m = String(date.getMonth() + 1).padStart(2, '0');
  const d = String(date.getDate()).padStart(2, '0');
  return `${y}-${m}-${d}`;
}

export function daysBetween(from: string, to: string): number {
  const start = new Date(`${from}T00:00:00`);
  const end = new Date(`${to}T00:00:00`);
  return Math.round((end.getTime() - start.getTime()) / 86_400_000);
}
