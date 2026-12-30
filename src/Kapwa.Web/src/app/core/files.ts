import { lucideFile, lucideFileArchive, lucideFileImage, lucideFileText } from '@ng-icons/lucide';

/** The image types the app shows in the page; any other file is only downloaded. */
export const imageTypes = ['image/jpeg', 'image/png', 'image/webp'];

/** What to tell the user when a file taken as an image is none of `imageTypes`. */
export const notAnImageMessage = 'Use a JPEG, PNG or WebP image.';

/** Keeps the files whose type is in `imageTypes`, and returns `notAnImageMessage` when any were left out. */
export function filterImageFiles(files: File[]): { valid: File[]; message: string | null } {
  const valid = files.filter((file) => imageTypes.includes(file.type));
  return { valid, message: valid.length < files.length ? notAnImageMessage : null };
}

/** Starts a browser download of `url` under `fileName`. */
export function downloadFile(url: string, fileName: string): void {
  const link = document.createElement('a');
  link.href = url;
  link.download = fileName;
  link.click();
}

/** The file chosen in a file input, which is then emptied so the same file can be chosen again. */
export function chosenFile(event: Event): File | null {
  return chosenFiles(event)[0] ?? null;
}

/** Every file chosen in a file input, which is then emptied so the same files can be chosen again. */
export function chosenFiles(event: Event): File[] {
  const input = event.target as HTMLInputElement;
  const files = Array.from(input.files ?? []);
  input.value = '';
  return files;
}

/** The first file dropped, stopping the browser from opening it. */
export function droppedFile(event: Event): File | null {
  return droppedFiles(event)[0] ?? null;
}

/** Every file dropped, stopping the browser from opening it. */
export function droppedFiles(event: Event): File[] {
  event.preventDefault();
  return Array.from((event as DragEvent).dataTransfer?.files ?? []);
}

/** The first file pasted, stopping the paste going anywhere else when there is one. */
export function pastedFile(event: ClipboardEvent): File | null {
  return pastedFiles(event)[0] ?? null;
}

/** Every file pasted, stopping the paste going anywhere else when there is at least one. */
export function pastedFiles(event: ClipboardEvent): File[] {
  const files = Array.from(event.clipboardData?.files ?? []);
  if (files.length > 0) {
    event.preventDefault();
  }
  return files;
}

const sizeUnits = ['B', 'KB', 'MB', 'GB'];

/** A byte count in 1024 steps, with one decimal place above bytes. */
export function formatBytes(bytes: number): string {
  let value = bytes;
  let unit = 0;
  // A unit is chosen by the value as shown, so 1023.95 KB reads 1.0 MB rather than 1024.0 KB.
  while (unit < sizeUnits.length - 1 && (unit === 0 ? value : Number(value.toFixed(1))) >= 1024) {
    value /= 1024;
    unit++;
  }
  return unit === 0 ? `${value} B` : `${value.toFixed(1)} ${sizeUnits[unit]}`;
}

/** A file's name as shown: its own, or "Unnamed file" when it has none. */
export function shownFileName(fileName: string | null | undefined): string {
  return fileName ?? 'Unnamed file';
}

const typeLabels: Record<string, string> = {
  'image/jpeg': 'JPEG',
  'image/png': 'PNG',
  'image/webp': 'WebP',
  'application/pdf': 'PDF',
  'image/tiff': 'TIFF',
  'application/zip': 'ZIP',
};

/** A file's type in a word, from its content type; "File" when it is none of the known ones. */
export function fileTypeLabel(contentType: string): string {
  return typeLabels[contentType] ?? 'File';
}

/** The most bytes a file of no known type may have for the page to try showing it as text. */
export const textPreviewBytes = 256 * 1024;

/** The bytes as text when they read as UTF-8 with no NUL character, as a plain-text file does; null otherwise. */
export function asText(bytes: ArrayBuffer): string | null {
  try {
    const text = new TextDecoder('utf-8', { fatal: true }).decode(bytes);
    return text.includes('\0') ? null : text;
  } catch {
    return null;
  }
}

/** The icons `fileIconName` names, for a component that shows them to register. */
export const fileIcons = { lucideFile, lucideFileArchive, lucideFileImage, lucideFileText };

/** The name of the Lucide icon that stands for a file of this content type where it has no thumbnail. */
export function fileIconName(contentType: string): string {
  if (contentType.startsWith('image/')) {
    return 'lucideFileImage';
  }
  if (contentType === 'application/zip') {
    return 'lucideFileArchive';
  }
  if (contentType === 'application/pdf') {
    return 'lucideFileText';
  }
  return 'lucideFile';
}

/** Whether two lists name the same IDs, whatever their order. */
export function sameIds(a: string[], b: string[]): boolean {
  return a.length === b.length && [...a].sort().join('\n') === [...b].sort().join('\n');
}
