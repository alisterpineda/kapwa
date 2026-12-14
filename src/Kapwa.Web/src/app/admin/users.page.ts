import { DatePipe } from '@angular/common';
import { Component, inject, linkedSignal, signal } from '@angular/core';
import { Router } from '@angular/router';
import { map, of } from 'rxjs';
import { HlmNativeSelect, HlmNativeSelectImports } from '@spartan-ng/helm/native-select';
import { HlmTableImports } from '@spartan-ng/helm/table';
import { ApiService } from '../core/api.service';
import { EditService, writeMessage } from '../core/edit.service';
import { LoadFailed } from '../core/load-failed';
import { AdminUser, AdminUsers } from '../core/models';
import { Loaded, loadOn } from '../core/route-load';
import { Role, SessionService } from '../core/session.service';

/** The roles an admin can give, with what each is called. */
const roles: { value: Role; label: string }[] = [
  { value: 'admin', label: 'Admin' },
  { value: 'editor', label: 'Editor' },
  { value: 'viewer', label: 'Viewer' },
  { value: 'none', label: 'No access' },
];

/** The users who have signed in, with each one's role, which an admin changes here unless roles come from groups. */
@Component({
  imports: [LoadFailed, DatePipe, HlmNativeSelectImports, HlmTableImports],
  template: `
    <h1 class="mb-4 text-2xl font-semibold">Users</h1>
    @if (state(); as current) {
      @if (current.status === 'failed') {
        <app-load-failed />
      } @else if (current.status === 'ready') {
        @let result = current.value;
        @if (result.rolesFromGroups) {
          <p class="text-muted-foreground mb-4">Roles come from the identity provider's groups, so they are set there and shown here as they are.</p>
        }
        @if (message(); as text) {
          <p class="text-destructive mb-4 text-sm" role="alert">{{ text }}</p>
        }
        <div hlmTableContainer class="rounded-md border">
          <table hlmTable>
            <thead hlmTHead>
              <tr hlmTr>
                <th hlmTh scope="col">Name</th>
                <th hlmTh scope="col">Role</th>
                <th hlmTh scope="col">Created</th>
              </tr>
            </thead>
            <tbody hlmTBody>
              @for (user of users(); track user.id) {
                <tr hlmTr>
                  <td hlmTd>{{ user.userName }}</td>
                  <td hlmTd>
                    @if (result.rolesFromGroups) {
                      {{ roleLabel(user.role) }}
                    } @else {
                      <hlm-native-select
                        class="w-40"
                        [selectId]="'role-' + user.id"
                        [attr.aria-label]="'Role of ' + user.userName"
                        [value]="user.role"
                        #picker="hlmNativeSelect"
                        (valueChange)="setRole(user, $any($event), picker)"
                      >
                        @for (role of roles; track role.value) {
                          <option hlmNativeSelectOption [value]="role.value" [selected]="role.value === user.role">{{ role.label }}</option>
                        }
                      </hlm-native-select>
                    }
                  </td>
                  <td hlmTd>{{ user.createdAt | date: 'mediumDate' }}</td>
                </tr>
              }
            </tbody>
          </table>
        </div>
      }
    }
  `,
})
export class UsersPage {
  private readonly api = inject(ApiService);
  private readonly edit = inject(EditService);
  private readonly session = inject(SessionService);
  private readonly router = inject(Router);

  protected readonly roles = roles;
  protected readonly state = loadOn<null, Loaded<AdminUsers>>(
    of(null),
    () => this.api.adminUsers().pipe(map((value): Loaded<AdminUsers> => ({ status: 'ready', value }))),
    () => ({ status: 'failed' }),
    { status: 'loading' },
  );
  /** The users as loaded, with each role changed here since. */
  protected readonly users = linkedSignal<AdminUser[]>(() => {
    const current = this.state();
    return current.status === 'ready' ? current.value.users : [];
  });
  /** Why the last change was refused, or null. */
  protected readonly message = signal<string | null>(null);

  protected roleLabel(role: Role): string {
    return roles.find((r) => r.value === role)?.label ?? role;
  }

  protected setRole(user: AdminUser, role: Role, picker: HlmNativeSelect): void {
    this.message.set(null);
    this.edit.setUserRole(user.id, role).subscribe({
      next: () => {
        this.users.update((all) => all.map((u) => (u.id === user.id ? { ...u, role } : u)));
        // An admin who gave up their own admin role may no longer be here; the start page's guard loads the new role.
        if (user.id === this.session.user()?.userId && role !== 'admin') {
          void this.router.navigateByUrl('/');
        }
      },
      error: (error: unknown) => {
        this.message.set(writeMessage(error));
        // The picker goes back to the role the user still has, which an earlier change may have set since.
        picker.writeValue(this.users().find((u) => u.id === user.id)?.role ?? user.role);
      },
    });
  }
}
