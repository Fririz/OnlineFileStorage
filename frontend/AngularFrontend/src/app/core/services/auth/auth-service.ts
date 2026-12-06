import { Injectable, inject, signal } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { catchError, map, of, tap } from 'rxjs';
import { environment } from '../../../../environments/environment';
import { User } from '../../models/User.model';

@Injectable({
  providedIn: 'root',
})
export class AuthService {
  private readonly http = inject(HttpClient);
  private readonly apiUrl = environment.apiUrl;
  private readonly loggedIn = signal(false);
  readonly isLoggedIn = this.loggedIn.asReadonly();

  login(dto: User) {
    return this.http.post(`${this.apiUrl}/sessions`, dto).pipe(
      tap(() => this.loggedIn.set(true)),
    );
  }

  register(dto: User) {
    return this.http.post(`${this.apiUrl}/users`, dto);
  }

  logout() {
    return this.http.delete<void>(`${this.apiUrl}/sessions`).pipe(
      tap(() => this.loggedIn.set(false)),
    );
  }

  checkSession() {
    return this.http.get(`${this.apiUrl}/users/me`).pipe(
      map(() => true),
      catchError(() => of(false)),
      tap((authenticated) => this.loggedIn.set(authenticated)),
    );
  }
}
