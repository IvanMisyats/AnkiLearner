import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatChipsModule } from '@angular/material/chips';
import { MatIconModule } from '@angular/material/icon';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { SettingsApi, StudyApi, TagsApi } from '../../core/api.services';
import { ExerciseType, Language, StudyCountsDto, TagDto } from '../../core/api.types';
import { AuthService } from '../../core/auth.service';
import { NotifyService } from '../../core/notify.service';

/** Study dashboard (/study): due/new/reviewed-today counters per direction (and In context, when
 *  offered) + start buttons (spec FR-R1). */
@Component({
  selector: 'app-dashboard',
  imports: [RouterLink, MatCardModule, MatButtonModule, MatIconModule, MatChipsModule],
  template: `
    <div class="page">
      <h1>Learn</h1>

      @if (tags().length > 0) {
        <mat-chip-listbox class="tag-filter" aria-label="Limit study to a tag">
          @for (tag of tags(); track tag.id) {
            <mat-chip-option
              [selected]="selectedTag() === tag.name"
              (selectionChange)="selectTag(tag.name, $event.selected)">
              {{ tag.name }}
            </mat-chip-option>
          }
        </mat-chip-listbox>
      }

      <div class="directions">
        @for (direction of directions(); track direction.exercise) {
          <mat-card appearance="outlined">
            <mat-card-header>
              <mat-card-title>{{ directionLabel(direction.exercise) }}</mat-card-title>
              @if (direction.exercise === 'InContext') {
                <mat-card-subtitle>
                  @if (preparing()) { Preparing sentences… } @else { Type the missing word in a sentence }
                </mat-card-subtitle>
              }
            </mat-card-header>
            <mat-card-content>
              <div class="counters">
                <div class="counter">
                  <span class="number due">{{ countFor(direction.exercise)?.due ?? 0 }}</span>
                  <span class="label">due</span>
                </div>
                <div class="counter">
                  <span class="number new">{{ countFor(direction.exercise)?.new ?? 0 }}</span>
                  <span class="label">new</span>
                </div>
                <div class="counter">
                  <span class="number reviewed">{{ countFor(direction.exercise)?.reviewedToday ?? 0 }}</span>
                  <span class="label">reviewed today</span>
                </div>
              </div>
            </mat-card-content>
            <mat-card-actions>
              <a
                mat-flat-button
                [routerLink]="['/study', direction.exercise]"
                [queryParams]="selectedTag() ? { tag: selectedTag() } : {}"
                [disabled]="totalFor(direction.exercise) === 0">
                <mat-icon>play_arrow</mat-icon>
                Start
              </a>
            </mat-card-actions>
          </mat-card>
        }
      </div>
    </div>
  `,
  styles: `
    .page { padding: 16px; max-width: 800px; margin: 0 auto; }
    h1 { font-size: 22px; font-weight: 500; }
    .tag-filter { display: block; margin-bottom: 12px; }
    .directions { display: grid; grid-template-columns: repeat(auto-fit, minmax(260px, 1fr)); gap: 12px; }
    .counters { display: flex; gap: 24px; flex-wrap: wrap; padding: 8px 0; }
    .counter { display: flex; flex-direction: column; align-items: center; }
    .number { font-size: 32px; font-weight: 600; }
    .number.due { color: var(--mat-sys-primary); }
    .number.new { color: var(--mat-sys-tertiary); }
    /* Retrospective stat, so it stays muted next to the two actionable counters. */
    .number.reviewed { color: var(--mat-sys-on-surface-variant); }
    .label { font-size: 13px; color: var(--mat-sys-on-surface-variant); white-space: nowrap; }
    mat-card-actions { padding: 0 16px 16px; }
  `,
})
export class DashboardComponent implements OnInit {
  private readonly studyApi = inject(StudyApi);
  private readonly tagsApi = inject(TagsApi);
  private readonly settingsApi = inject(SettingsApi);
  private readonly auth = inject(AuthService);
  private readonly notify = inject(NotifyService);

  readonly counts = signal<StudyCountsDto[]>([]);
  readonly tags = signal<TagDto[]>([]);
  readonly selectedTag = signal<string | null>(null);
  /** True while the server writes In context sentences for the next cards. */
  readonly preparing = signal(false);
  private readonly languages = signal<Language[]>([]);

  /** The two directions always; In context only when the server offers it (it needs the AI). */
  readonly directions = computed<{ exercise: ExerciseType }[]>(() => {
    const directions: { exercise: ExerciseType }[] = [{ exercise: 'TargetToKnown' }, { exercise: 'KnownToTarget' }];
    if (this.countFor('InContext')) directions.push({ exercise: 'InContext' });
    return directions;
  });

  ngOnInit(): void {
    this.loadCounts().then(() => this.prepareInContext());
    firstValueFrom(this.tagsApi.list()).then((t) => this.tags.set(t)).catch(() => {});
    firstValueFrom(this.settingsApi.languages()).then((l) => this.languages.set(l)).catch(() => {});
  }

  countFor(exercise: ExerciseType): StudyCountsDto | undefined {
    return this.counts().find((c) => c.exercise === exercise);
  }

  totalFor(exercise: ExerciseType): number {
    const count = this.countFor(exercise);
    return (count?.due ?? 0) + (count?.new ?? 0);
  }

  /** e.g. "Danish → English, Ukrainian" using the user's actual languages (FR-R10). */
  directionLabel(exercise: ExerciseType): string {
    const settings = this.auth.settings();
    if (!settings) return exercise;
    const target = this.languageName(settings.learningLanguage);
    const known = settings.knownLanguages.map((c) => this.languageName(c)).join(', ');
    switch (exercise) {
      case 'TargetToKnown':
        return `${target} → ${known}`;
      case 'KnownToTarget':
        return `${known} → ${target}`;
      default:
        return `${target} in context`;
    }
  }

  selectTag(name: string, selected: boolean): void {
    this.selectedTag.set(selected ? name : null);
    this.loadCounts();
  }

  private languageName(code: string): string {
    return this.languages().find((l) => l.code === code)?.name ?? code.toUpperCase();
  }

  private async loadCounts(): Promise<void> {
    try {
      this.counts.set(await firstValueFrom(this.studyApi.counts(this.selectedTag() ?? undefined)));
    } catch (error) {
      this.notify.httpError(error);
    }
  }

  /**
   * Asks the server to write sentences for the next In context cards, then refreshes the
   * counts, since new cards may now be ready. Nothing waits on it: the other cards work meanwhile.
   */
  private async prepareInContext(): Promise<void> {
    if (!this.countFor('InContext')) return;
    this.preparing.set(true);
    try {
      await firstValueFrom(this.studyApi.prepareContext());
      await this.loadCounts();
    } catch {
      // A failed preparation leaves today's counts as they are; it is tried again later.
    } finally {
      this.preparing.set(false);
    }
  }
}
