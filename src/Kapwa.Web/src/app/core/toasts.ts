import { Injectable } from '@angular/core';
import { toast } from '@spartan-ng/brain/sonner';

/** Short notices that show in a corner of the app for a few seconds, drawn by the toaster in the app's frame. */
@Injectable({ providedIn: 'root' })
export class Toasts {
  /** Says that something could not be done, with why under it when there is more to say. */
  error(title: string, description?: string): void {
    toast.error(title, description ? { description } : undefined);
  }

  /** Says that something was done. It goes sooner than an error, since there is nothing in it to act on. */
  success(title: string): void {
    toast.success(title, { duration: 2000 });
  }
}
