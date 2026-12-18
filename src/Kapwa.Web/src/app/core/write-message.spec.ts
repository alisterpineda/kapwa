import { HttpErrorResponse } from '@angular/common/http';
import { writeMessage } from './edit.service';

describe('writeMessage', () => {
  const failed = (status: number, error: unknown = null) => new HttpErrorResponse({ status, error });

  it("gives the server's own message when the refusal carries one", () => {
    expect(writeMessage(failed(400, { code: 'invalid_value', message: 'No such sex.' }))).toBe('No such sex.');
  });

  it('says the server could not be reached when no reply came or the proxy found no server', () => {
    for (const status of [0, 502, 503, 504]) {
      expect(writeMessage(failed(status, 'Error occurred while trying to proxy'))).toBe(
        "Couldn't reach Kapwa's server. Check that it's running, then try again.",
      );
    }
  });

  it('says the server failed on its side for any other server error', () => {
    expect(writeMessage(failed(500))).toBe('The server ran into a problem with this save. Try again, and if it keeps failing, check its logs.');
  });

  it('falls back to a plain message for anything else', () => {
    expect(writeMessage(failed(400))).toBe('Could not save. Try again.');
    expect(writeMessage(new Error('boom'))).toBe('Could not save. Try again.');
  });
});
