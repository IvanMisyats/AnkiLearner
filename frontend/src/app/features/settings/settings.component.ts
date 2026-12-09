import { Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { Observable, firstValueFrom } from 'rxjs';
import { CoursesApi, SettingsApi } from '../../core/api.services';
import { CourseDto, Language, UpdateSettingsRequest } from '../../core/api.types';
import { AuthService } from '../../core/auth.service';
import { ConfirmService } from '../../core/confirm.service';
import { CourseService } from '../../core/course.service';
import { NotifyService } from '../../core/notify.service';
import { CourseFormComponent, CourseFormValue } from './course-form.component';

/**
 * Settings: the languages the user learns (one course each, saved one at a time), then the
 * scheduler settings, which are the same for every language.
 */
@Component({
  selector: 'app-settings',
  imports: [
    FormsModule, MatCardModule, MatFormFieldModule, MatInputModule, MatButtonModule, MatIconModule,
    CourseFormComponent,
  ],
  template: `
    <div class="page">
      <h1>Settings</h1>

      <mat-card appearance="outlined">
        <mat-card-content>
          <h2>Languages you learn</h2>
          <p class="hint">
            Each language has its own dictionary and study. The first is your main language: it
            opens by default and comes first on the home page.
          </p>

          @for (course of courses.courses(); track course.languageCode; let i = $index, first = $first) {
            <section class="course">
              <div class="course-head">
                <h3>
                  {{ languageName(course.languageCode) }}
                  @if (first && courses.several()) { <em>(main)</em> }
                </h3>
                @if (!first) {
                  <button mat-icon-button (click)="moveUp(i)" [disabled]="busy()"
                          [attr.aria-label]="'Move ' + languageName(course.languageCode) + ' up'"
                          title="Move up">
                    <mat-icon>arrow_upward</mat-icon>
                  </button>
                }
                @if (courses.several()) {
                  <button mat-icon-button (click)="remove(course)" [disabled]="busy()"
                          [attr.aria-label]="'Stop learning ' + languageName(course.languageCode)"
                          title="Stop learning">
                    <mat-icon>delete</mat-icon>
                  </button>
                }
              </div>
              <app-course-form [course]="course" [languages]="languages()" [busy]="busy()"
                               (save)="saveCourse($event)" />
            </section>
          }

          <section class="course">
            <h3>Learn another language</h3>
            @if (adding()) {
              <app-course-form [languages]="languages()" [taken]="takenLanguages()" [busy]="busy()"
                               (save)="addCourse($event)" />
            } @else {
              <button mat-stroked-button (click)="adding.set(true)">
                <mat-icon>add</mat-icon>
                Add a language
              </button>
            }
          </section>
        </mat-card-content>
      </mat-card>

      <mat-card appearance="outlined">
        <mat-card-content>
          <h2>Scheduling (FSRS), for every language</h2>
          <mat-form-field appearance="outline" class="full" subscriptSizing="dynamic">
            <mat-label>Maximum interval (days)</mat-label>
            <input matInput type="number" min="1" max="36500" [(ngModel)]="maxIntervalDays" />
            <mat-hint>A card is never scheduled further out than this. Anki's default is 36500.</mat-hint>
          </mat-form-field>

          <mat-form-field appearance="outline" class="full" subscriptSizing="dynamic">
            <mat-label>Desired retention (%)</mat-label>
            <input matInput type="number" min="70" max="97" step="1" [(ngModel)]="retentionPercent" />
            <mat-hint>How likely you should be to still remember a card when it comes due.
              Lower = fewer reviews, more forgetting. 85–90 suits most learners.</mat-hint>
          </mat-form-field>

          <mat-form-field appearance="outline" class="full weights" subscriptSizing="dynamic">
            <mat-label>FSRS weights (optional)</mat-label>
            <textarea matInput rows="3" [(ngModel)]="weightsText"
                      placeholder="Leave empty to use the defaults"></textarea>
            <mat-hint>21 numbers fitted to your own reviews. In Anki: Deck options → FSRS →
              Optimize, then copy them here.</mat-hint>
          </mat-form-field>

          <button mat-flat-button (click)="save()" [disabled]="saving()">Save settings</button>
        </mat-card-content>
      </mat-card>
    </div>
  `,
  styles: `
    .page { padding: 16px; max-width: 600px; margin: 0 auto; display: grid; gap: 16px; }
    h1 { font-size: 22px; font-weight: 500; margin-bottom: 0; }
    h2 { font-size: 16px; font-weight: 500; margin: 8px 0 0; }
    h3 { font-size: 15px; font-weight: 500; margin: 0; flex: 1; }
    .hint { color: var(--mat-sys-on-surface-variant); font-size: 13px; margin: 4px 0 0; }
    .course { border-top: 1px solid var(--mat-sys-outline-variant); margin-top: 16px; padding-top: 12px; }
    .course-head { display: flex; align-items: center; gap: 4px; }
    .full { width: 100%; margin-top: 12px; }
    /* Two-line hints need room below the field. */
    .weights { margin-bottom: 16px; }
    button[mat-flat-button] { margin-top: 8px; }
  `,
})
export class SettingsComponent implements OnInit {
  private readonly settingsApi = inject(SettingsApi);
  private readonly coursesApi = inject(CoursesApi);
  private readonly auth = inject(AuthService);
  private readonly confirm = inject(ConfirmService);
  private readonly notify = inject(NotifyService);
  protected readonly courses = inject(CourseService);

  readonly languages = signal<Language[]>([]);
  readonly saving = signal(false);
  /** True while a course change is being saved. */
  readonly busy = signal(false);
  /** The "Learn another language" form is open. */
  readonly adding = signal(false);
  maxIntervalDays = 36500;
  retentionPercent = 90;
  weightsText = '';
  // What the page loaded: a field left as it was is not sent, so saving the page for another
  // reason never changes (and re-schedules) the FSRS settings by rounding or a blank box.
  private loadedRetentionPercent = 90;
  private loadedWeightsText = '';

  ngOnInit(): void {
    const settings = this.auth.settings();
    if (settings) {
      this.maxIntervalDays = settings.maxIntervalDays;
      this.retentionPercent = this.loadedRetentionPercent = Math.round(settings.desiredRetention * 100);
      // `?.` and `??`: null weights (= defaults) show as an empty box.
      this.weightsText = this.loadedWeightsText = settings.fsrsWeights?.join(', ') ?? '';
    }
    firstValueFrom(this.settingsApi.languages())
      .then((languages) => this.languages.set(languages))
      .catch((error) => this.notify.httpError(error));
  }

  languageName(code: string): string {
    return this.languages().find((l) => l.code === code)?.name ?? code;
  }

  takenLanguages(): string[] {
    return this.courses.courses().map((c) => c.languageCode);
  }

  async saveCourse(value: CourseFormValue): Promise<void> {
    await this.changeCourses(
      this.coursesApi.update(value.languageCode, {
        knownLanguages: value.knownLanguages,
        dailyNewLimit: value.dailyNewLimit,
      }),
      `${this.languageName(value.languageCode)} saved.`,
    );
  }

  async addCourse(value: CourseFormValue): Promise<void> {
    const added = await this.changeCourses(
      this.coursesApi.create(value),
      `You now learn ${this.languageName(value.languageCode)}. Switch to it at the top.`,
    );
    if (added) this.adding.set(false);
  }

  /** Moves a course one place up; moved to the top, it becomes the main language. */
  async moveUp(index: number): Promise<void> {
    const codes = this.takenLanguages();
    // Swaps the two items (array destructuring, like a C# tuple swap).
    [codes[index - 1], codes[index]] = [codes[index], codes[index - 1]];
    await this.changeCourses(this.coursesApi.reorder(codes), 'Order saved.');
  }

  async remove(course: CourseDto): Promise<void> {
    const name = this.languageName(course.languageCode);
    const confirmed = await this.confirm.ask({
      title: `Stop learning ${name}?`,
      message:
        `${name} disappears from the app. Its words and progress are kept, and come back if you ` +
        `add ${name} again.`,
      confirmText: 'Stop learning',
    });
    if (!confirmed) return;
    await this.changeCourses(this.coursesApi.remove(course.languageCode), `${name} removed.`);
  }

  async save(): Promise<void> {
    const retention = Number(this.retentionPercent);
    if (!(retention >= 70 && retention <= 97)) {
      this.notify.error('Desired retention must be between 70 and 97 %.');
      return;
    }
    const weights = parseWeights(this.weightsText);
    if (weights === null) {
      const found = countWeights(this.weightsText);
      this.notify.error(`FSRS weights must be 21 numbers (found ${found}). Anki 25 or later shows 21.`);
      return;
    }
    const request: UpdateSettingsRequest = {
      maxIntervalDays: Number(this.maxIntervalDays) || 36500,
    };
    if (retention !== this.loadedRetentionPercent) request.desiredRetention = retention / 100;
    if (this.weightsText.trim() !== this.loadedWeightsText) request.fsrsWeights = weights; // [] = defaults

    this.saving.set(true);
    try {
      const updated = await firstValueFrom(this.settingsApi.update(request));
      this.retentionPercent = this.loadedRetentionPercent = Math.round(updated.desiredRetention * 100);
      this.weightsText = this.loadedWeightsText = updated.fsrsWeights?.join(', ') ?? '';
      this.auth.refreshSettings(updated);
      this.notify.success('Settings saved.');
    } catch (error) {
      this.notify.httpError(error, 'Could not save settings.');
    } finally {
      this.saving.set(false);
    }
  }

  /** Runs one change of the course list and stores the list the server answers with.
   *  Returns whether it worked. */
  private async changeCourses(
    request: Observable<CourseDto[]>, success: string,
  ): Promise<boolean> {
    this.busy.set(true);
    try {
      this.courses.setCourses(await firstValueFrom(request));
      this.notify.success(success);
      return true;
    } catch (error) {
      this.notify.httpError(error, 'Could not save the language.');
      return false;
    } finally {
      this.busy.set(false);
    }
  }
}

/**
 * Parses pasted FSRS weights: numbers separated by commas and/or whitespace, as Anki shows them.
 * Returns [] for an empty box (= use the defaults), the 21 numbers, or null if the text is not
 * exactly 21 numbers. The server checks each value's allowed range.
 */
export function parseWeights(text: string): number[] | null {
  const parts = splitWeights(text);
  if (parts.length === 0) return [];
  const numbers = parts.map(Number);
  return numbers.length === 21 && numbers.every((n) => Number.isFinite(n)) ? numbers : null;
}

/** How many values were pasted — for the error message. */
export function countWeights(text: string): number {
  return splitWeights(text).length;
}

function splitWeights(text: string): string[] {
  return text.split(/[\s,]+/).filter((part) => part.length > 0);
}
