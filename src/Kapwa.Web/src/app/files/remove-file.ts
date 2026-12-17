import { EditService, writeMessage } from '../core/edit.service';
import { shownFileName } from '../core/files';
import { MediaView } from '../core/models';
import { Confirmations } from '../edit/confirm-dialog';
import { askToConfirm } from '../edit/open-dialog';

/**
 * Asks before removing a source file, naming where it is removed from ("this source" or the source's title), then
 * removes it: `removed` runs once it is gone, and `failed` says why it could not be.
 */
export function confirmRemoveFile(
  confirmations: Confirmations,
  edits: EditService,
  file: MediaView,
  from: string,
  removed: () => void,
  failed: (text: string) => void,
): void {
  askToConfirm(
    confirmations,
    { title: 'Remove file', text: `Remove ${shownFileName(file.untrusted.name)} from ${from}?`, confirmLabel: 'Remove' },
    () =>
      edits.deleteMedia(file.mediaId).subscribe({
        next: removed,
        error: (error: unknown) => failed(writeMessage(error)),
      }),
  );
}
