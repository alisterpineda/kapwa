import { Injectable } from '@angular/core';
import { PixelFrame } from './photo-frame';

/** The longest side of a saved photo, in pixels. */
const maxPhotoSide = 1024;

/** An image decoded in the browser, with its size after the camera's orientation is applied. */
export interface LoadedImage {
  width: number;
  height: number;
  bitmap: ImageBitmap;
}

/** What the browser does with pictures: decoding, cropping to a JPEG and hashing. A test replaces it. */
@Injectable({ providedIn: 'root' })
export class PhotoImaging {
  /** Decodes an image from a blob or an address, turned upright as its metadata says. */
  async load(source: Blob | string): Promise<LoadedImage> {
    const blob = typeof source === 'string' ? await (await fetch(source)).blob() : source;
    const bitmap = await createImageBitmap(blob, { imageOrientation: 'from-image' });
    return { width: bitmap.width, height: bitmap.height, bitmap };
  }

  /** The frame's square as a JPEG on a white background, at most 1024 pixels a side and never enlarged. */
  crop(bitmap: ImageBitmap, frame: PixelFrame): Promise<Blob> {
    const side = Math.max(1, Math.min(maxPhotoSide, Math.round(frame.size)));
    const canvas = document.createElement('canvas');
    canvas.width = side;
    canvas.height = side;
    const context = canvas.getContext('2d');
    if (!context) {
      return Promise.reject(new Error('The browser cannot draw the photo.'));
    }
    context.fillStyle = '#ffffff';
    context.fillRect(0, 0, side, side);
    context.drawImage(bitmap, frame.left, frame.top, frame.size, frame.size, 0, 0, side, side);
    return new Promise((resolve, reject) =>
      canvas.toBlob((blob) => (blob ? resolve(blob) : reject(new Error('The browser could not encode the photo.'))), 'image/jpeg', 0.9),
    );
  }

  /** The file's SHA-256 as lowercase hex, or null when the browser has no `crypto.subtle` (a page not served securely). */
  async hash(file: Blob): Promise<string | null> {
    const subtle = globalThis.crypto?.subtle;
    if (!subtle) {
      return null;
    }
    const digest = await subtle.digest('SHA-256', await file.arrayBuffer());
    return Array.from(new Uint8Array(digest), (byte) => byte.toString(16).padStart(2, '0')).join('');
  }
}
