import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { expect } from 'vitest';
import { pendingRequest } from '../testing/http';
import { Site } from './site';

describe('Site', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });

  it('takes the name and the maps the server gives', async () => {
    const site = TestBed.inject(Site);
    const loading = site.load();
    (await pendingRequest(http, '/api/site')).flush({
      siteName: 'The Reyes Family',
      maps: { enabled: true, lightStyleUrl: '/styles/light.json', darkStyleUrl: '/styles/dark.json' },
    });
    await loading;
    expect(site.name()).toBe('The Reyes Family');
    expect(site.maps()).toEqual({ enabled: true, lightStyleUrl: '/styles/light.json', darkStyleUrl: '/styles/dark.json' });
  });

  it('keeps the default name and maps off when the server cannot be asked', async () => {
    const site = TestBed.inject(Site);
    const loading = site.load();
    (await pendingRequest(http, '/api/site')).flush(null, { status: 500, statusText: 'Server Error' });
    await loading;
    expect(site.name()).toBe('Kapwa');
    expect(site.maps()).toEqual({ enabled: false, lightStyleUrl: null, darkStyleUrl: null });
  });
});
