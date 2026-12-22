export type MatchRange = { start: number; end: number };

/** Подстрока без учёта регистра, как ILIKE на сервере: «е» и «ё» не равны. */
export function matchRanges(text: string, query: string): MatchRange[] {
  const needle = query.trim().toLowerCase();
  if (!needle || text === '') return [];
  const hay = text.toLowerCase();
  if (hay.length !== text.length) {
    return matchRangesByScan(text, needle);
  }
  const ranges: MatchRange[] = [];
  let from = 0;
  while (from <= hay.length - needle.length) {
    const at = hay.indexOf(needle, from);
    if (at < 0) break;
    ranges.push({ start: at, end: at + needle.length });
    from = at + needle.length;
  }
  return ranges;
}

function matchRangesByScan(text: string, needle: string): MatchRange[] {
  const ranges: MatchRange[] = [];
  const lowerNeedle = needle;
  for (let i = 0; i <= text.length - 1; i += 1) {
    const slice = text.slice(i, i + needle.length);
    if (slice.length < needle.length) break;
    if (slice.toLowerCase() === lowerNeedle) {
      ranges.push({ start: i, end: i + slice.length });
      i += slice.length - 1;
    }
  }
  return ranges;
}

export function textHasMatch(text: string, query: string): boolean {
  return matchRanges(text, query).length > 0;
}
