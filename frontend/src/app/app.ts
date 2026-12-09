import { Component, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatMenuModule } from '@angular/material/menu';
import { MatToolbarModule } from '@angular/material/toolbar';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { SettingsApi } from './core/api.services';
import { Language } from './core/api.types';
import { AuthService } from './core/auth.service';
import { CourseService } from './core/course.service';

@Component({
  selector: 'app-root',
  imports: [
    RouterOutlet, RouterLink, RouterLinkActive, MatToolbarModule, MatButtonModule, MatIconModule,
    MatMenuModule,
  ],
  templateUrl: './app.html',
  styleUrl: './app.scss',
})
export class App {
  protected readonly auth = inject(AuthService);
  protected readonly courses = inject(CourseService);
  private readonly languages = signal<Language[]>([]);

  constructor() {
    // The catalog is public and small: load it once for the language switcher's names.
    firstValueFrom(inject(SettingsApi).languages())
      .then((languages) => this.languages.set(languages))
      .catch(() => {});
  }

  languageName(code: string): string {
    return this.languages().find((l) => l.code === code)?.name ?? code.toUpperCase();
  }

  /** Reloads the current page in the chosen language. */
  switchCourse(code: string): void {
    if (code !== this.courses.activeCode()) this.courses.switchTo(code);
  }

  logout(): void {
    this.auth.logout();
  }
}
