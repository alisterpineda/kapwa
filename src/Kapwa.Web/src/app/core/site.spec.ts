import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Title } from '@angular/platform-browser';
import { expect } from 'vitest';
import { pendingRequest } from '../testing/http';
import { Site } from './site';

describe('Site', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });

  it('takes the name the server gives and titles the tab with it', async () => {
    const site = TestBed.inject(Site);
    const loading = site.load();
    (await pendingRequest(http, '/api/site')).flush({ siteName: 'The Reyes Family' });
    await loading;
    expect(site.name()).toBe('The Reyes Family');
    TestBed.tick();
    expect(TestBed.inject(Title).getTitle()).toBe('The Reyes Family');
  });

  it('keeps the default name when the server cannot be asked', async () => {
    const site = TestBed.inject(Site);
    const loading = site.load();
    (await pendingRequest(http, '/api/site')).flush(null, { status: 500, statusText: 'Server Error' });
    await loading;
    expect(site.name()).toBe('Kapwa');
  });
});
