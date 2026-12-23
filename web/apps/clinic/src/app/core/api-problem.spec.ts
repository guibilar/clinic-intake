import { HttpErrorResponse } from '@angular/common/http';
import { toApiProblem } from './api-problem';

describe('toApiProblem', () => {
  it('takes the trace ID from Problem Details', () => {
    const error = new HttpErrorResponse({ status: 500, error: { traceId: 'abc' } });
    expect(toApiProblem(error)).toEqual({ unreachable: false, traceId: 'abc', code: '' });
  });

  it.each([0, 502, 504])(
    'says that the API is unreachable for status %i without a trace ID',
    (status) => {
      const error = new HttpErrorResponse({ status, error: '<html></html>' });
      expect(toApiProblem(error)).toEqual({ unreachable: true, traceId: null, code: '' });
    },
  );

  it('does not call an API outage with a trace ID unreachable', () => {
    const error = new HttpErrorResponse({ status: 503, error: { traceId: 'abc' } });
    expect(toApiProblem(error)).toEqual({ unreachable: false, traceId: 'abc', code: '' });
  });
});
