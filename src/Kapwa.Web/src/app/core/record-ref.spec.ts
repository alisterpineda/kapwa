import { Component } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { showRecordIds } from '../testing/dialog';
import { RecordRef } from './record-ref';

@Component({
  imports: [RecordRef],
  template: '<app-record-ref recordType="fact" recordId="0193-abc" />',
})
class Host {}

describe('RecordRef', () => {
  const writeText = vi.fn<(text: string) => Promise<void>>();
  const original = Object.getOwnPropertyDescriptor(navigator, 'clipboard');

  beforeEach(() => {
    writeText.mockReset();
    writeText.mockResolvedValue(undefined);
    showRecordIds();
    Object.defineProperty(navigator, 'clipboard', { value: { writeText }, configurable: true });
  });

  afterEach(() => {
    window.localStorage.clear();
    window.getSelection()?.removeAllRanges();
    if (original) {
      Object.defineProperty(navigator, 'clipboard', original);
    } else {
      delete (navigator as unknown as Record<string, unknown>)['clipboard'];
    }
  });

  async function render(): Promise<{ fixture: ComponentFixture<Host>; el: HTMLElement; button: HTMLButtonElement }> {
    const fixture = TestBed.createComponent(Host);
    await fixture.whenStable();
    const el = fixture.nativeElement as HTMLElement;
    document.body.appendChild(el);
    return { fixture, el, button: el.querySelector('button') as HTMLButtonElement };
  }

  async function clickCopy(): Promise<{ el: HTMLElement; button: HTMLButtonElement }> {
    const { fixture, el, button } = await render();
    button.click();
    await fixture.whenStable();
    fixture.detectChanges();
    return { el, button };
  }

  it('draws nothing until record IDs are asked for', async () => {
    window.localStorage.clear();
    const { el } = await render();
    expect(el.querySelector('code')).toBeNull();
    expect(el.querySelector('button')).toBeNull();
    expect(el.textContent?.trim()).toBe('');
  });

  it('copies the record type and ID', async () => {
    const before = await render();
    expect(before.el.querySelector('code')!.textContent!.trim()).toBe('fact 0193-abc');
    expect(before.button.textContent!.trim()).toBe('Copy');
    before.el.remove();

    const { button } = await clickCopy();

    expect(writeText).toHaveBeenCalledTimes(1);
    expect(writeText).toHaveBeenCalledWith('fact 0193-abc');
    expect(button.textContent!.trim()).toBe('Copied');
  });

  function expectReferenceSelected(el: HTMLElement, button: HTMLButtonElement): void {
    const selection = window.getSelection()!;
    expect(selection.rangeCount).toBe(1);
    expect(selection.getRangeAt(0).toString().trim()).toBe('fact 0193-abc');
    expect(selection.anchorNode).toBe(el.querySelector('code'));
    expect(button.textContent!.trim()).toBe('Selected');
  }

  it('selects the reference when there is no clipboard', async () => {
    Object.defineProperty(navigator, 'clipboard', { value: undefined, configurable: true });

    const { el, button } = await clickCopy();

    expectReferenceSelected(el, button);
  });

  it('selects the reference when the copy is refused', async () => {
    writeText.mockRejectedValue(new DOMException('Write permission denied.', 'NotAllowedError'));

    const { el, button } = await clickCopy();

    expect(writeText).toHaveBeenCalledTimes(1);
    expectReferenceSelected(el, button);
  });
});
