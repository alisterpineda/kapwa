import { TestBed } from '@angular/core/testing';
import { expect, vi } from 'vitest';
import { ConfirmHost } from '../edit/confirm-dialog';

/** Where a confirmation is asked: the alert dialog the app's frame holds. */
export const confirmDialog = '[role="alertdialog"]';

/** Puts the confirmations' alert dialog on the page, as the app's frame does, for a test that renders a page alone. */
export function hostConfirmations(): void {
  TestBed.createComponent(ConfirmHost).autoDetectChanges();
}

/** Empties the overlays a test drew in the page body, such as dialogs and menus, so none is left for the next test. */
export function clearOverlays(): void {
  document.body.querySelectorAll('.cdk-overlay-container').forEach((c) => (c.innerHTML = ''));
}

/** What a write that answers with no body is flushed with. */
export const noContent = { status: 204, statusText: 'No Content' };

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
