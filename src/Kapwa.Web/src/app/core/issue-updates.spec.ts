import { TestBed } from '@angular/core/testing';
import { FakeLiveHub, provideFakeLiveHub } from '../testing/live-hub';
import { IssueUpdates } from './issue-updates';

describe('IssueUpdates', () => {
  it('goes up when the hub says that the issues changed, when it connects and when it is told', () => {
    TestBed.configureTestingModule({ providers: [provideFakeLiveHub()] });
    const updates = TestBed.inject(IssueUpdates);
    const hub = TestBed.inject(FakeLiveHub);
    expect(updates.version()).toBe(0);

    hub.issuesChanged.next();
    expect(updates.version()).toBe(1);
    hub.connected.next();
    expect(updates.version()).toBe(2);
    updates.bump();
    expect(updates.version()).toBe(3);
  });
});
