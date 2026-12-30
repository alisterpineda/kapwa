import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Component, inject } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { HlmDialogService } from '@spartan-ng/helm/dialog';
import { MediaView } from '../core/models';
import { clearOverlays, dialogDrawn, dialogGone, findButton, noContent, typeInto } from '../testing/dialog';
import { CitationImageDialog, CitationImageDialogContext, CitationImageDialogResult } from './citation-image-dialog';

function storedMedia(overrides: Partial<MediaView> = {}): MediaView {
  return {
    mediaId: 'm1',
    citationId: 'c1',
    citationHoldingId: 'h1',
    sourceId: null,
    holdingIds: [],
    contentType: 'image/png',
    byteSize: 2048,
    sha256: 'abc',
    untrusted: { name: 'Register page', originalFileName: 'page.png', notes: null },
    ...overrides,
  };
}

@Component({ template: '' })
class DialogOpener {
  private readonly dialogs = inject(HlmDialogService);
  result: CitationImageDialogResult | undefined;

  open(context: CitationImageDialogContext): void {
    this.dialogs.open<CitationImageDialogResult>(CitationImageDialog, { context }).closed$.subscribe((value) => {
      this.result = value;
    });
  }
}

describe('CitationImageDialog', () => {
  let http: HttpTestingController;
  let opener: DialogOpener;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(DialogOpener);
    opener = fixture.componentInstance;
  });

  afterEach(() => {
    http.verify();
    clearOverlays();
  });

  it('shows metadata with dimensions, lets the name be cleared to null, and updates repository copy', async () => {
    opener.open({
      kind: 'stored',
      media: storedMedia(),
      copies: [
        { id: 'h1', name: 'FamilySearch' },
        { id: 'h2', name: 'National Archives' },
      ],
      dimensions: { width: 2400, height: 3200 },
    });
    await dialogDrawn('app-citation-image-dialog');
    const dialog = document.body.querySelector('app-citation-image-dialog')!;
    expect(dialog.textContent).toContain('Uploaded as page.png · PNG · 2.0 KB · 2400 × 3200');
    expect(dialog.querySelector<HTMLInputElement>('#citation-image-name')!.value).toBe('Register page');

    typeInto('#citation-image-name', '   ');
    const select = dialog.querySelector<HTMLSelectElement>('[data-image-copy] select')!;
    select.value = '';
    select.dispatchEvent(new Event('change'));
    findButton(dialog, 'Save')!.click();

    const put = http.expectOne('/api/media/m1');
    expect(put.request.method).toBe('PUT');
    expect(put.request.body).toEqual({ name: null, citationHoldingId: null });
    put.flush(null, noContent);
    await dialogGone('app-citation-image-dialog');
    expect(opener.result).toBe(true);
  });

  it('starts with an empty Name box when the image still uses its original file name, and omits Came from without copies', async () => {
    opener.open({
      kind: 'stored',
      media: storedMedia({ citationHoldingId: null, untrusted: { name: 'page.png', originalFileName: 'page.png', notes: null } }),
      copies: [],
      dimensions: null,
    });
    await dialogDrawn('app-citation-image-dialog');
    const dialog = document.body.querySelector('app-citation-image-dialog')!;
    const input = dialog.querySelector<HTMLInputElement>('#citation-image-name')!;
    expect(input.value).toBe('');
    expect(input.placeholder).toBe('page.png');
    expect(dialog.querySelector('[data-image-copy]')).toBeNull();
  });

  it('returns the custom name for a pending image without calling the server', async () => {
    opener.open({
      kind: 'pending',
      pending: { id: 'p1', file: new File([new Uint8Array(512)], 'scan.jpg', { type: 'image/jpeg' }), url: 'blob:p1', name: null },
      dimensions: { width: 800, height: 600 },
    });
    await dialogDrawn('app-citation-image-dialog');
    const dialog = document.body.querySelector('app-citation-image-dialog')!;
    expect(dialog.textContent).toContain('scan.jpg · JPEG · 512 B · 800 × 600');
    expect(dialog.querySelector('[data-image-copy]')).toBeNull();

    typeInto('#citation-image-name', 'Entry 33');
    findButton(dialog, 'Save')!.click();
    await dialogGone('app-citation-image-dialog');
    expect(opener.result).toEqual({ name: 'Entry 33' });
  });
});
