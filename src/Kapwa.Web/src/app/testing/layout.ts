/**
 * jsdom draws no layout, so it has no way to scroll an element into view or to watch an element's size. Spartan's
 * autocomplete asks for both: it scrolls the highlighted row into view and sizes its list to the box. A spec that opens
 * one imports this file first.
 */
if (!Element.prototype.scrollIntoView) {
  Element.prototype.scrollIntoView = () => undefined;
}

if (typeof globalThis.ResizeObserver === 'undefined') {
  globalThis.ResizeObserver = class {
    observe(): void {}
    unobserve(): void {}
    disconnect(): void {}
  };
}
