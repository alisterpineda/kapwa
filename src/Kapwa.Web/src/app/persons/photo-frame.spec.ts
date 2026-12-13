import { fromFractions, initialFrame, moveFrame, toFractions, zoomFrame } from './photo-frame';

describe('photo frame', () => {
  it('frames the largest centred square, zooms about its centre and never leaves the image', () => {
    const first = initialFrame(4000, 3000);
    expect(first).toEqual({ left: 500, top: 0, size: 3000 });

    const half = zoomFrame(first, 4000, 3000, 0.5);
    expect(half.size).toBe(1500);
    expect(half.left + half.size / 2).toBe(2000);
    expect(half.top + half.size / 2).toBe(1500);

    expect(moveFrame(half, 4000, 3000, 5000, 0).left).toBe(2500);
    expect(moveFrame(half, 4000, 3000, -5000, -5000)).toEqual({ left: 0, top: 0, size: 1500 });

    expect(zoomFrame(first, 4000, 3000, 0.001).size).toBe(32);
    expect(zoomFrame(first, 4000, 3000, 5).size).toBe(3000);

    expect(toFractions(first, 4000, 3000)).toEqual({ left: 0.125, top: 0, width: 0.75, height: 1 });
  });

  it('gives a frame against the right and bottom edges fractions that add up to at most 1', () => {
    const size = 32.74;
    const cornered = toFractions({ left: 4000 - size, top: 3000 - size, size }, 4000, 3000);
    expect(cornered.left + cornered.width).toBeLessThanOrEqual(1);
    expect(cornered.top + cornered.height).toBeLessThanOrEqual(1);
  });

  it('turns saved fractions back into the square they came from', () => {
    expect(fromFractions({ left: 0.1, top: 0.2, width: 0.375, height: 0.5 }, 4000, 3000)).toEqual({ left: 400, top: 600, size: 1500 });
  });
});
