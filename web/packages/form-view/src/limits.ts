/** The limits of the public demo, by the code of the API. They are not errors, so the visitor gets an advice. */
export const LIMITS: Partial<Record<string, string>> = {
  demo_full: 'All demo clinics are in use now. Please try again later.',
  too_many_workspaces:
    'Your network started many demo clinics in the last hour. Please try again in an hour.',
  too_many_requests:
    'These were too many requests at once. Please wait a few seconds and try again.',
  /** Not from the API: the browser did not keep the cookie. */
  no_cookies:
    'Your browser did not keep the cookie of your clinic. Please allow cookies for this page, and try again.',
  workspace_full:
    'Your demo clinic is full. To go on, delete it at the end of the guide, and start a new one.',
};
