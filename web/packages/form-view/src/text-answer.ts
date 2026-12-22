import { Answer } from '@clinic-intake/form-engine';

/** The text of a field for a text, a number, or a date. */
export function textOf(answer: Answer | undefined): string {
  const value =
    answer?.valueString ?? answer?.valueDate ?? answer?.valueInteger ?? answer?.valueDecimal ?? '';
  return String(value);
}

/** The value of a text, or null when it is empty or has none, such as "ten" for a number. */
export function toAnswer(type: string, text: string): Answer | null {
  const trimmed = text.trim();
  if (trimmed === '') return null;
  switch (type) {
    case 'integer':
      return /^-?\d{1,15}$/.test(trimmed) ? { valueInteger: Number(trimmed) } : null;
    case 'decimal':
      return /^-?\d{1,15}([.,]\d{1,15})?$/.test(trimmed)
        ? { valueDecimal: Number(trimmed.replace(',', '.')) }
        : null;
    case 'date':
      return { valueDate: trimmed };
    default:
      // The API refuses this character, which only a paste can contain.
      return { valueString: text.replaceAll('\0', '') };
  }
}
