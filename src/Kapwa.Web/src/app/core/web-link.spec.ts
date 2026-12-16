import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { WebLink, webAddress, webHostLabel } from './web-link';

@Component({
  imports: [WebLink],
  template: '<app-web-link [url]="url()" />',
})
class Host {
  readonly url = signal<string | null>(null);
}

function render(url: string | null): HTMLElement {
  const fixture = TestBed.createComponent(Host);
  fixture.componentInstance.url.set(url);
  fixture.detectChanges();
  return fixture.nativeElement as HTMLElement;
}

describe('WebLink', () => {
  it('links a web address and shows any other text plainly', () => {
    for (const url of ['https://example.org/a', 'HTTP://Example.org/b']) {
      const element = render(url);
      const anchors = element.querySelectorAll('a');
      expect(anchors.length, url).toBe(1);
      expect(anchors[0].getAttribute('href'), url).toBe(url);
      expect(anchors[0].textContent?.trim(), url).toBe(url);
      expect(anchors[0].getAttribute('target'), url).toBe('_blank');
      expect(anchors[0].getAttribute('rel'), url).toBe('noopener noreferrer');
    }
    for (const text of ['javascript:alert(1)', 'ftp://example.org/x', 'film 7768840']) {
      const element = render(text);
      expect(element.querySelectorAll('a').length, text).toBe(0);
      expect(element.textContent?.trim(), text).toBe(text);
    }
  });

  it('shows nothing for a blank or missing URL', () => {
    for (const url of [null, '', '   ']) {
      const element = render(url);
      expect(element.querySelectorAll('a').length).toBe(0);
      expect(element.textContent?.trim()).toBe('');
    }
  });

  it('reads only http and https as a web address', () => {
    expect(webAddress(' https://example.org ')).toBe('https://example.org');
    expect(webAddress('javascript:alert(1)')).toBeNull();
    expect(webAddress(undefined)).toBeNull();
  });

  it('formats a compact hostname label for valid web addresses and returns null otherwise', () => {
    expect(webHostLabel('https://www.familysearch.org/search/film/007768845')).toBe('familysearch.org ↗');
    expect(webHostLabel('http://example.org/a')).toBe('example.org ↗');
    expect(webHostLabel('javascript:alert(1)')).toBeNull();
    expect(webHostLabel('https://not a url')).toBeNull();
    expect(webHostLabel(null)).toBeNull();
  });
});
