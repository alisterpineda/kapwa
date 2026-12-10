import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { DateInput } from './date-input';

@Component({
  imports: [DateInput, ReactiveFormsModule],
  template: `<app-date-input inputId="test-date" [formControl]="control" />`,
})
class FormHost {
  readonly control = new FormControl('', { nonNullable: true });
}

@Component({
  imports: [DateInput],
  template: `<app-date-input inputId="bound-date" [value]="value()" [forceError]="forceError()" (valueChange)="value.set($event)" />`,
})
class SignalHost {
  readonly value = signal('');
  readonly forceError = signal(false);
}

function type(input: HTMLInputElement, text: string): void {
  input.value = text;
  input.dispatchEvent(new Event('input', { bubbles: true }));
  TestBed.tick();
}

describe('DateInput', () => {
  it('loads an existing qualified date and shows its live preview and precision', () => {
    const fixture = TestBed.createComponent(FormHost);
    fixture.componentInstance.control.setValue('abt Dec 1916');
    fixture.detectChanges();

    const el: HTMLElement = fixture.nativeElement;
    expect(el.querySelector('[data-date-qualifier]')!.textContent!.trim()).toBe('About');
    expect(el.querySelector<HTMLInputElement>('#test-date')!.value).toBe('Dec 1916');
    expect(el.querySelector('[data-date-preview]')!.textContent).toContain('Shown as about December 1916');
    expect(el.querySelector('[data-date-preview]')!.textContent).toContain('Month & year');
  });

  it('auto-switches qualifier from inline shortcuts like ~ and ranges like December 1915–October 1918', () => {
    const fixture = TestBed.createComponent(FormHost);
    fixture.detectChanges();
    const el: HTMLElement = fixture.nativeElement;
    const start = el.querySelector<HTMLInputElement>('#test-date')!;

    type(start, '~1916');
    expect(el.querySelector('[data-date-qualifier]')!.textContent!.trim()).toBe('About');
    expect(start.value).toBe('1916');
    expect(fixture.componentInstance.control.value).toBe('abt 1916');

    type(start, 'December 1915–October 1918');
    expect(el.querySelector('[data-date-qualifier]')!.textContent!.trim()).toBe('Between');
    expect(start.value).toBe('December 1915');
    expect(el.querySelector<HTMLInputElement>('[data-date-end]')!.value).toBe('October 1918');
    expect(fixture.componentInstance.control.value).toBe('bet December 1915 and October 1918');
  });

  it('normalizes forgiving human dates like "Dec 12, 1916" into canonical server grammar', () => {
    const fixture = TestBed.createComponent(SignalHost);
    fixture.detectChanges();
    const el: HTMLElement = fixture.nativeElement;
    const start = el.querySelector<HTMLInputElement>('#bound-date')!;

    type(start, 'Dec 12, 1916');
    expect(fixture.componentInstance.value()).toBe('12 December 1916');
    expect(el.querySelector('[data-date-preview]')!.textContent).toContain('Shown as 12 December 1916');
  });

  it('resets qualifier to Exact on Backspace when the input is empty', () => {
    const fixture = TestBed.createComponent(FormHost);
    fixture.componentInstance.control.setValue('bef 1900');
    fixture.detectChanges();
    const el: HTMLElement = fixture.nativeElement;
    const start = el.querySelector<HTMLInputElement>('#test-date')!;

    type(start, '');
    start.dispatchEvent(new KeyboardEvent('keydown', { key: 'Backspace', bubbles: true }));
    TestBed.tick();
    expect(el.querySelector('[data-date-qualifier]')!.textContent!.trim()).toBe('Exact');
  });

  it('splits an existing range into start and end inputs', () => {
    const fixture = TestBed.createComponent(FormHost);
    fixture.componentInstance.control.setValue('bet 1915-12-01 and 1918-10-31');
    fixture.detectChanges();
    const el: HTMLElement = fixture.nativeElement;

    expect(el.querySelector('[data-date-qualifier]')!.textContent!.trim()).toBe('Between');
    expect(el.querySelector<HTMLInputElement>('#test-date')!.value).toBe('1915-12-01');
    expect(el.querySelector<HTMLInputElement>('[data-date-end]')!.value).toBe('1918-10-31');
  });

  it('keeps helper text calm while mid-typing a plausible prefix and turns red on blur', () => {
    const fixture = TestBed.createComponent(FormHost);
    fixture.detectChanges();
    const el: HTMLElement = fixture.nativeElement;
    const start = el.querySelector<HTMLInputElement>('#test-date')!;

    start.dispatchEvent(new FocusEvent('focusin', { bubbles: true }));
    type(start, '191');
    expect(el.querySelector('[data-date-error]')).toBeNull();
    expect(el.querySelector('[data-date-hint]')!.textContent).toContain('Keep typing');

    start.dispatchEvent(new FocusEvent('focusout', { bubbles: true, relatedTarget: null }));
    TestBed.tick();
    expect(el.querySelector('[data-date-error]')!.textContent).toContain('Use a date like');
  });

  it('syncs the DOM input value when a shortcut strips text without changing start()', () => {
    const fixture = TestBed.createComponent(FormHost);
    fixture.detectChanges();
    const el: HTMLElement = fixture.nativeElement;
    const start = el.querySelector<HTMLInputElement>('#test-date')!;

    type(start, '~');
    expect(el.querySelector('[data-date-qualifier]')!.textContent!.trim()).toBe('About');
    expect(start.value).toBe('');

    type(start, '1915');
    type(start, '1915–');
    expect(el.querySelector('[data-date-qualifier]')!.textContent!.trim()).toBe('Between');
    expect(start.value).toBe('1915');
  });

  it('stays calm when moving focus from start input to end input in Between mode', () => {
    const fixture = TestBed.createComponent(FormHost);
    fixture.detectChanges();
    const el: HTMLElement = fixture.nativeElement;
    const start = el.querySelector<HTMLInputElement>('#test-date')!;

    start.dispatchEvent(new FocusEvent('focusin', { bubbles: true }));
    type(start, '1915–');
    const end = el.querySelector<HTMLInputElement>('[data-date-end]')!;

    start.dispatchEvent(new FocusEvent('focusout', { bubbles: true, relatedTarget: end }));
    end.dispatchEvent(new FocusEvent('focusin', { bubbles: true }));
    TestBed.tick();

    expect(el.querySelector('[data-date-error]')).toBeNull();
    expect(el.querySelector('[data-date-hint]')!.textContent).toContain('Add an end date');
  });

  it('resets qualifier state when Reactive Form writes an empty value matching lastEmitted', () => {
    const fixture = TestBed.createComponent(FormHost);
    fixture.detectChanges();
    const el: HTMLElement = fixture.nativeElement;

    el.querySelector<HTMLButtonElement>('[data-date-qualifier]')!.click();
    TestBed.tick();
    Array.from(document.body.querySelectorAll<HTMLButtonElement>('[hlmDropdownMenuItem]'))
      .find((b) => b.textContent?.includes('Between'))!
      .click();
    TestBed.tick();
    expect(el.querySelector('[data-date-qualifier]')!.textContent!.trim()).toBe('Between');

    fixture.componentInstance.control.reset('');
    fixture.detectChanges();
    expect(el.querySelector('[data-date-qualifier]')!.textContent!.trim()).toBe('Exact');
    expect(el.querySelector('[data-date-end]')).toBeNull();
  });

  it('reveals a suppressed mid-typing error when revealError() is called', () => {
    const fixture = TestBed.createComponent(FormHost);
    fixture.detectChanges();
    const el: HTMLElement = fixture.nativeElement;
    const start = el.querySelector<HTMLInputElement>('#test-date')!;

    start.dispatchEvent(new FocusEvent('focusin', { bubbles: true }));
    type(start, '191');
    expect(el.querySelector('[data-date-error]')).toBeNull();

    const dateInput = fixture.debugElement.children[0].componentInstance as DateInput;
    dateInput.revealError();
    fixture.detectChanges();
    expect(el.querySelector('[data-date-error]')!.textContent).toContain('Use a date like');
  });

  it('shows a targeted hint for ambiguous numeric dates like 05/06/1916', () => {
    const fixture = TestBed.createComponent(FormHost);
    fixture.detectChanges();
    const el: HTMLElement = fixture.nativeElement;
    const start = el.querySelector<HTMLInputElement>('#test-date')!;

    start.dispatchEvent(new FocusEvent('focusin', { bubbles: true }));
    type(start, '05/06/1916');
    expect(el.querySelector('[data-date-error]')!.textContent).toContain("day and month aren't ambiguous");
  });

  it('clears the date and resets qualifier to Exact with the clear button', () => {
    const fixture = TestBed.createComponent(FormHost);
    fixture.componentInstance.control.setValue('bet 1915 and 1918');
    fixture.detectChanges();
    const el: HTMLElement = fixture.nativeElement;

    el.querySelector<HTMLButtonElement>('[data-date-clear]')!.click();
    TestBed.tick();
    expect(el.querySelector('[data-date-qualifier]')!.textContent!.trim()).toBe('Exact');
    expect(el.querySelector<HTMLInputElement>('#test-date')!.value).toBe('');
    expect(fixture.componentInstance.control.value).toBe('');
    expect(el.querySelector('[data-date-clear]')).toBeNull();
  });

  it('moves focus to the end input after rendering Between mode from a range shortcut', async () => {
    const fixture = TestBed.createComponent(FormHost);
    document.body.appendChild(fixture.nativeElement);
    try {
      fixture.detectChanges();
      const el: HTMLElement = fixture.nativeElement;
      const start = el.querySelector<HTMLInputElement>('#test-date')!;
      start.focus();

      type(start, '1915–');
      await fixture.whenStable();
      const end = el.querySelector<HTMLInputElement>('[data-date-end]')!;
      expect(document.activeElement).toBe(end);
    } finally {
      fixture.nativeElement.remove();
    }
  });

  it('reveals a suppressed mid-typing error when forceError becomes true', () => {
    const fixture = TestBed.createComponent(SignalHost);
    fixture.detectChanges();
    const el: HTMLElement = fixture.nativeElement;
    const start = el.querySelector<HTMLInputElement>('#bound-date')!;

    start.dispatchEvent(new FocusEvent('focusin', { bubbles: true }));
    type(start, '191');
    expect(el.querySelector('[data-date-error]')).toBeNull();

    fixture.componentInstance.forceError.set(true);
    fixture.detectChanges();
    expect(el.querySelector('[data-date-error]')!.textContent).toContain('Use a date like');
  });
});
