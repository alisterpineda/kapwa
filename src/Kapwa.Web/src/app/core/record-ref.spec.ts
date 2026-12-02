import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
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
    Object.defineProperty(navigator, 'clipboard', { value: { writeText }, configurable: true });
  });

  afterEach(() => {
    if (original) {
      Object.defineProperty(navigator, 'clipboard', original);
    } else {
      delete (navigator as unknown as Record<string, unknown>)['clipboard'];
    }
  });

  it('copies the record type and ID', async () => {
    const fixture = TestBed.createComponent(Host);
    await fixture.whenStable();
    const el = fixture.nativeElement as HTMLElement;

    expect(el.querySelector('code')!.textContent!.trim()).toBe('fact 0193-abc');

    const button = el.querySelector('button') as HTMLButtonElement;
    expect(button.textContent!.trim()).toBe('Copy');
    button.click();
    await fixture.whenStable();
    fixture.detectChanges();

    expect(writeText).toHaveBeenCalledTimes(1);
    expect(writeText).toHaveBeenCalledWith('fact 0193-abc');
    expect(button.textContent!.trim()).toBe('Copied');
  });
});
