import { HttpErrorResponse } from '@angular/common/http';

/** The message the server put in a refusal's body, or null when the failure carries none. */
export function serverMessage(error: unknown): string | null {
  return refusalText(error, 'message');
}

/** The code the server put in a refusal's body, such as `person_merged`, or null when the failure carries none. */
export function serverCode(error: unknown): string | null {
  return refusalText(error, 'code');
}

function refusalText(error: unknown, field: 'code' | 'message'): string | null {
  const body: unknown = error instanceof HttpErrorResponse ? error.error : null;
  const text = typeof body === 'object' && body !== null ? (body as Record<string, unknown>)[field] : null;
  return typeof text === 'string' ? text : null;
}
