import { Component, OnInit, inject, signal } from '@angular/core';
import { FormArray, FormBuilder, FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatChipInputEvent, MatChipsModule } from '@angular/material/chips';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { LookupApi, TagsApi, WordsApi } from '../../core/api.services';
import { ImproveRequest, SaveWordRequest, WordLookupResult } from '../../core/api.types';
import { CourseService } from '../../core/course.service';
import { ConfirmService } from '../../core/confirm.service';
import { NotifyService } from '../../core/notify.service';
import { safeReturnUrl } from '../../core/safe-return-url';
import { escapeHtml, htmlToText, meaningsToHtml } from '../../core/word-html';
import { toSaveWordRequest } from '../translate/save-request';
import { TranslateCardComponent } from '../translate/translate-card.component';
import { CardEntry } from '../translate/translate-state.service';

/**
 * Add/edit form for a dictionary word. One translation block per known language.
 * "Look up" (add) pre-fills every field via the AI provider; "Improve" (edit) rewrites an
 * existing, often thin or messy word, showing each field's saved value as a "Was:" hint and
 * offering any other word the old card mixed in as a separate word. Everything stays editable
 * and nothing is saved until the user presses Save (spec FR-W3, FR-W4, FR-W8).
 *
 * Query parameters (edit form): `queue=incomplete` walks the words that need improving (Improve
 * runs on its own; Save & next, Skip, Done), `improve=1` runs Improve once the word has loaded,
 * and `returnUrl` is where Save and Cancel go (e.g. back to the study session).
 */
@Component({
  selector: 'app-word-form',
  imports: [
    ReactiveFormsModule, RouterLink, MatCardModule, MatFormFieldModule, MatInputModule,
    MatButtonModule, MatIconModule, MatChipsModule, MatProgressSpinnerModule, TranslateCardComponent,
  ],
  template: `
    <div class="page">
      <h1>{{ wordId ? 'Edit word' : 'Add word' }}</h1>

      <form [formGroup]="form" (ngSubmit)="save()">
        <div class="term-row">
          <mat-form-field appearance="outline" class="grow">
            <mat-label>Word or phrase ({{ learningLanguage().toUpperCase() }}, HTML allowed)</mat-label>
            <textarea matInput formControlName="term" rows="2" (blur)="checkDuplicate()"></textarea>
          </mat-form-field>
          @if (lookupAvailable() && wordId) {
            <button
              mat-flat-button type="button" class="lookup-button"
              [disabled]="!form.controls.term.value.trim() || improving()"
              (click)="improve()">
              @if (improving()) {
                <mat-spinner diameter="20" />
              } @else {
                <mat-icon>auto_awesome</mat-icon>
              }
              Improve
            </button>
          } @else if (lookupAvailable()) {
            <button
              mat-flat-button type="button" class="lookup-button"
              [disabled]="!form.controls.term.value.trim() || lookingUp()"
              (click)="lookup()">
              @if (lookingUp()) {
                <mat-spinner diameter="20" />
              } @else {
                <mat-icon>auto_awesome</mat-icon>
              }
              Look up
            </button>
          }
        </div>
        <!-- "@if (x; as old)" names the value, like C#'s "if (x is { } old)". -->
        @if (was('term'); as old) {
          <div class="was">Was: {{ old }}</div>
        }

        @if (duplicateId()) {
          <div class="duplicate-warning">
            <mat-icon>warning</mat-icon>
            <span>
              This word already exists.
              <a [routerLink]="['/words', duplicateId(), 'edit']">Open the existing entry</a>
              — or save anyway.
            </span>
          </div>
        }

        @if (otherCards().length > 0) {
          <section class="other-cards">
            <h2>Other words in this card</h2>
            <p class="other-hint">
              The old card mixed in words with a different form. Add them as separate words, or use
              one instead of the word above.
            </p>
            @for (entry of otherCards(); track entry) {
              <app-translate-card
                [card]="entry.card"
                [status]="entry.status()"
                [wordId]="entry.wordId()"
                [relearning]="entry.relearning()"
                [knownLanguages]="knownLanguages()"
                (add)="addOther(entry)"
                (studyAgain)="studyAgainOther(entry)">
                @if (entry.status() === 'new' || entry.status() === 'existing') {
                  <button mat-button type="button" (click)="useCard(entry)">Use for this word</button>
                }
              </app-translate-card>
            }
          </section>
        }

        <div class="two-columns">
          <div>
            <mat-form-field appearance="outline" class="full">
              <mat-label>Transcription (IPA)</mat-label>
              <input matInput formControlName="transcription" placeholder="[ˈhunˀ]" />
            </mat-form-field>
            @if (was('transcription'); as old) {
              <div class="was">Was: {{ old }}</div>
            }
          </div>
          <div>
            <mat-form-field appearance="outline" class="full">
              <mat-label>Part of speech</mat-label>
              <input matInput formControlName="partOfSpeech" placeholder="noun" />
            </mat-form-field>
            @if (was('partOfSpeech'); as old) {
              <div class="was">Was: {{ old }}</div>
            }
          </div>
          <div>
            <mat-form-field appearance="outline" class="full">
              <mat-label>Gender / article</mat-label>
              <input matInput formControlName="gender" placeholder="en / et" />
            </mat-form-field>
            @if (was('gender'); as old) {
              <div class="was">Was: {{ old }}</div>
            }
          </div>
        </div>

        <div formArrayName="translations">
          @for (group of translations.controls; track group; let i = $index) {
            <mat-card appearance="outlined" class="translation-card" [formGroupName]="i">
              <mat-card-content>
                <div class="translation-lang">{{ languageLabel(group.controls.languageCode.value) }}</div>
                <mat-form-field appearance="outline" class="full">
                  <mat-label>Translation (HTML allowed)</mat-label>
                  <textarea matInput formControlName="text" rows="2"></textarea>
                </mat-form-field>
                @if (wasTranslation(i, 'text'); as old) {
                  <div class="was">Was: {{ old }}</div>
                }
                <mat-form-field appearance="outline" class="full">
                  <mat-label>Example translation</mat-label>
                  <textarea matInput formControlName="exampleTranslation" rows="1"></textarea>
                </mat-form-field>
                @if (wasTranslation(i, 'exampleTranslation'); as old) {
                  <div class="was">Was: {{ old }}</div>
                }
              </mat-card-content>
            </mat-card>
          }
        </div>

        <mat-form-field appearance="outline" class="full">
          <mat-label>Example sentence ({{ learningLanguage().toUpperCase() }})</mat-label>
          <textarea matInput formControlName="example" rows="2"></textarea>
        </mat-form-field>
        @if (was('example'); as old) {
          <div class="was">Was: {{ old }}</div>
        }

        <mat-form-field appearance="outline" class="full">
          <mat-label>Notes</mat-label>
          <textarea matInput formControlName="notes" rows="2"></textarea>
        </mat-form-field>
        @if (was('notes'); as old) {
          <div class="was">Was: {{ old }}</div>
        }

        <mat-form-field appearance="outline" class="full">
          <mat-label>Tags</mat-label>
          <mat-chip-grid #chipGrid aria-label="Tags">
            @for (tag of tagNames(); track tag) {
              <mat-chip-row (removed)="removeTag(tag)">
                {{ tag }}
                <button matChipRemove aria-label="Remove tag"><mat-icon>cancel</mat-icon></button>
              </mat-chip-row>
            }
          </mat-chip-grid>
          <input
            [matChipInputFor]="chipGrid"
            (matChipInputTokenEnd)="addTag($event)"
            placeholder="Add tag…"
            [attr.list]="'known-tags'" />
          <datalist id="known-tags">
            @for (tag of allTags(); track tag) {
              <option [value]="tag"></option>
            }
          </datalist>
        </mat-form-field>

        <div class="buttons">
          <button mat-flat-button type="submit" [disabled]="form.invalid || saving() || improving()">
            @if (saving()) {
              <mat-spinner diameter="20" />
            } @else {
              {{ queueMode ? 'Save & next' : 'Save' }}
            }
          </button>
          @if (queueMode) {
            <button mat-button type="button" [disabled]="saving()" (click)="skip()">Skip</button>
          }
          <button mat-button type="button" (click)="leave()">{{ queueMode ? 'Done' : 'Cancel' }}</button>
          @if (wordId) {
            <span class="progress-buttons">
              <!-- type="button" matters: inside a <form> a bare <button> submits it. -->
              <button
                mat-button type="button"
                [disabled]="relearning()" (click)="studyAgain()">
                <mat-icon>replay</mat-icon>
                Study again
              </button>
              <button
                mat-button type="button" class="reset-button"
                [disabled]="resetting()" (click)="resetProgress()">
                <mat-icon>restart_alt</mat-icon>
                Reset progress
              </button>
            </span>
          }
        </div>
      </form>
    </div>
  `,
  styles: `
    .page { padding: 16px; max-width: 700px; margin: 0 auto; }
    h1 { font-size: 22px; font-weight: 500; }
    form { display: flex; flex-direction: column; }
    .term-row { display: flex; gap: 12px; align-items: flex-start; }
    .grow { flex: 1; }
    .lookup-button { margin-top: 8px; height: 44px; }
    .duplicate-warning {
      display: flex; gap: 8px; align-items: center;
      padding: 8px 12px; margin-bottom: 12px; border-radius: 8px;
      background: var(--mat-sys-tertiary-container);
      color: var(--mat-sys-on-tertiary-container);
    }
    .two-columns { display: grid; grid-template-columns: repeat(auto-fit, minmax(160px, 1fr)); gap: 0 12px; }
    .translation-card { margin-bottom: 12px; }
    .translation-lang { font-weight: 500; margin-bottom: 8px; }
    .full { width: 100%; }
    .buttons { display: flex; flex-wrap: wrap; gap: 12px; margin-top: 8px; align-items: center; }
    /* Rare progress actions sit apart from Save/Cancel (on a phone they wrap to their own line). */
    .progress-buttons { margin-left: auto; display: flex; flex-wrap: wrap; gap: 4px; }
    .reset-button { color: var(--mat-sys-error); }
    /* Tucked into the space Material keeps under each field for hints. */
    .was {
      margin: -16px 0 12px 16px; font-size: 12px; line-height: 1.4;
      color: var(--mat-sys-on-surface-variant); overflow-wrap: anywhere;
    }
    .other-cards { display: flex; flex-direction: column; gap: 8px; margin-bottom: 16px; }
    .other-cards h2 { font-size: 16px; font-weight: 500; margin: 0; }
    .other-hint { margin: 0; color: var(--mat-sys-on-surface-variant); font-size: 14px; }
  `,
})
export class WordFormComponent implements OnInit {
  private readonly wordsApi = inject(WordsApi);
  private readonly tagsApi = inject(TagsApi);
  private readonly lookupApi = inject(LookupApi);
  private readonly courses = inject(CourseService);
  private readonly notify = inject(NotifyService);
  private readonly confirm = inject(ConfirmService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly formBuilder = inject(FormBuilder);

  readonly lookupAvailable = signal(false);
  readonly lookingUp = signal(false);
  readonly improving = signal(false);
  /** Improve's cards other than the one in the form: words the old card mixed in. */
  readonly otherCards = signal<CardEntry[]>([]);
  readonly saving = signal(false);
  readonly resetting = signal(false);
  readonly relearning = signal(false);
  readonly duplicateId = signal<string | null>(null);
  readonly tagNames = signal<string[]>([]);
  readonly allTags = signal<string[]>([]);

  wordId: string | null = null;
  /** Walking the words that need improving (?queue=incomplete). */
  queueMode = false;
  /** Where Save and Cancel go: a checked in-app path, or null for the word list. */
  private returnUrl: string | null = null;
  /** Resolves to whether AI lookup is available (the status call made on start). */
  private lookupReady: Promise<boolean> = Promise.resolve(false);
  /**
   * The word's course: this tab's course for a new word. An edited word keeps its own course,
   * which can be another one (a link from elsewhere): loadWord switches the form to it. The
   * known languages decide the translation fields, so they must be the word's course's.
   */
  readonly learningLanguage = signal(this.courses.activeCode() ?? '');
  readonly knownLanguages = signal<string[]>(this.courses.active()?.knownLanguages ?? []);

  /**
   * The word as loaded, in form shape, with every field as visible text: the source of the
   * "Was:" hints (after Improve, or any manual edit). Null when adding.
   */
  private saved: WordFormValue | null = null;
  /** The form as it was sent to Improve: a field the AI leaves empty falls back to it. */
  private improveBase: WordFormValue | null = null;
  /** The Improve card now in the form; "Use for this word" puts it back in the list. */
  private appliedCard: CardEntry | null = null;
  /**
   * Bumped by every Improve and every route change. An answer that arrives when the number has
   * moved on belongs to a word that is no longer open, so it is dropped.
   */
  private improveRun = 0;

  readonly form = this.formBuilder.nonNullable.group({
    term: ['', Validators.required],
    transcription: [''],
    partOfSpeech: [''],
    gender: [''],
    example: [''],
    notes: [''],
    // One group per known language, in the user's configured order.
    translations: this.formBuilder.array(
      this.knownLanguages().map((code) => this.translationGroup(code)),
    ),
  });

  get translations(): FormArray<TranslationGroup> {
    return this.form.controls.translations;
  }

  ngOnInit(): void {
    this.lookupReady = firstValueFrom(this.lookupApi.status())
      .then((status) => {
        this.lookupAvailable.set(status.available);
        return status.available;
      })
      .catch(() => false);
    firstValueFrom(this.tagsApi.list())
      .then((tags) => this.allTags.set(tags.map((t) => t.name)))
      .catch(() => {});

    // Subscribe (not snapshot): Angular reuses this component when only the :id
    // route parameter changes (e.g. following the duplicate-warning link while editing).
    this.route.paramMap.subscribe((params) => {
      this.wordId = params.get('id');
      // The router updates the snapshot before paramMap emits, so its query is current here.
      const query = this.route.snapshot.queryParamMap;
      this.queueMode = !!this.wordId && query.get('queue') === 'incomplete';
      this.returnUrl = safeReturnUrl(query.get('returnUrl'));
      const autoImprove = this.queueMode || query.get('improve') === '1';
      this.form.enable(); // a running Improve locks the form; the next word starts unlocked
      this.form.reset();
      this.tagNames.set([]);
      this.duplicateId.set(null);
      this.improveRun++;
      this.improving.set(false);
      this.otherCards.set([]);
      this.saved = null;
      this.improveBase = null;
      this.appliedCard = null;
      if (this.wordId) this.loadWord(this.wordId, autoImprove);
    });
  }

  /** Switches the form to another course's word: its language, and one translation field per
   *  known language of that course. */
  private useCourse(code: string): void {
    this.learningLanguage.set(code);
    this.knownLanguages.set(this.courses.knownLanguagesOf(code));
    this.translations.clear();
    for (const known of this.knownLanguages()) this.translations.push(this.translationGroup(known));
    // Tag suggestions too: the server lists the tags of one course.
    firstValueFrom(this.tagsApi.list(code))
      .then((tags) => this.allTags.set(tags.map((t) => t.name)))
      .catch(() => {});
  }

  private async loadWord(id: string, autoImprove = false): Promise<void> {
    try {
      const word = await firstValueFrom(this.wordsApi.get(id));
      if (this.wordId !== id) return; // another word was opened meanwhile
      // A course added on another device isn't in this tab's list yet: without it the form would
      // have no translation fields, and saving would drop the word's translations.
      if (!this.courses.find(word.languageCode)) await this.courses.reload();
      if (this.wordId !== id) return;
      if (word.languageCode !== this.learningLanguage()) this.useCourse(word.languageCode);
      this.form.patchValue({
        term: word.term,
        transcription: word.transcription ?? '',
        partOfSpeech: word.partOfSpeech ?? '',
        gender: word.gender ?? '',
        example: word.example ?? '',
        notes: word.notes ?? '',
      });
      for (const group of this.translations.controls) {
        const existing = word.translations.find(
          (t) => t.languageCode === group.controls.languageCode.value,
        );
        if (existing) {
          group.patchValue({
            text: existing.text,
            exampleTranslation: existing.exampleTranslation ?? '',
          });
        }
      }
      this.tagNames.set(word.tags);
      this.saved = asText(this.form.getRawValue());
    } catch (error) {
      if (this.wordId !== id) return; // that word is no longer open
      this.notify.httpError(error, 'Could not load the word.');
      this.router.navigateByUrl(this.exitUrl());
      return;
    }
    // Queue mode and ?improve=1 start Improve right away, once the AI status is known.
    if (autoImprove && (await this.lookupReady) && this.wordId === id) {
      this.improve();
      // Drop ?improve=1 so Back or a reload doesn't repeat the paid call (Translate drops ?q=
      // for the same reason). Only the query changes, so the form is not reset.
      if (!this.queueMode) {
        this.router.navigate([], {
          relativeTo: this.route,
          queryParams: { improve: null }, // null removes the parameter
          queryParamsHandling: 'merge', // keep returnUrl
          replaceUrl: true,
        });
      }
    }
  }

  async lookup(): Promise<void> {
    this.lookingUp.set(true);
    try {
      const result = await firstValueFrom(
        this.lookupApi.lookup(this.form.controls.term.value, this.learningLanguage()));
      this.applyLookup(result);
    } catch (error) {
      this.notify.httpError(error, 'Lookup failed — you can fill the form manually.');
    } finally {
      this.lookingUp.set(false);
    }
  }

  async checkDuplicate(): Promise<void> {
    const term = this.form.controls.term.value.trim();
    if (!term) {
      this.duplicateId.set(null);
      return;
    }
    try {
      const result = await firstValueFrom(
        this.wordsApi.checkDuplicate(term, this.wordId ?? undefined),
      );
      this.duplicateId.set(result.exists ? result.wordId : null);
    } catch {
      this.duplicateId.set(null);
    }
  }

  addTag(event: MatChipInputEvent): void {
    const value = event.value.trim();
    if (value && !this.tagNames().includes(value)) {
      this.tagNames.set([...this.tagNames(), value]);
    }
    event.chipInput.clear();
  }

  removeTag(tag: string): void {
    this.tagNames.set(this.tagNames().filter((t) => t !== tag));
  }

  languageLabel(code: string): string {
    return `Translation — ${code.toUpperCase()}`;
  }

  /**
   * "Study again" (spec FR-D8): the word becomes due now in both directions. Not destructive,
   * so no confirmation. Preferred over Reset for a forgotten word — new cards are served
   * newest-first, so a reset old word would wait behind the whole new-card backlog.
   */
  async studyAgain(): Promise<void> {
    const id = this.wordId; // captured for the same reason as in resetProgress()
    if (!id || this.relearning()) return;
    this.relearning.set(true);
    try {
      await firstValueFrom(this.wordsApi.relearn(id));
      this.notify.success('It will come up in your next study session.');
    } catch (error) {
      this.notify.httpError(error);
    } finally {
      this.relearning.set(false);
    }
  }

  /** Forgets the word's SRS progress in both directions, after a confirmation (spec FR-D8). */
  async resetProgress(): Promise<void> {
    // Capture the id up front: the route subscription can swap wordId while the
    // dialog is open (following the duplicate-warning link), and the DELETE must
    // still target the word the user was looking at.
    const id = this.wordId;
    if (!id) return;
    const confirmed = await this.confirm.ask({
      title: 'Reset progress?',
      message:
        'This word will be scheduled as new again in both study directions. ' +
        'Its translations, tags and notes are kept.',
      confirmText: 'Reset',
      destructive: true,
    });
    if (!confirmed) return;

    this.resetting.set(true);
    try {
      await firstValueFrom(this.wordsApi.resetProgress(id));
      this.notify.success('Progress reset.');
    } catch (error) {
      this.notify.httpError(error);
    } finally {
      this.resetting.set(false);
    }
  }

  async save(): Promise<void> {
    if (this.form.invalid) return;
    this.saving.set(true);
    try {
      const request: SaveWordRequest = {
        ...this.wordFields(this.form.getRawValue()), // "..." copies every property (spread)
        tags: this.tagNames(),
      };
      const id = this.wordId;
      await firstValueFrom(
        id ? this.wordsApi.update(id, request) : this.wordsApi.create(request, this.learningLanguage()));
      this.notify.success(id ? 'Word updated.' : 'Word added.');
      if (this.queueMode && id) await this.goToNext(id);
      else this.leave();
    } catch (error) {
      this.notify.httpError(error, 'Could not save the word.');
    } finally {
      this.saving.set(false);
    }
  }

  /** Queue mode: leaves this word unsaved and opens the next one that needs improving. */
  async skip(): Promise<void> {
    if (this.wordId) await this.goToNext(this.wordId);
  }

  /** Cancel / Done: back to where the form was opened from. */
  leave(): void {
    this.router.navigateByUrl(this.exitUrl());
  }

  /** Opens the next word that needs improving after `after`, or ends the queue when none is left. */
  private async goToNext(after: string): Promise<void> {
    try {
      const next = await firstValueFrom(this.wordsApi.nextIncomplete(after));
      if (next.wordId) {
        this.router.navigate(['/words', next.wordId, 'edit'], { queryParams: { queue: 'incomplete' } });
      } else {
        this.notify.success('No more words need improving.');
        this.leave();
      }
    } catch (error) {
      this.notify.httpError(error, 'Could not find the next word.');
    }
  }

  /** Queue mode returns to the filtered list; otherwise the returnUrl, or the word list. */
  private exitUrl(): string {
    if (this.queueMode) return '/words?incomplete=true';
    return this.returnUrl ?? '/words';
  }

  /**
   * "Improve" (spec FR-W8): sends the form as it is now, unsaved edits included, and puts the
   * word's own entry into the form. Nothing is saved until the user presses Save.
   */
  async improve(): Promise<void> {
    const id = this.wordId;
    if (!id || this.improving()) return;
    const run = ++this.improveRun;
    const base = this.form.getRawValue();
    this.improving.set(true);
    // Locked while the AI works, so nothing typed meanwhile is overwritten by its answer.
    this.form.disable();
    try {
      const request: ImproveRequest = { ...this.wordFields(base), excludeWordId: id };
      const result = await firstValueFrom(this.lookupApi.improve(request));
      if (run !== this.improveRun) return; // the user moved to another word meanwhile
      const [first, ...others] = result.cards.map((card) => new CardEntry(card));
      if (!first) {
        this.notify.error('Improve found nothing. The word is unchanged.');
        return;
      }
      this.improveBase = base;
      this.applyCard(first);
      this.otherCards.set(others);
    } catch (error) {
      if (run === this.improveRun) this.notify.httpError(error, 'Improve failed. The word is unchanged.');
    } finally {
      if (run === this.improveRun) {
        this.form.enable();
        this.improving.set(false);
      }
    }
  }

  /** "Use for this word": swaps another Improve card into the form; the current one moves to the list. */
  useCard(entry: CardEntry): void {
    const previous = this.appliedCard;
    this.applyCard(entry);
    const rest = this.otherCards().filter((e) => e !== entry);
    this.otherCards.set(previous ? [previous, ...rest] : rest);
  }

  /** Adds another Improve card as a word of its own, with this word's tags. */
  async addOther(entry: CardEntry): Promise<void> {
    const previous = entry.status();
    if (previous === 'adding' || previous === 'added') return;
    entry.status.set('adding');
    try {
      const request = toSaveWordRequest(entry.card, this.knownLanguages(), this.tagNames());
      // A word Improve split off belongs to the edited word's course, whatever this tab's is.
      const word = await firstValueFrom(this.wordsApi.create(request, this.learningLanguage()));
      entry.wordId.set(word.id);
      entry.status.set('added');
    } catch (error) {
      entry.status.set(previous);
      this.notify.httpError(error, 'Could not add the word.');
    }
  }

  /** "Study again" on another card that is already in the dictionary (spec FR-D8). */
  async studyAgainOther(entry: CardEntry): Promise<void> {
    const id = entry.wordId();
    if (!id || entry.relearning()) return;
    entry.relearning.set(true);
    try {
      await firstValueFrom(this.wordsApi.relearn(id));
      this.notify.success('It will come up in your next study session.');
    } catch (error) {
      this.notify.httpError(error);
    } finally {
      entry.relearning.set(false);
    }
  }

  /**
   * The saved value of a field when the form no longer shows it, as visible text, for the "Was:"
   * hint (after Improve or a manual edit). Null when the field is unchanged, the saved value was
   * empty, or the word is new.
   */
  was(field: 'term' | 'transcription' | 'partOfSpeech' | 'gender' | 'example' | 'notes'): string | null {
    const current = this.form.controls[field].value;
    const isPlainText = field === 'transcription' || field === 'partOfSpeech' || field === 'gender';
    return changedFrom(this.saved?.[field], isPlainText ? current : visibleText(current));
  }

  /** As was(), for one translation block (same order as the form: the known languages). */
  wasTranslation(index: number, field: 'text' | 'exampleTranslation'): string | null {
    return changedFrom(
      this.saved?.translations[index]?.[field],
      visibleText(this.translations.at(index).controls[field].value),
    );
  }

  /**
   * Puts an Improve card into the form. The card is plain AI text, so HTML fields are escaped.
   * A field the AI left empty keeps what the form had before Improve; the example translations
   * follow the example. The user's own notes are never replaced: the AI's tip only fills empty notes.
   */
  private applyCard(entry: CardEntry): void {
    const base = this.improveBase;
    if (!base) return;
    const card = entry.card;
    this.appliedCard = entry;
    const hasExample = card.example.trim() !== '';
    this.form.patchValue({
      term: orElse(escapeHtml(card.term.trim()), base.term),
      transcription: orElse(card.transcription.trim(), base.transcription),
      partOfSpeech: orElse(card.partOfSpeech.trim(), base.partOfSpeech),
      gender: orElse(card.gender.trim(), base.gender),
      example: hasExample ? escapeHtml(card.example.trim()) : base.example,
      notes: base.notes.trim() !== '' ? base.notes : escapeHtml(card.note.trim()),
      translations: base.translations.map((t) => ({
        languageCode: t.languageCode,
        text: orElse(meaningsToHtml(card.meanings[t.languageCode] ?? []), t.text),
        exampleTranslation: hasExample
          ? escapeHtml((card.exampleTranslations[t.languageCode] ?? '').trim())
          : t.exampleTranslation,
      })),
    });
    this.checkDuplicate();
  }

  /** The word's fields as the API takes them (Save and Improve). Empty translations are left out. */
  private wordFields(value: WordFormValue) {
    return {
      term: value.term,
      transcription: value.transcription || null,
      partOfSpeech: value.partOfSpeech || null,
      gender: value.gender || null,
      example: value.example || null,
      notes: value.notes || null,
      translations: value.translations
        .filter((t) => t.text.trim().length > 0)
        .map((t) => ({
          languageCode: t.languageCode,
          text: t.text,
          exampleTranslation: t.exampleTranslation || null,
        })),
    };
  }

  /**
   * Fills the form from the AI result. The AI returns plain text, so everything going into
   * an HTML field is escaped; multiple meanings become a numbered HTML list. Transcription,
   * part of speech and gender are plain-text fields and go in as they are.
   */
  private applyLookup(result: WordLookupResult): void {
    this.form.patchValue({
      term: result.term ? escapeHtml(result.term) : this.form.controls.term.value,
      transcription: result.transcription,
      partOfSpeech: result.partOfSpeech,
      gender: result.gender,
      example: escapeHtml(result.example ?? ''),
    });
    for (const group of this.translations.controls) {
      const code = group.controls.languageCode.value;
      group.patchValue({
        text: meaningsToHtml(result.meanings[code] ?? []),
        exampleTranslation: escapeHtml(result.exampleTranslations[code] ?? ''),
      });
    }
    this.checkDuplicate();
  }

  private translationGroup(languageCode: string): TranslationGroup {
    return this.formBuilder.nonNullable.group({
      languageCode: [languageCode],
      text: [''],
      exampleTranslation: [''],
    });
  }
}

/** The form's value (getRawValue()), also kept as the saved snapshot and the Improve base. */
interface WordFormValue {
  term: string;
  transcription: string;
  partOfSpeech: string;
  gender: string;
  example: string;
  notes: string;
  translations: { languageCode: string; text: string; exampleTranslation: string }[];
}

/** `value` unless it is empty, then `fallback`. */
function orElse(value: string, fallback: string): string {
  return value !== '' ? value : fallback;
}

/**
 * The saved value when the field now shows something else, or null. Both are compared as
 * visible text, so a change of markup alone shows no hint.
 */
function changedFrom(saved: string | undefined, current: string): string | null {
  return !saved || saved === current ? null : saved;
}

/**
 * The saved word for the "Was:" hints: the HTML fields as visible text, the plain-text fields
 * (transcription, part of speech, gender) as they are.
 */
function asText(value: WordFormValue): WordFormValue {
  return {
    ...value, // "..." copies every property; the HTML fields are replaced below
    term: visibleText(value.term),
    example: visibleText(value.example),
    notes: visibleText(value.notes),
    translations: value.translations.map((t) => ({
      languageCode: t.languageCode,
      text: visibleText(t.text),
      exampleTranslation: visibleText(t.exampleTranslation),
    })),
  };
}

/** Recent htmlToText results: the hints run on every change detection, i.e. every keystroke. */
const visibleTextCache = new Map<string, string>();

/** htmlToText, skipping the HTML parser for text without markup and caching the rest. */
function visibleText(html: string): string {
  if (!/[<&]/.test(html)) return html.replace(/\s+/g, ' ').trim();
  let text = visibleTextCache.get(html);
  if (text === undefined) {
    if (visibleTextCache.size > 200) visibleTextCache.clear();
    text = htmlToText(html);
    visibleTextCache.set(html, text);
  }
  return text;
}

/** Typed form group for one known-language translation block. */
type TranslationGroup = FormGroup<{
  languageCode: FormControl<string>;
  text: FormControl<string>;
  exampleTranslation: FormControl<string>;
}>;
