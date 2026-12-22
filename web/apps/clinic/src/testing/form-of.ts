import { FormDefinition, FormItem } from '@clinic-intake/form-engine';

/** A form for a test. */
export function formOf(item: readonly FormItem[]): FormDefinition {
  return {
    resourceType: 'Questionnaire',
    url: 'https://example.org/clinic-intake/fhir/Questionnaire/test',
    version: '1',
    title: 'Test form',
    status: 'active',
    extension: [],
    item,
  };
}
