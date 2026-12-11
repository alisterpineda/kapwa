/** The image types the app shows in the page; any other file is only downloaded. */
export const imageTypes = ['image/jpeg', 'image/png', 'image/webp'];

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
