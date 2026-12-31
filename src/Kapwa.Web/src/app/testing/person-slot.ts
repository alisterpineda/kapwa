import { HttpTestingController } from '@angular/common/http/testing';
import { SearchHit } from '../core/models';
import { commandItems, textOf } from './dialog';
import { openRequest } from './http';

/** Who stands in an `app-person-slot`, or null while it asks for someone. */
export function personInSlot(slot: HTMLElement): string | null {
  const name = slot.querySelector('.slot-name');
  return name ? textOf(name) : null;
}

/** The search box of the slot that is open, whose list is drawn in the page body. */
export function slotSearchBox(): HTMLInputElement {
  return document.body.querySelector<HTMLInputElement>('.cdk-overlay-container hlm-command-input input')!;
}

/** What a test does with an `app-person-slot`, letting the page settle with `draw` after each step. */
export function personSlots(http: HttpTestingController, draw: () => Promise<void>) {
  return {
    /** Opens the slot's list. */
    async open(slot: HTMLElement): Promise<void> {
      slot.querySelector<HTMLButtonElement>('button.slot')!.click();
      await draw();
    },
    /** Types into the open slot's search, which answers with these hits. */
    async search(q: string, hits: SearchHit[]): Promise<void> {
      const box = slotSearchBox();
      box.value = q;
      box.dispatchEvent(new Event('input'));
      const request = await openRequest(http, (r) => r.url === '/api/search' && r.params.get('q') === q);
      request.flush({ kind: 'person', truncated: false, results: hits });
      await draw();
    },
    /** Clicks the choice with this text. */
    async pick(text: string): Promise<void> {
      commandItems().find((choice) => textOf(choice) === text)!.click();
      await draw();
    },
  };
}
