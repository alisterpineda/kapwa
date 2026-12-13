import { PhotoFrameView } from '../core/models';

/** A square on an image in pixels: its top left corner and its side. */
export interface PixelFrame {
  left: number;
  top: number;
  size: number;
}

/** The smallest side a frame can be zoomed to, in image pixels. */
export const minFrameSize = 32;

/** The frame's left, top and size, moved to lie inside the image. */
function inside(frame: PixelFrame, width: number, height: number): PixelFrame {
  const size = Math.max(Math.min(minFrameSize, width, height), Math.min(frame.size, width, height));
  return {
    left: Math.min(Math.max(frame.left, 0), width - size),
    top: Math.min(Math.max(frame.top, 0), height - size),
    size,
  };
}

/** The largest square, centred on the image. */
export function initialFrame(width: number, height: number): PixelFrame {
  const size = Math.min(width, height);
  return { left: (width - size) / 2, top: (height - size) / 2, size };
}

/** The frame with its side multiplied by `scale` about its centre, never smaller than 32 pixels or larger than the image. */
export function zoomFrame(frame: PixelFrame, width: number, height: number, scale: number): PixelFrame {
  const size = Math.max(minFrameSize, Math.min(frame.size * scale, width, height));
  const centreX = frame.left + frame.size / 2;
  const centreY = frame.top + frame.size / 2;
  return inside({ left: centreX - size / 2, top: centreY - size / 2, size }, width, height);
}

/** The frame moved by the given pixels, stopping at the image's edges. */
export function moveFrame(frame: PixelFrame, width: number, height: number, dxPixels: number, dyPixels: number): PixelFrame {
  return inside({ ...frame, left: frame.left + dxPixels, top: frame.top + dyPixels }, width, height);
}

/** The frame as fractions of the image, as the server keeps it: left and width of the image's width, top and height of its height. */
export function toFractions(frame: PixelFrame, width: number, height: number): PhotoFrameView {
  const across = frame.size / width;
  const down = frame.size / height;
  // A frame against the right or bottom edge must still add up to at most 1 once divided, as the server checks.
  return { left: Math.min(frame.left / width, 1 - across), top: Math.min(frame.top / height, 1 - down), width: across, height: down };
}

/** The pixel square a saved frame covers on an image of the given size. */
export function fromFractions(fractions: PhotoFrameView, width: number, height: number): PixelFrame {
  return inside({ left: fractions.left * width, top: fractions.top * height, size: fractions.width * width }, width, height);
}
