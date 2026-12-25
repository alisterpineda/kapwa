import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { IssueUpdates } from '../core/issue-updates';
import { Role } from '../core/session.service';
import { answerRecordIssues, issueView, namingPeople } from '../testing/issue';
import { provideFakeLiveHub } from '../testing/live-hub';
import { signInAs } from '../testing/session';
import { IssueNotice } from './issue-notice';

const twice = issueView('a', { ...namingPeople(['Ben Cruz']), kind: 'duplicate_relationship' });
const loop = issueView('b', { ...namingPeople(['Ben Cruz']), kind: 'parent_child_loop' });

describe('IssueNotice', () => {
  let http: HttpTestingController;
  let fixture: ComponentFixture<IssueNotice>;
  let element: HTMLElement;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([]), provideFakeLiveHub()],
    });
    http = TestBed.inject(HttpTestingController);
  });

  async function draw(role: Role | null = 'editor'): Promise<void> {
    if (role) {
      signInAs(role);
    }
    fixture = TestBed.createComponent(IssueNotice);
    fixture.componentRef.setInput('type', 'person');
    fixture.componentRef.setInput('recordId', 'p1');
    element = fixture.nativeElement as HTMLElement;
    await settle();
  }

  async function settle(): Promise<void> {
    await fixture.whenStable();
    fixture.detectChanges();
  }

  const sentences = () => Array.from(element.querySelectorAll('li'), (li) => li.textContent!.trim());
  const title = () => element.querySelector('[hlmAlertTitle]')?.textContent?.trim();

  it('says what is wrong with the record and links the others', async () => {
    await draw();
    const request = await answerRecordIssues(http, [twice, loop]);
    await settle();

    expect(request.request.params.get('recordType')).toBe('person');
    expect(request.request.params.get('recordId')).toBe('p1');
    expect(request.request.params.get('pageSize')).toBe('200');
    expect(title()).toBe('2 issues');
    expect(sentences()).toEqual(['Ben Cruz is recorded as a parent twice', 'Is their own ancestor, through Ben Cruz']);
    expect(element.querySelector('li a')!.getAttribute('href')).toBe('/persons/x1');
    expect(element.querySelector('[role="status"] ng-icon')).not.toBeNull();
    expect(element.querySelector('button')).toBeNull();
  });

  it('reads again when the issues changed, and goes when there are none left', async () => {
    await draw();
    await answerRecordIssues(http, [twice]);
    await settle();

    TestBed.inject(IssueUpdates).bump();
    await settle();
    // What was read stays until the new answer is in.
    expect(title()).toBe('1 issue');

    await answerRecordIssues(http, []);
    await settle();
    expect(element.textContent).toBe('');
    expect(element.querySelector('[role="status"]')).toBeNull();
  });

  it('clears at once when it is given another record', async () => {
    await draw();
    await answerRecordIssues(http, [twice]);
    await settle();
    expect(sentences()).toHaveLength(1);

    fixture.componentRef.setInput('recordId', 'p2');
    await settle();
    expect(element.textContent).toBe('');

    const request = await answerRecordIssues(http, [loop]);
    expect(request.request.params.get('recordId')).toBe('p2');
    await settle();
    expect(sentences()).toHaveLength(1);
  });

  it('shows nothing when the read fails', async () => {
    await draw();
    http.expectOne((r) => r.url === '/api/issues').flush(null, { status: 500, statusText: 'Server Error' });
    await settle();
    expect(element.textContent).toBe('');
  });

  it('tells a viewer', async () => {
    await draw('viewer');
    await answerRecordIssues(http, [twice]);
    await settle();

    expect(sentences()).toEqual(['Ben Cruz is recorded as a parent twice']);
    expect(element.querySelector('li a')!.getAttribute('href')).toBe('/persons/x1');
    expect(element.querySelector('button')).toBeNull();
  });

  it.each(['guest', null] as const)('sends nothing and shows nothing to %s', async (role) => {
    await draw(role);
    TestBed.inject(IssueUpdates).bump();
    await settle();

    http.expectNone(() => true);
    expect(element.textContent).toBe('');
  });
});
