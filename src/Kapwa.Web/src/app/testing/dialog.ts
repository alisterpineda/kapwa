import { TestBed } from '@angular/core/testing';
import { expect, vi } from 'vitest';
import { ConfirmHost } from '../edit/confirm-dialog';

/** Where a confirmation is asked: the alert dialog the app's frame holds. */
export const confirmDialog = '[role="alertdialog"]';

/** Answers the question a changed dialog asks before it closes, and waits for the question to be gone. */
export async function answerDiscardQuestion(answer: 'Keep editing' | 'Discard'): Promise<void> {
  await dialogDrawn(confirmDialog);
  expect(document.body.querySelector(confirmDialog)!.textContent).toContain('Discard changes?');
  findButton(document.body.querySelector(confirmDialog)!, answer)!.click();
  await vi.waitFor(() => {
    TestBed.tick();
    expect(document.body.querySelector(confirmDialog)).toBeNull();
  });
}

/** Presses the Cancel button of the dialog the selector names. */
export function cancelDialog(selector: string): void {
  findButton(document.body.querySelector(selector)!, 'Cancel')!.click();
  TestBed.tick();
}

/** Waits for the dialog the selector names to be gone, and checks that nothing was asked on the way. */
export async function dialogGone(selector: string): Promise<void> {
  await vi.waitFor(() => {
    TestBed.tick();
    expect(document.body.querySelector(selector)).toBeNull();
  });
  expect(document.body.querySelector(confirmDialog)).toBeNull();
}

/** Puts the confirmations' alert dialog on the page, as the app's frame does, for a test that renders a page alone. */
export function hostConfirmations(): void {
  TestBed.createComponent(ConfirmHost).autoDetectChanges();
}

/** Empties the overlays a test drew in the page body, such as dialogs and menus, so none is left for the next test. */
export function clearOverlays(): void {
  document.body.querySelectorAll('.cdk-overlay-container').forEach((c) => (c.innerHTML = ''));
}

/** Presses Escape, which reaches the dialog on top. */
export function pressEscape(): void {
  document.body.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }));
  TestBed.tick();
}

/** Clicks outside the dialog on top, on the backdrop behind it. */
export function clickOutside(): void {
  const backdrop = Array.from(document.body.querySelectorAll<HTMLElement>('.cdk-overlay-backdrop')).at(-1)!;
  backdrop.dispatchEvent(new MouseEvent('pointerdown', { bubbles: true }));
  backdrop.click();
  TestBed.tick();
}

/** What a write that answers with no body is flushed with. */
export const noContent = { status: 204, statusText: 'No Content' };

/** The element's text as it reads on the page, with each run of white space as one space. */
export function textOf(element: Element): string {
  return element.textContent!.replace(/\s+/g, ' ').trim();
}

/** The button with exactly this text under the root, or undefined when there is none. */
export function findButton(root: ParentNode, text: string): HTMLButtonElement | undefined {
  return Array.from(root.querySelectorAll<HTMLButtonElement>('button')).find((b) => b.textContent?.trim() === text);
}

/** Opens the menu of the row, which holds what can be done to it, and gives what the menu offers, in order. */
export function openRowMenu(row: ParentNode): HTMLButtonElement[] {
  return openMenuFrom(row.querySelector<HTMLButtonElement>('button.row-menu')!);
}

/** Opens the menu the trigger button opens, which is drawn in the page body, and gives what it offers, in order. */
export function openMenuFrom(trigger: HTMLElement): HTMLButtonElement[] {
  // A menu opened earlier is drawn in the same place, so it is cleared first.
  document.body.querySelectorAll('.cdk-overlay-container [data-slot="dropdown-menu"]').forEach((menu) => menu.remove());
  trigger.click();
  return Array.from(document.body.querySelectorAll<HTMLButtonElement>('button[hlmDropdownMenuItem]'));
}

/**
 * Opens the popover the trigger opens, which is drawn in the page body, and gives the choices in its list, in order. A
 * popover still closing from an earlier choice opens again in place, so only the trigger's own popover is read.
 */
export function openPopoverFrom(trigger: HTMLElement): HTMLButtonElement[] {
  trigger.click();
  TestBed.tick();
  const id = trigger.getAttribute('aria-controls');
  const popover = id ? document.getElementById(id) : null;
  return Array.from((popover ?? document.body).querySelectorAll<HTMLButtonElement>('button[data-slot="command-item"]'));
}

/** The choices in the list of the popover that is open. */
export function commandItems(): HTMLButtonElement[] {
  return Array.from(document.body.querySelectorAll<HTMLButtonElement>('.cdk-overlay-container button[data-slot="command-item"]'));
}

/** The item with exactly this text in the row's menu, which it opens, or undefined when the menu has none. */
export function menuItem(row: ParentNode, text: string): HTMLButtonElement | undefined {
  return openRowMenu(row).find((item) => item.textContent?.trim() === text);
}

/** Types into a text box anywhere in the document, since a dialog is drawn outside the page's element. */
export function typeInto(selector: string, text: string): void {
  const box = document.body.querySelector<HTMLInputElement>(selector)!;
  box.value = text;
  box.dispatchEvent(new Event('input'));
}

/** Waits for a dialog matching the selector to open and lets it draw. */
export async function dialogDrawn(selector: string): Promise<void> {
  await vi.waitFor(() => expect(document.body.querySelector(selector)).not.toBeNull());
  TestBed.tick();
  await new Promise((resolve) => setTimeout(resolve));
  TestBed.tick();
}
