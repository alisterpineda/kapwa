import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { SearchBox, SearchResubmit } from './search-box';

@Component({ imports: [SearchBox], template: `<app-search-box />` })
class Host {}

describe('SearchBox', () => {
  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideRouter([{ path: '', component: Host }])],
    });
  });

  async function open(url: string): Promise<HTMLElement> {
    const harness = await RouterTestingHarness.create(url);
    harness.detectChanges();
    return harness.routeNativeElement as HTMLElement;
  }

  function submit(page: HTMLElement, text: string): void {
    const input = page.querySelector('input') as HTMLInputElement;
    input.value = text;
    input.dispatchEvent(new Event('input'));
    page.querySelector('form')!.dispatchEvent(new Event('submit'));
  }

  it('puts the submitted text in the search address', async () => {
    const page = await open('/');
    expect(page.querySelector('button')?.hasAttribute('hlmBtn')).toBe(true);
    submit(page, 'ramasola');

    await vi.waitFor(() => expect(TestBed.inject(Router).url).toBe('/?q=ramasola'));
  });

  it('shows the text already searched for', async () => {
    const page = await open('/?q=jose');
    expect((page.querySelector('input') as HTMLInputElement).value).toBe('jose');
  });

  it('asks for the search again when the text is already in the URL', async () => {
    const page = await open('/?q=jose');
    const resubmitted = vi.fn();
    TestBed.inject(SearchResubmit).requests.subscribe(resubmitted);
    submit(page, 'jose');

    expect(resubmitted).toHaveBeenCalledTimes(1);
    expect(TestBed.inject(Router).url).toBe('/?q=jose');
  });
});
