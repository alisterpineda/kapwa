import { NgComponentOutlet } from '@angular/common';
import { Component, DestroyRef, ElementRef, Injector, Signal, Type, afterNextRender, computed, inject, linkedSignal, signal, viewChild, viewChildren } from '@angular/core';
import { RouterLink } from '@angular/router';
import { provideIcons } from '@ng-icons/core';
import { lucideBookOpen } from '@ng-icons/lucide';
import { forkJoin, map } from 'rxjs';
import { HlmAlertImports } from '@spartan-ng/helm/alert';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmButtonGroupImports } from '@spartan-ng/helm/button-group';
import { ApiService } from '../core/api.service';
import { ListFailed } from '../core/list-failed';
import { OpenFailures } from '../core/open-failures';
import { PageNotice } from '../core/page-notice';
import { loadOnOpen, readyValue } from '../core/route-load';
import { SessionService } from '../core/session.service';
import { Site } from '../core/site';
import { HasUnsavedChanges } from '../core/unsaved-changes.guard';
import { NewRecords } from '../edit/new-records';
import { HomeWidget } from './home-widget';
import { writeMessage } from '../core/edit.service';
import { HomeLayouts } from './home-layouts';
import { LOAD_LAYOUT_EDITOR, LayoutDraft } from './layout-draft';
import type { LayoutEditor } from './layout-editor';
import { StoredLayout, TemplateName, gridClass, layoutOf, offeredOf, spanClasses, toStore } from './widgets';

/**
 * The home page: a dashboard of widgets, in the reader's own layout or that of a template, which Customize lets whoever has
 * a session arrange. A tree that holds nothing yet says how to start instead.
 */
@Component({
  imports: [HlmAlertImports, HlmButton, HlmButtonGroupImports, HomeWidget, ListFailed, NgComponentOutlet, PageNotice, RouterLink],
  providers: [provideIcons({ lucideBookOpen }), LayoutDraft],
  host: {
    class: 'mx-auto block w-full p-4 md:p-6',
    '[class]': "editor() ? 'max-w-7xl' : 'max-w-5xl'",
    '(window:beforeunload)': 'onBeforeUnload($event)',
  },
  template: `
    <header class="mb-4 flex flex-wrap items-center gap-2">
      <h1 class="me-auto text-2xl font-semibold">{{ site.name() }}</h1>
      @if (editor()) {
        <div class="flex flex-wrap items-center gap-2">
          <span class="text-muted-foreground text-sm" id="start-from">Start from</span>
          <div hlmButtonGroup aria-labelledby="start-from">
            @for (template of starts; track template.name) {
              <button hlmBtn type="button" variant="outline" (click)="startFrom(template)">{{ template.title }}</button>
            }
          </div>
          <div class="flex gap-2">
            <button #cancelButton hlmBtn type="button" variant="ghost" (click)="cancel()">Cancel</button>
            <button hlmBtn type="button" (click)="done()">Done</button>
          </div>
        </div>
      } @else {
        @if (customizable()) {
          <button #customizeButton hlmBtn type="button" variant="ghost" (click)="customize()">Customize</button>
        }
        @if (session.canEdit() && !empty()) {
          <button hlmBtn type="button" variant="outline" (click)="newRecords.create('persons')">New person</button>
          <a hlmBtn routerLink="/citations/new">New citation</a>
        }
      }
    </header>
    <p class="layout-change sr-only" aria-live="polite">{{ draft.said() }}</p>
    @if (message(); as text) {
      <div hlmAlert variant="destructive" class="mb-4"><p hlmAlertDescription>{{ text }}</p></div>
    }
    @switch (holdings.state().status) {
      @case ('failed') {
        <app-list-failed what="the home page" (again)="holdings.reload()" />
      }
      @case ('ready') {
        @if (empty()) {
          <app-page-notice
            class="start-here"
            icon="lucideBookOpen"
            heading="Nothing here yet"
            [text]="session.canEdit() ? 'Start with a citation, such as a baptism or a marriage in a register, and add the people it names. Or add a person on their own.' : 'Nothing has been added to the tree yet.'"
            [inPage]="true"
          >
            @if (session.canEdit()) {
              <div class="flex flex-wrap justify-center gap-2">
                <a hlmBtn routerLink="/citations/new">New citation</a>
                <button hlmBtn type="button" variant="outline" (click)="newRecords.create('persons')">New person</button>
              </div>
            }
          </app-page-notice>
        } @else if (editor(); as editor) {
          <div [attr.inert]="saving() ? '' : null"><ng-container [ngComponentOutlet]="editor" /></div>
        } @else if (bare()) {
          <p class="text-muted-foreground">There are no widgets on your home page. Choose Customize to add some.</p>
        } @else {
          @if (blank()) {
            <p class="text-muted-foreground">Your widgets have nothing to show yet. Choose Customize to add others.</p>
          }
          <div class="@container/widgets">
            <div [class]="gridClass">
              @for (widget of drawn(); track widget.key) {
                <app-home-widget [key]="widget.key" [class]="spanClasses[widget.width]" />
              }
            </div>
          </div>
        }
      }
    }
  `,
})
export class HomePage implements HasUnsavedChanges {
  protected readonly session = inject(SessionService);
  protected readonly site = inject(Site);
  protected readonly newRecords = inject(NewRecords);
  private readonly api = inject(ApiService);
  private readonly layouts = inject(HomeLayouts);
  private readonly loadEditor = inject(LOAD_LAYOUT_EDITOR);
  private readonly failures = inject(OpenFailures);
  private readonly injector = inject(Injector);
  private readonly destroyRef = inject(DestroyRef);
  protected readonly draft = inject(LayoutDraft);

  protected readonly gridClass = gridClass;
  protected readonly spanClasses = spanClasses;

  /** Whether the tree holds anyone or any citation, which is all the page asks for itself: each widget loads its own. */
  protected readonly holdings = loadOnOpen(() =>
    forkJoin({ persons: this.api.recentPersons(1), citations: this.api.citations(null, 1) }).pipe(
      map(({ persons, citations }) => ({ empty: persons.results.length === 0 && citations.results.length === 0 })),
    ),
  );
  private readonly held = readyValue(this.holdings.state);
  protected readonly empty = computed(() => this.held()?.empty === true);

  private readonly kept = loadOnOpen(() => this.layouts.load());
  /** The layout kept, which a save replaces; null until it is read. One that could not be read stands for none. */
  private readonly stored = linkedSignal<StoredLayout | null>(() => {
    const kept = this.kept.state();
    return kept.status === 'ready' ? kept.value : kept.status === 'loading' ? null : { template: null, widgets: null };
  });
  private readonly layout = computed(() => {
    const stored = this.stored();
    return stored ? layoutOf(stored, this.session.user()?.role) : [];
  });
  /** The widgets of the layout that the reader is offered. */
  protected readonly drawn = computed(() => offeredOf(this.layout(), this.session));
  /** Whether the reader's own layout, once read, has none of those. */
  protected readonly bare = computed(() => this.stored() !== null && this.drawn().length === 0);
  private readonly widgets = viewChildren(HomeWidget);
  /** Whether there are widgets on the page and each of them draws nothing. */
  protected readonly blank = computed(() => this.widgets().length > 0 && this.widgets().every((widget) => widget.undrawn()));

  /** Whether the reader can arrange the page. Not while their own layout could not be read, which a save would replace unseen. */
  protected readonly customizable = computed(
    () => this.session.user() !== null && this.kept.state().status === 'ready' && this.held()?.empty === false,
  );
  protected readonly starts: { name: TemplateName; title: string }[] = [
    { name: 'research', title: 'Research' },
    { name: 'family', title: 'Family' },
  ];
  /** What arranges the widgets, while the page is in Customize. */
  protected readonly editor = signal<Type<LayoutEditor> | null>(null);
  /** Why the last save was refused, or null. */
  protected readonly message = signal<string | null>(null);
  protected readonly saving = signal(false);
  private opening = false;
  private readonly customizeButton = viewChild('customizeButton', { read: ElementRef<HTMLElement> });
  private readonly cancelButton = viewChild('cancelButton', { read: ElementRef<HTMLElement> });

  /** Used by `unsavedChangesGuard` to warn before navigating away from a layout that was changed. */
  hasUnsavedChanges(): boolean {
    return this.editor() !== null && this.draft.changed();
  }

  protected onBeforeUnload(event: BeforeUnloadEvent): void {
    if (this.hasUnsavedChanges()) {
      event.preventDefault();
    }
  }

  /** Turns the page into Customize, once the code for it is there. */
  protected async customize(): Promise<void> {
    if (this.opening) {
      return;
    }
    this.opening = true;
    try {
      const editor = await this.loadEditor();
      this.draft.begin(this.layout());
      this.editor.set(editor);
      this.focus(this.cancelButton);
    } catch {
      if (!this.destroyRef.destroyed) {
        await this.failures.tell('layout editor');
      }
    } finally {
      this.opening = false;
    }
  }

  /** What is being saved stays as it is until the answer is there. */
  protected startFrom({ name, title }: { name: TemplateName; title: string }): void {
    if (!this.saving()) {
      this.draft.startFrom(name, title);
    }
  }

  protected cancel(): void {
    if (!this.saving()) {
      this.leaveCustomize();
    }
  }

  /** Keeps the layout as arranged, and stays in Customize when it could not be. */
  protected done(): void {
    if (this.saving()) {
      return;
    }
    const layout = toStore(this.draft.widgets());
    this.message.set(null);
    this.saving.set(true);
    this.layouts.save(layout).subscribe({
      next: () => {
        this.saving.set(false);
        this.stored.set(layout);
        this.leaveCustomize();
      },
      error: (error: unknown) => {
        this.saving.set(false);
        this.message.set(writeMessage(error));
      },
    });
  }

  private leaveCustomize(): void {
    this.message.set(null);
    this.draft.said.set('');
    this.editor.set(null);
    this.focus(this.customizeButton);
  }

  /** Puts the keyboard on the button once it is drawn, in place of the one that was used, which is gone. */
  private focus(button: Signal<ElementRef<HTMLElement> | undefined>): void {
    if (!this.destroyRef.destroyed) {
      afterNextRender(() => button()?.nativeElement.focus(), { injector: this.injector });
    }
  }
}
