import { linkedSignal, resource, signal } from '@angular/core';
import { ApiProblem, toApiProblem } from '../core/api-problem';

export interface Page<T> {
  readonly items: readonly T[];
  /** The cursor of the next page. Missing in the last one. */
  readonly next?: string;
}

/**
 * A list that grows page by page. Create it where `resource` works, such as in a field of a component.
 *
 * @param query What to list, or undefined while nobody can. Another value starts the list again.
 * @param load Gets one page.
 * @param hasEnded True when the error only means that the session ended, which has its own message.
 */
export function pagedList<Query, T>(
  query: () => Query | undefined,
  load: (query: Query, cursor?: string) => Promise<Page<T>>,
  hasEnded: (error: unknown) => boolean,
) {
  const problem = signal<ApiProblem | null>(null);
  const attempt = async (request: () => Promise<Page<T>>): Promise<Page<T>> => {
    problem.set(null);
    try {
      return await request();
    } catch (error) {
      if (!hasEnded(error)) problem.set(toApiProblem(error));
      throw error;
    }
  };
  const first = resource({
    params: query,
    loader: ({ params }) => attempt(() => load(params as Query)),
  });
  const page = linkedSignal(() => (first.hasValue() ? first.value() : null));
  let loadingMore = false;

  return {
    /** Null until the first page is here. */
    page: page.asReadonly(),
    problem: problem.asReadonly(),
    isLoading: first.isLoading,
    reload: () => first.reload(),
    async more(): Promise<void> {
      const before = page();
      const asked = query();
      if (!before?.next || asked === undefined || loadingMore) return;
      loadingMore = true;
      try {
        const { items, next } = await attempt(() => load(asked, before.next));
        // The list can start again while this page is on its way.
        if (page() === before) page.set({ items: [...before.items, ...items], next });
      } catch {
        // The problem says so, and the button is still there.
      } finally {
        loadingMore = false;
      }
    },
  };
}
