import { TestBed } from '@angular/core/testing';
import { expect, vi } from 'vitest';

/** What a write that answers with no body is flushed with. */
export const noContent = { status: 204, statusText: 'No Content' };

/** The button with exactly this text under the root, or undefined when there is none. */
export function findButton(root: ParentNode, text: string): HTMLButtonElement | undefined {
  return Array.from(root.querySelectorAll<HTMLButtonElement>('button')).find((b) => b.textContent?.trim() === text);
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
