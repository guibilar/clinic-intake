/**
 * The start of a day in the time zone of the browser, as a point in time. Undefined for a text that is not a date,
 * also for a year that somebody is still typing.
 */
export function startOfDay(date: string | undefined, daysLater = 0): string | undefined {
  const [, year = 0, month = 0, day = 0] =
    /^(\d{4})-(\d\d)-(\d\d)$/.exec(date ?? '')?.map(Number) ?? [];
  if (year < 1900) return undefined;
  const isReal = new Date(Date.UTC(year, month - 1, day)).toISOString().startsWith(date ?? '');
  // One step from the numbers, because a day can have 23 or 25 hours, and in some places a day starts at one o'clock.
  return isReal ? new Date(year, month - 1, day + daysLater).toISOString() : undefined;
}
