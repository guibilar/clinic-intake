/** A published form: the subset of the FHIR R4 Questionnaire in `contracts/form-definition.schema.json`. */
export interface FormDefinition {
  readonly resourceType: 'Questionnaire';
  readonly url: string;
  readonly version: string;
  readonly title: string;
  readonly status: 'active';
  readonly extension: readonly Extension[];
  readonly item: readonly FormItem[];
}

export type ItemType =
  | 'group'
  | 'display'
  | 'boolean'
  | 'integer'
  | 'decimal'
  | 'date'
  | 'string'
  | 'text'
  | 'choice'
  | 'open-choice';

export interface FormItem {
  readonly linkId: string;
  readonly type: ItemType;
  readonly text: string;
  readonly required?: boolean;
  readonly repeats?: boolean;
  readonly maxLength?: number;
  readonly answerOption?: readonly AnswerOption[];
  readonly enableWhen?: readonly Condition[];
  readonly enableBehavior?: 'all' | 'any';
  readonly item?: readonly FormItem[];
  readonly extension?: readonly Extension[];
}

export interface AnswerOption {
  readonly valueCoding: Coding;
}

export interface Coding {
  readonly system?: string;
  readonly code: string;
  readonly display?: string;
}

export type Operator = 'exists' | '=' | '!=' | '>' | '<' | '>=' | '<=';

export interface Condition {
  readonly question: string;
  readonly operator: Operator;
  readonly answerBoolean?: boolean;
  readonly answerInteger?: number;
  readonly answerDecimal?: number;
  readonly answerDate?: string;
  readonly answerString?: string;
  readonly answerCoding?: Coding;
}

export interface Extension {
  readonly url: string;
  readonly valueInteger?: number;
  readonly valueDecimal?: number;
  readonly valueDate?: string;
  readonly valueString?: string;
  readonly valueCode?: string;
  readonly valueBoolean?: boolean;
  readonly valueCoding?: Coding;
  readonly extension?: readonly Extension[];
}

/** One item of a FHIR R4 QuestionnaireResponse. */
export interface ResponseItem {
  readonly linkId: string;
  readonly item?: readonly ResponseItem[];
  readonly answer?: readonly Answer[];
}

/** One answer. A valid one has exactly one value. */
export interface Answer {
  readonly valueBoolean?: boolean;
  readonly valueInteger?: number;
  readonly valueDecimal?: number;
  readonly valueDate?: string;
  readonly valueString?: string;
  readonly valueCoding?: Coding;
}
