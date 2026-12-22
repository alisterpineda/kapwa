import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { appConfig } from '../app.config';
import { FakeLiveHub, provideFakeLiveHub } from '../testing/live-hub';
import { AppUpdate } from './app-update';
import { BrowserLocation } from './browser-location';

function page(script: string, stylesheet: string): string {
  return `<!doctype html><html><head>
    <link rel="stylesheet" href="${stylesheet}">
  </head><body><app-root></app-root>
    <script src="${script}" type="module"></script>
  </body></html>`;
}

describe('AppUpdate', () => {
  let added: Element[];
  let http: HttpTestingController;

  function setUp(): AppUpdate {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting(), provideFakeLiveHub()] });
    http = TestBed.inject(HttpTestingController);
    return TestBed.inject(AppUpdate);
  }

  async function checkServing(update: AppUpdate, served: string): Promise<void> {
    const done = update.check();
    http.expectOne('/').flush(served);
    await done;
  }

  function showTab(state: 'visible' | 'hidden'): void {
    vi.spyOn(document, 'visibilityState', 'get').mockReturnValue(state);
    document.dispatchEvent(new Event('visibilitychange'));
  }

  beforeEach(() => {
    const script = document.createElement('script');
    script.setAttribute('src', 'main-AAAA.js');
    script.setAttribute('type', 'module');
    const link = document.createElement('link');
    link.setAttribute('rel', 'stylesheet');
    link.setAttribute('href', 'styles-AAAA.css');
    document.head.append(script, link);
    added = [script, link];
  });

  afterEach(() => {
    added.forEach((element) => element.remove());
    vi.restoreAllMocks();
  });

  it('says an update is available when the served page names a script the running page lacks', async () => {
    const update = setUp();
    expect(update.available()).toBe(false);

    await checkServing(update, page('main-BBBB.js', 'styles-AAAA.css'));

    expect(update.available()).toBe(true);
  });

  it('says an update is available when only the stylesheet changed', async () => {
    const update = setUp();
    await checkServing(update, page('main-AAAA.js', 'styles-BBBB.css'));
    expect(update.available()).toBe(true);
  });

  it('says nothing when the served page names the files the running page has', async () => {
    const update = setUp();
    await checkServing(update, page('main-AAAA.js', 'styles-AAAA.css'));
    expect(update.available()).toBe(false);
  });

  it("says nothing when the dev server has swapped the running page's stylesheet for a newer copy", async () => {
    const update = setUp();
    added[1].setAttribute('href', 'http://localhost:4200/styles-AAAA.css?t=1');

    await checkServing(update, page('main-AAAA.js', 'styles-AAAA.css'));

    expect(update.available()).toBe(false);
  });

  it('says nothing when the served text is not a page of scripts and stylesheets', async () => {
    const update = setUp();
    await checkServing(update, '{"error":"not found"}');
    expect(update.available()).toBe(false);
  });

  it('says nothing when the page cannot be fetched', async () => {
    const update = setUp();

    const done = update.check();
    http.expectOne('/').flush('down', { status: 503, statusText: 'Unavailable' });
    await done;

    expect(update.available()).toBe(false);
  });

  it('checks when the tab is shown again and not when it is hidden', () => {
    setUp().start();

    showTab('hidden');
    http.expectNone('/');

    showTab('visible');
    http.expectOne('/');
  });

  it('checks when the hub reconnects, once it is started', () => {
    const update = setUp();
    const hub = TestBed.inject(FakeLiveHub);
    hub.reconnected.next();
    http.expectNone('/');

    update.start();
    hub.reconnected.next();
    http.expectOne('/');
  });

  it('stops checking once an update is known', async () => {
    const update = setUp();
    update.start();
    await checkServing(update, page('main-BBBB.js', 'styles-AAAA.css'));

    showTab('visible');
    TestBed.inject(FakeLiveHub).reconnected.next();

    http.expectNone('/');
  });

  it('stops checking when it is destroyed', () => {
    const update = setUp();
    const check = vi.spyOn(update, 'check');
    update.start();
    const hub = TestBed.inject(FakeLiveHub);

    TestBed.resetTestingModule();
    showTab('visible');
    hub.reconnected.next();

    expect(check).not.toHaveBeenCalled();
  });

  it('is started with the app', () => {
    const start = vi.spyOn(AppUpdate.prototype, 'start');
    TestBed.configureTestingModule({ providers: [...appConfig.providers, provideHttpClientTesting()] });

    TestBed.inject(HttpTestingController);

    expect(start).toHaveBeenCalledOnce();
  });

  it('reloads the page', () => {
    const reload = vi.fn();
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideFakeLiveHub(),
        { provide: BrowserLocation, useValue: { reload } },
      ],
    });

    TestBed.inject(AppUpdate).reload();

    expect(reload).toHaveBeenCalledOnce();
  });
});
