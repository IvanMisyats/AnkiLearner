import { HttpClient } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { CourseDto, SettingsDto } from './api.types';
import { AuthService } from './auth.service';

/** Where each device remembers the course it used last. */
const STORAGE_KEY = 'ankilearner.course';

/**
 * Which learning language ("course") this browser tab works in (design record
 * multi-language.md). Every API call names it in a header (course.interceptor.ts); the server
 * scopes the dictionary, study and Translate to it. A call without the header gets the primary
 * course, the first in the user's list.
 *
 * The choice is kept per tab, in memory, and seeded from localStorage: a device opens in the
 * course it used last, and switching in one tab never moves another tab's open session.
 */
@Injectable({ providedIn: 'root' })
export class CourseService {
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  private readonly http = inject(HttpClient);
  /** True between the two navigations of switchTo. */
  private switching = false;

  /** The user's courses, primary first (they arrive with the settings at sign-in). */
  readonly courses = computed<CourseDto[]>(() => this.auth.settings()?.courses ?? []);
  readonly primary = computed<CourseDto | null>(() => this.courses()[0] ?? null);
  /** More than one course: only then do the switcher and per-course lists show. */
  readonly several = computed(() => this.courses().length > 1);

  /** The code this tab picked. It may name a course removed meanwhile: see `active`. */
  private readonly chosen = signal<string | null>(readStoredCourse());

  /** This tab's course: the one picked while it still exists, otherwise the primary. */
  readonly active = computed<CourseDto | null>(
    () => this.courses().find((c) => c.languageCode === this.chosen()) ?? this.primary(),
  );
  readonly activeCode = computed(() => this.active()?.languageCode ?? null);
  readonly isPrimaryActive = computed(() => this.activeCode() === this.primary()?.languageCode);

  find(code: string): CourseDto | null {
    return this.courses().find((c) => c.languageCode === code) ?? null;
  }

  /** The known languages of the course for `code` (a word's own course); [] if it is gone. */
  knownLanguagesOf(code: string): string[] {
    return this.find(code)?.knownLanguages ?? [];
  }

  /** Makes `code` this tab's course and the device's default. False for a code that is not
   *  one of the user's courses (nothing changes then). */
  select(code: string): boolean {
    if (!this.find(code)) return false;
    this.chosen.set(code);
    try {
      localStorage.setItem(STORAGE_KEY, code);
    } catch {
      // Storage can be off (private mode, blocked site data): the choice then lasts for this tab.
    }
    return true;
  }

  /**
   * Switches this tab to `code`, then shows `url` (default: the current page) again in that
   * course. Angular keeps a page's component, and the data it loaded, while its URL stays the
   * same. A hop through an empty route makes the page start over and load its data again.
   * `skipLocationChange` keeps the hop out of the address bar and the Back history.
   */
  async switchTo(code: string, url = this.router.url): Promise<void> {
    // A second switch during the hop would read '/switching' as the page to return to and stay
    // on the empty page: it is ignored instead (a double tap).
    if (this.switching || !this.select(code)) return;
    this.switching = true;
    try {
      await this.router.navigateByUrl('/switching', { skipLocationChange: true });
      await this.router.navigateByUrl(url);
    } finally {
      this.switching = false;
    }
  }

  /** Loads the course list again (a course was removed in another tab or on another device). */
  async reload(): Promise<void> {
    try {
      this.auth.refreshSettings(await firstValueFrom(this.http.get<SettingsDto>('/api/settings')));
    } catch {
      // The caller's request fails as it was; nothing else to do here.
    }
  }

  /** Replaces the list after a change: the courses API answers with the whole list. */
  setCourses(courses: CourseDto[]): void {
    const settings = this.auth.settings();
    if (settings) this.auth.refreshSettings({ ...settings, courses });
  }
}

function readStoredCourse(): string | null {
  try {
    return localStorage.getItem(STORAGE_KEY);
  } catch {
    return null;
  }
}
