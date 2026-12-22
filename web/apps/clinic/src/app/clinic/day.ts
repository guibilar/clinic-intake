/**
 * The start of a day in the time zone of the browser, as a point in time. Undefined for a text that is not a date,
 * also for a year that somebody is still typing.
 */
export function startOfDay(date: string | undefined, daysLater = 0): string | undefined {
  if (!date || !/^\d{4}-\d\d-\d\d$/.test(date) || date < '1900') return undefined;
  const start = new Date(`${date}T00:00:00`);
  if (Number.isNaN(start.getTime())) return undefined;
  // Not 24 hours, because a day can have 23 or 25 of them.
  start.setDate(start.getDate() + daysLater);
  return start.toISOString();
}
