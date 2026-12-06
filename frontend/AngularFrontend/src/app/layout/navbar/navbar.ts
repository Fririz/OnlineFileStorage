import { Component, inject, signal } from '@angular/core';
import { Router, RouterLink, RouterLinkActive } from '@angular/router';
import{ AuthService } from '../../core/services/auth/auth-service';
import { CommonModule } from '@angular/common';
import { MatToolbarModule } from '@angular/material/toolbar';
import { MatIconModule } from '@angular/material/icon';
import { MatButtonModule } from '@angular/material/button';
@Component({
  selector: 'app-navbar',
  imports: [CommonModule, MatToolbarModule, MatIconModule, MatButtonModule, RouterLink, RouterLinkActive],
  templateUrl: './navbar.html',
  styleUrl: './navbar.scss',
})
export class Navbar {
  readonly authService = inject(AuthService);
  private readonly router = inject(Router);
  readonly logoutError = signal(false);
  readonly signingOut = signal(false);

  logout() {
    if (this.signingOut()) return;
    this.signingOut.set(true);
    this.logoutError.set(false);
    this.authService.logout().subscribe({
      next: () => {
        this.signingOut.set(false);
        this.router.navigate(['/login']);
      },
      error: () => {
        this.signingOut.set(false);
        this.logoutError.set(true);
      },
    });
  }
}
