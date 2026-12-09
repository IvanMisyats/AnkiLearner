import { Component, OnInit, computed, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatListModule } from '@angular/material/list';
import { MatSelectModule } from '@angular/material/select';
import { CourseDto, Language } from '../../core/api.types';

/** What the form hands to its page when the user saves (the page calls the API). */
export interface CourseFormValue {
  languageCode: string;
  knownLanguages: string[];
  dailyNewLimit: number;
}

/**
 * One learning language's settings in Settings: the languages its cards are explained in, and
 * its new words per day. Without a `course` it adds a new one, and also asks which language.
 */
@Component({
  selector: 'app-course-form',
  imports: [
    FormsModule, MatButtonModule, MatFormFieldModule, MatIconModule, MatInputModule, MatListModule,
    MatSelectModule,
  ],
  template: `
    @if (!course()) {
      <mat-form-field appearance="outline" class="full">
        <mat-label>Language to learn</mat-label>
        <!-- [ngModel] + (ngModelChange) is [(ngModel)] split in two, to update a signal. -->
        <mat-select [ngModel]="languageCode()" (ngModelChange)="setLanguage($event)">
          @for (language of learnableLanguages(); track language.code) {
            <mat-option [value]="language.code">{{ language.name }}</mat-option>
          }
        </mat-select>
      </mat-form-field>
    }

    <p class="label">Explained in (the first is the main translation language)</p>
    <mat-list>
      @for (code of knownLanguages(); track code; let i = $index, first = $first) {
        <mat-list-item>
          <span matListItemTitle>{{ languageName(code) }}</span>
          <span matListItemMeta>
            @if (!first) {
              <button mat-icon-button (click)="moveUp(i)" [attr.aria-label]="'Move ' + languageName(code) + ' up'">
                <mat-icon>arrow_upward</mat-icon>
              </button>
            }
            @if (knownLanguages().length > 1) {
              <button mat-icon-button (click)="removeKnown(code)" [attr.aria-label]="'Remove ' + languageName(code)">
                <mat-icon>close</mat-icon>
              </button>
            }
          </span>
        </mat-list-item>
      }
    </mat-list>
    <mat-form-field appearance="outline" class="full">
      <mat-label>Add a language it is explained in</mat-label>
      <!-- #addSelect names the element, so the handler can clear it after adding. -->
      <mat-select #addSelect (selectionChange)="addKnown($event.value); addSelect.value = null">
        @for (language of addableLanguages(); track language.code) {
          <mat-option [value]="language.code">{{ language.name }}</mat-option>
        }
      </mat-select>
    </mat-form-field>

    <mat-form-field appearance="outline" class="full">
      <mat-label>New words per day (0 = unlimited)</mat-label>
      <input matInput type="number" min="0" max="1000" [(ngModel)]="dailyNewLimit" />
    </mat-form-field>

    <button mat-flat-button (click)="submit()" [disabled]="busy() || !canSave()">
      {{ course() ? 'Save' : 'Add language' }}
    </button>
  `,
  styles: `
    :host { display: block; }
    .full { width: 100%; margin-top: 8px; }
    .label { color: var(--mat-sys-on-surface-variant); font-size: 13px; margin: 8px 0 0; }
  `,
})
export class CourseFormComponent implements OnInit {
  // input()/output() are the component's parameters and events (like a Blazor
  // [Parameter] and EventCallback). input.required fails at compile time if not bound.
  readonly course = input<CourseDto | null>(null);
  readonly languages = input.required<Language[]>();
  /** Languages that already have a course: a new one can't be one of them. */
  readonly taken = input<string[]>([]);
  readonly busy = input(false);
  readonly save = output<CourseFormValue>();

  readonly languageCode = signal('');
  readonly knownLanguages = signal<string[]>([]);
  /** Bound with [(ngModel)]; a plain field is enough for a number box. */
  dailyNewLimit = 5;

  readonly learnableLanguages = computed(() =>
    this.languages().filter((l) => !this.taken().includes(l.code)),
  );
  readonly addableLanguages = computed(() =>
    this.languages().filter(
      (l) => l.code !== this.languageCode() && !this.knownLanguages().includes(l.code),
    ),
  );
  readonly canSave = computed(() => this.languageCode() !== '' && this.knownLanguages().length > 0);

  ngOnInit(): void {
    // Inputs are set by now (they aren't yet in the constructor).
    const course = this.course();
    if (course) {
      this.languageCode.set(course.languageCode);
      this.knownLanguages.set([...course.knownLanguages]);
      this.dailyNewLimit = course.dailyNewLimit;
    }
  }

  languageName(code: string): string {
    return this.languages().find((l) => l.code === code)?.name ?? code;
  }

  /** Picking the language to learn drops it from the known list, where it can't be. */
  setLanguage(code: string): void {
    this.languageCode.set(code);
    this.knownLanguages.set(this.knownLanguages().filter((c) => c !== code));
  }

  addKnown(code: string | null): void {
    if (code && !this.knownLanguages().includes(code)) {
      this.knownLanguages.set([...this.knownLanguages(), code]);
    }
  }

  removeKnown(code: string): void {
    this.knownLanguages.set(this.knownLanguages().filter((c) => c !== code));
  }

  moveUp(index: number): void {
    const list = [...this.knownLanguages()];
    // Swaps the two items (array destructuring, like a C# tuple swap).
    [list[index - 1], list[index]] = [list[index], list[index - 1]];
    this.knownLanguages.set(list);
  }

  submit(): void {
    this.save.emit({
      languageCode: this.languageCode(),
      knownLanguages: this.knownLanguages(),
      // Number(...) || 0: an empty or invalid box counts as 0 (unlimited), as before.
      dailyNewLimit: Number(this.dailyNewLimit) || 0,
    });
  }
}
