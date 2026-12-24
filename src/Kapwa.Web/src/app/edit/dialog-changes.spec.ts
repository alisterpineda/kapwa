import { Component, ElementRef, afterNextRender, inject, viewChild } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { BrnDialogRef } from '@spartan-ng/brain/dialog';
import { HlmDialogImports, HlmDialogService } from '@spartan-ng/helm/dialog';
import { Observable, Subject } from 'rxjs';
import { expect, vi } from 'vitest';
import {
  clearOverlays,
  clickOutside,
  confirmDialog,
  dialogDrawn,
  findButton,
  hostConfirmations,
  pressEscape,
  typeInto,
} from '../testing/dialog';
import { Confirmations } from './confirm-dialog';
import { EditDialog, OpenEdits, trackChanges } from './dialog-changes';
import { openEditDialog } from './open-dialog';
import { SaveState } from './save-state';

/** What the next save of the spec's dialog is sent to, which the test answers when it likes. */
let sent: Subject<boolean>;

@Component({
  selector: 'app-note-dialog',
  imports: [HlmDialogImports],
  template: `
    <h2 hlmDialogTitle>Note</h2>
    <input #box class="note" />
    <button type="button" (click)="ref.close(undefined)">Cancel</button>
    <button type="button" (click)="save()">Save</button>
  `,
})
class NoteDialog implements EditDialog {
  protected readonly ref = inject<BrnDialogRef<boolean>>(BrnDialogRef);
  private readonly box = viewChild.required<ElementRef<HTMLInputElement>>('box');
  private readonly write = new SaveState();
  readonly changes = trackChanges(() => this.box().nativeElement.value, this.write.saving);

  constructor() {
    afterNextRender(() => (this.box().nativeElement.value = 'Filled'));
  }

  protected save(): void {
    this.write.run<boolean>(sent as Observable<boolean>, () => this.ref.close(true));
  }
}

describe('trackChanges', () => {
  const note = () => document.body.querySelector<HTMLElement>('app-note-dialog');
  /** The text box of the dialog opened last. */
  const box = () => Array.from(document.body.querySelectorAll<HTMLInputElement>('app-note-dialog .note')).at(-1)!;
  const questions = () => document.body.querySelectorAll<HTMLElement>(confirmDialog);
  const gone = () => vi.waitFor(() => expect(note()).toBeNull());
  const unasked = () => vi.waitFor(() => expect(questions()).toHaveLength(0));
  const button = (text: string) => findButton(note()!.closest('hlm-dialog-content')!, text)!;
  /** The four ways a user closes a dialog. */
  const ways: [string, () => void][] = [
    ['Escape', pressEscape],
    ['the X', () => button('Close').click()],
    ['Cancel', () => button('Cancel').click()],
    ['a click outside', clickOutside],
  ];
  let saved: boolean[];

  beforeEach(() => {
    sent = new Subject();
    saved = [];
    hostConfirmations();
  });

  afterEach(clearOverlays);

  async function open(): Promise<void> {
    const before = document.body.querySelectorAll('app-note-dialog').length;
    openEditDialog(TestBed.inject(HlmDialogService), NoteDialog, {}, (done) => saved.push(done));
    await vi.waitFor(() => expect(document.body.querySelectorAll('app-note-dialog')).toHaveLength(before + 1));
    await dialogDrawn('app-note-dialog .note');
    expect(box().value).toBe('Filled');
  }

  /** Lets whatever a close set going happen before the test looks for it. */
  async function settled(): Promise<void> {
    TestBed.tick();
    await new Promise((resolve) => setTimeout(resolve));
    TestBed.tick();
  }

  it('closes an untouched dialog from Escape, the X, Cancel and a click outside', async () => {
    const asked = vi.spyOn(TestBed.inject(Confirmations), 'ask');
    for (const [, close] of ways) {
      await open();
      close();
      await gone();
    }
    expect(asked).not.toHaveBeenCalled();
    expect(saved).toEqual([]);
  });

  it('asks before each of them discards a change, and once', async () => {
    const asked = vi.spyOn(TestBed.inject(Confirmations), 'ask');
    for (const [way, close] of ways) {
      asked.mockClear();
      await open();
      typeInto('app-note-dialog .note', 'Typed');
      close();
      await dialogDrawn(confirmDialog);
      expect(asked, way).toHaveBeenCalledTimes(1);
      expect(note(), way).not.toBeNull();
      expect(questions()).toHaveLength(1);
      expect(questions()[0].textContent).toContain('Discard changes?');
      expect(questions()[0].textContent).toContain('What you typed in this dialog has not been saved.');
      expect(Array.from(questions()[0].querySelectorAll('button'), (b) => b.textContent?.trim())).toEqual([
        'Keep editing',
        'Discard',
      ]);
      findButton(questions()[0], 'Discard')!.click();
      await gone();
      await unasked();
    }
    expect(saved).toEqual([]);
  });

  it('keeps what was typed on Keep editing and on Escape', async () => {
    await open();
    typeInto('app-note-dialog .note', 'Typed');
    button('Cancel').click();
    await dialogDrawn(confirmDialog);
    findButton(questions()[0], 'Keep editing')!.click();
    await unasked();
    expect(box().value).toBe('Typed');

    pressEscape();
    await dialogDrawn(confirmDialog);
    pressEscape();
    await unasked();
    await settled();
    expect(box().value).toBe('Typed');
  });

  it('is untouched again once a change is undone', async () => {
    const asked = vi.spyOn(TestBed.inject(Confirmations), 'ask');
    await open();
    typeInto('app-note-dialog .note', 'Typed');
    typeInto('app-note-dialog .note', 'Filled');
    button('Cancel').click();
    await gone();
    expect(asked).not.toHaveBeenCalled();
  });

  it('does not close while its save is sent, then closes when it is saved', async () => {
    const asked = vi.spyOn(TestBed.inject(Confirmations), 'ask');
    await open();
    typeInto('app-note-dialog .note', 'Typed');
    button('Save').click();
    for (const [way, close] of ways) {
      close();
      await settled();
      expect(note(), way).not.toBeNull();
    }
    expect(TestBed.inject(OpenEdits).saving()).toBe(true);
    expect(asked).not.toHaveBeenCalled();

    sent.next(true);
    await gone();
    expect(saved).toEqual([true]);
    expect(TestBed.inject(OpenEdits).saving()).toBe(false);
  });

  it('can be closed again once its save is refused', async () => {
    await open();
    typeInto('app-note-dialog .note', 'Typed');
    button('Save').click();
    sent.error(new Error('Refused'));
    button('Cancel').click();
    await dialogDrawn(confirmDialog);
    findButton(questions()[0], 'Discard')!.click();
    await gone();
    expect(saved).toEqual([]);
  });

  it('discards every open dialog unasked, and counts each as closed at once', async () => {
    const asked = vi.spyOn(TestBed.inject(Confirmations), 'ask');
    const edits = TestBed.inject(OpenEdits);
    await open();
    typeInto('app-note-dialog .note', 'Typed');
    await open();
    expect(edits.changed()).toBe(true);

    edits.discard();
    expect(edits.changed()).toBe(false);
    await gone();
    expect(asked).not.toHaveBeenCalled();
  });
});
