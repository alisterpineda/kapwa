import { Component, signal, viewChild } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { PersonForm } from './person-form';

@Component({
  imports: [PersonForm],
  template: `<app-person-form [name]="name()" />`,
})
class Host {
  readonly name = signal('');
  readonly form = viewChild.required(PersonForm);
}

describe('PersonForm', () => {
  let fixture: ComponentFixture<Host>;

  async function open(name: string): Promise<void> {
    fixture = TestBed.createComponent(Host);
    fixture.componentInstance.name.set(name);
    await fixture.whenStable();
  }

  const box = (id: string) => (fixture.nativeElement as HTMLElement).querySelector<HTMLInputElement>(`#${id}`)!;

  it('starts with the name it is given and leaves the parts to the user', async () => {
    await open('Tomas Lind');
    expect(box('person-name').value).toBe('Tomas Lind');
    expect(box('person-given').value).toBe('');
    expect(box('person-surname').value).toBe('');
    expect((fixture.nativeElement as HTMLElement).textContent).toContain('Use given names “Tomas”, surname “Lind”?');
    expect(fixture.componentInstance.form().value()).toEqual({ nameAsWritten: 'Tomas Lind', sex: 'unknown' });

    await open('');
    expect(box('person-name').value).toBe('');
    expect(fixture.componentInstance.form().entered()).toBeNull();
  });
});
