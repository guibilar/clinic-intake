/** The C# engine has the same codes. The fixtures in `contracts/` keep them equal. */
export type AnswerErrorCode =
  | 'answer.above_maximum'
  | 'answer.below_minimum'
  | 'answer.disabled'
  | 'answer.duplicate_item'
  | 'answer.duplicate_option'
  | 'answer.in_future'
  | 'answer.invalid_code'
  | 'answer.invalid_date'
  | 'answer.not_allowed'
  | 'answer.number_too_large'
  | 'answer.required'
  | 'answer.too_long'
  | 'answer.too_many'
  | 'answer.too_many_decimals'
  | 'answer.unknown_item'
  | 'answer.unknown_option'
  | 'answer.wrong_type';

export interface AnswerError {
  readonly code: AnswerErrorCode;
  readonly linkId: string;
}
