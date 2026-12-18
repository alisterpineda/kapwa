import { HttpErrorResponse } from '@angular/common/http';

/** The message the server put in a refusal's body, or null when the failure carries none. */
export function serverMessage(error: unknown): string | null {
  if (error instanceof HttpErrorResponse) {
    const body: unknown = error.error;
    if (typeof body === 'object' && body !== null && 'message' in body && typeof body.message === 'string') {
      return body.message;
    }
  }
  return null;
}

/** The code the server put in a refusal's body, such as `external_id_exists`, or null when the failure carries none. */
export function serverCode(error: unknown): string | null {
  if (error instanceof HttpErrorResponse) {
    const body: unknown = error.error;
    if (typeof body === 'object' && body !== null && 'code' in body && typeof body.code === 'string') {
      return body.code;
    }
  }
  return null;
}
