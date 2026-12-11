import { fileTypeLabel, formatBytes } from './files';

describe('files', () => {
  it('formats sizes in 1024 steps and names file types', () => {
    expect(formatBytes(0)).toBe('0 B');
    expect(formatBytes(1023)).toBe('1023 B');
    expect(formatBytes(1536)).toBe('1.5 KB');
    expect(formatBytes(3_355_443)).toBe('3.2 MB');
    expect(formatBytes(4_294_967_296)).toBe('4.0 GB');
    expect(formatBytes(1_048_575)).toBe('1.0 MB');
    expect(formatBytes(1_073_741_000)).toBe('1.0 GB');
    expect(fileTypeLabel('image/jpeg')).toBe('JPEG');
    expect(fileTypeLabel('image/png')).toBe('PNG');
    expect(fileTypeLabel('image/webp')).toBe('WebP');
    expect(fileTypeLabel('application/pdf')).toBe('PDF');
    expect(fileTypeLabel('image/tiff')).toBe('TIFF');
    expect(fileTypeLabel('application/zip')).toBe('ZIP');
    expect(fileTypeLabel('application/octet-stream')).toBe('File');
  });
});
