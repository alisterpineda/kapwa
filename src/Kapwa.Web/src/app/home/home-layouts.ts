import { Injectable, inject } from '@angular/core';
import { Observable, defer, of } from 'rxjs';
import { ApiService } from '../core/api.service';
import { EditService } from '../core/edit.service';
import { keepPreference, readPreference } from '../core/preferences';
import { SessionService } from '../core/session.service';
import { StoredLayout } from './widgets';

/** Where the browser keeps the layout of someone signed in with a shared password, whose session has no user to keep it for. */
const key = 'kapwa.home';

const nothingKept: StoredLayout = { template: null, widgets: null };

/** Reads and keeps the reader's own layout of the home page: on their account, or in this browser for a shared password's session. */
@Injectable({ providedIn: 'root' })
export class HomeLayouts {
  private readonly api = inject(ApiService);
  private readonly edit = inject(EditService);
  private readonly session = inject(SessionService);

  /** The layout kept, with nothing in it for someone who has kept none or has no session. */
  load(): Observable<StoredLayout> {
    const user = this.session.user();
    if (!user) {
      return of(nothingKept);
    }
    return user.userId ? this.api.homeLayout() : defer(() => of(parsed(readPreference(key))));
  }

  /** Keeps the layout in place of the one before. */
  save(layout: StoredLayout): Observable<void> {
    return this.session.user()?.userId ? this.edit.setHomeLayout(layout) : keepPreference(key, JSON.stringify(layout), 'your layout');
  }
}

/** The layout in what the browser kept, or nothing when that is no layout. */
function parsed(json: string | null): StoredLayout {
  try {
    const kept: unknown = JSON.parse(json ?? 'null');
    return isLayout(kept) ? { template: kept.template, widgets: kept.widgets } : nothingKept;
  } catch {
    return nothingKept;
  }
}

function isLayout(kept: unknown): kept is StoredLayout {
  const { template, widgets } = (kept ?? {}) as Partial<Record<keyof StoredLayout, unknown>>;
  if (widgets === null) {
    return template === 'research' || template === 'family';
  }
  return (
    template === null &&
    Array.isArray(widgets) &&
    widgets.every((widget) => typeof widget?.key === 'string' && [1, 2, 3].includes(widget.width)) &&
    new Set(widgets.map((widget) => widget.key)).size === widgets.length
  );
}
