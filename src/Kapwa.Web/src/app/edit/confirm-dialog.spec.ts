import { TestBed } from '@angular/core/testing';
import { expect, vi } from 'vitest';
import { Confirmations } from './confirm-dialog';
import { clearOverlays, confirmDialog, dialogDrawn, findButton, hostConfirmations } from '../testing/dialog';

describe('ConfirmHost', () => {
  let confirmations: Confirmations;
  const shown = () => document.body.querySelector<HTMLElement>(confirmDialog);
  const closed = () => vi.waitFor(() => expect(shown()).toBeNull());

  beforeEach(() => {
    hostConfirmations();
    confirmations = TestBed.inject(Confirmations);
  });

  afterEach(clearOverlays);

  function ask(title: string, answers: boolean[]): void {
    confirmations.ask({ title, text: `${title}?`, confirmLabel: 'Remove' }).subscribe((answer) => answers.push(answer));
  }

  it('asks in an alert dialog and answers yes from its button', async () => {
    const answers: boolean[] = [];
    ask('Remove file', answers);
    await dialogDrawn(confirmDialog);
    expect(shown()!.textContent).toContain('Remove file?');
    findButton(shown()!, 'Remove')!.click();
    await closed();
    expect(answers).toEqual([true]);
    expect(confirmations.request()).toBeNull();
  });

  it('answers no from Cancel and from Escape, and stays open on a click outside', async () => {
    const answers: boolean[] = [];
    ask('Remove file', answers);
    await dialogDrawn(confirmDialog);
    document.querySelector<HTMLElement>('.cdk-overlay-backdrop')?.click();
    TestBed.tick();
    expect(shown()).not.toBeNull();
    findButton(shown()!, 'Cancel')!.click();
    await closed();

    ask('Remove name', answers);
    await dialogDrawn(confirmDialog);
    shown()!.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }));
    await closed();
    expect(answers).toEqual([false, false]);
  });

  it('opens again for a question asked from the answer to the last one', async () => {
    const answers: boolean[] = [];
    confirmations.ask({ title: 'First', text: 'First?', confirmLabel: 'Go' }).subscribe((answer) => {
      answers.push(answer);
      ask('Second', answers);
    });
    await dialogDrawn(confirmDialog);
    findButton(shown()!, 'Go')!.click();
    await vi.waitFor(() => expect(shown()?.textContent).toContain('Second?'));
    TestBed.tick();
    findButton(shown()!, 'Remove')!.click();
    await closed();
    expect(answers).toEqual([true, true]);
  });
});
