/** A short name of a response, so that staff can talk about one. The end of the ID is random, its start is a time. */
export function referenceOf(id: string): string {
  return id.slice(-8).toUpperCase();
}
