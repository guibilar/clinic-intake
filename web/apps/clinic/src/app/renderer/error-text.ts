import { FormItem } from '@clinic-intake/form-engine';
import { limitOf, QuestionError } from './form-state';

/** Tells the patient what to do, not which rule failed. */
export function errorText(error: QuestionError, item: FormItem): string {
  const isDate = item.type === 'date';
  const limit = (name: 'minValue' | 'maxValue') => {
    const value = limitOf(item, name) ?? '';
    return isDate ? formatDate(value) : value;
  };
  switch (error) {
    case 'answer.required':
      return item.type === 'choice' || item.type === 'boolean'
        ? 'Choose an answer.'
        : 'Enter an answer.';
    case 'answer.duplicate_option':
      return 'The same answer is there twice. Remove one of them.';
    case 'answer.above_maximum':
      return isDate
        ? `Enter a date that is not after ${limit('maxValue')}.`
        : `Enter ${limit('maxValue')} or less.`;
    case 'answer.below_minimum':
      return isDate
        ? `Enter a date that is not before ${limit('minValue')}.`
        : `Enter ${limit('minValue')} or more.`;
    case 'answer.in_future':
      return 'Enter a date that is not in the future.';
    case 'answer.too_long':
      return `Use ${String(item.maxLength)} characters or fewer.`;
    case 'answer.too_many_decimals':
      return 'Use fewer digits after the decimal point.';
    case 'answer.number_too_large':
      return 'Enter a smaller number.';
    case 'answer.invalid_date':
      return 'Enter a real date.';
    case 'unreadable':
      return isDate
        ? 'Enter a complete date.'
        : item.type === 'integer'
          ? 'Enter a whole number, such as 12.'
          : 'Enter a number, such as 12.5.';
    case 'unsupported':
      return 'This page cannot show a question that needs an answer. Please contact the clinic.';
    default:
      return 'Answer this question again.';
  }
}

/** Dates have no time zone, so they are shown in the one in which they are read. */
export function formatDate(date: string): string {
  const time = Date.parse(`${date}T00:00:00Z`);
  return Number.isNaN(time)
    ? date
    : new Intl.DateTimeFormat('en-GB', { dateStyle: 'long', timeZone: 'UTC' }).format(time);
}
