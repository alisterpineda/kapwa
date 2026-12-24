import { DEFAULT_DIALOG_CONFIG, DialogConfig } from '@angular/cdk/dialog';
import { Provider } from '@angular/core';
import { RouterConfigOptions } from '@angular/router';

/**
 * A refused Back is put right by moving forward in the history again. The router's default overwrites the entry that
 * Back landed on, which would lose the page before.
 */
export const routerOptions: RouterConfigOptions = { canceledNavigationResolution: 'computed' };

/**
 * A dialog does not close itself when the history moves, which would be before the router's guards could ask about what
 * was typed in it. The app's frame closes the open dialogs once the guards have let another page open.
 */
export const dialogDefaults: Provider = {
  provide: DEFAULT_DIALOG_CONFIG,
  useValue: Object.assign(new DialogConfig(), { closeOnNavigation: false }),
};
