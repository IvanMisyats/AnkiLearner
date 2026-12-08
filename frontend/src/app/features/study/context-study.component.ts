import { HttpErrorResponse } from '@angular/common/http';
import { Component, ElementRef, OnInit, computed, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { StudyApi } from '../../core/api.services';
import { ReviewGrade, StudyCardDto } from '../../core/api.types';
import { NotifyService } from '../../core/notify.service';
import { SpeakButtonComponent } from '../../core/speak-button.component';
import { SpeechService } from '../../core/speech.service';
import { escapeHtml, htmlToText } from '../../core/word-html';
import { AnswerCheck, checkAnswer } from './answer-check';

/** localStorage key for "play the sentence after each answer" (per device). */
const AUTOPLAY_KEY = 'ankilearner.inContext.autoplay';

/**
 * The In context exercise (spec §3.9), Duolingo style: a sentence with a gap plus its
 * translation; the user types the missing word in the right form, and the app grades it
 * (Good or Again; "Count as correct" overrides a miss). After the check the sentence is played
 * aloud, a nudge to say it too.
 *
 * Phone-first detail: there is one input, kept on screen and focused from card to card, so the
 * keyboard stays open. Enter checks the answer, and Enter again goes on.
 */
@Component({
  selector: 'app-context-study',
  imports: [
    FormsModule, RouterLink, MatCardModule, MatButtonModule, MatIconModule, MatFormFieldModule,
    MatInputModule, MatProgressSpinnerModule, SpeakButtonComponent,
  ],
  template: `
    <div class="page">
      @if (loading()) {
        <div class="center"><mat-spinner diameter="36" /></div>
      } @else if (!card()) {
        <mat-card appearance="outlined" class="done">
          <mat-card-content>
            <mat-icon class="done-icon">celebration</mat-icon>
            <h2>All done for now!</h2>
            <p>No In context cards are waiting. Words join once you know them well in the
               meaning → word direction; their sentences are written in the background.</p>
            <a mat-flat-button routerLink="/study">Back to Learn</a>
          </mat-card-content>
        </mat-card>
      } @else {
        <div class="remaining">{{ remaining() }} left @if (card()!.isNew) { <span class="new-badge">new</span> }</div>

        <mat-card appearance="outlined" class="card">
          <mat-card-content>
            <!-- Interpolation ({{ }}) shows text as text: the sentence is plain text, never HTML. -->
            <p class="sentence" [attr.lang]="card()!.word.languageCode">
              {{ context()!.before }}<span
                class="gap"
                [class.checked]="check()"
                [class.right]="check() && passed()"
                [class.missed]="check() && !passed()">{{ check() ? context()!.answer : '______' }}</span>{{ context()!.after }}
            </p>
            <p class="translation">{{ context()!.translation }}</p>

            @if (hintShown() && !check()) {
              <p class="hint">Hint: {{ citation() }}</p>
            }

            @if (check(); as result) {
              <div class="verdict" [class.good]="passed()">{{ verdict() }}</div>
              @if (result.result !== 'correct' && answered()) {
                <div class="typed">You typed: <s>{{ answered() }}</s></div>
              }
              <div class="extra">{{ citation() }} · {{ context()!.form }}</div>
              @if (speech.canSpeak(card()!.word.languageCode)) {
                <div class="listen">
                  <app-speak-button [text]="sentenceHtml()" [language]="card()!.word.languageCode" />
                  <span>Say it aloud</span>
                  <button mat-button type="button" class="autoplay" (click)="toggleAutoplay()">
                    Auto-play {{ autoplay() ? 'on' : 'off' }}
                  </button>
                </div>
              }
            }
          </mat-card-content>
        </mat-card>

        <!-- ngSubmit fires on Enter in the input and on the submit button: check, then go on. -->
        <form class="answer" (ngSubmit)="onEnter()">
          <mat-form-field appearance="outline" class="full">
            <mat-label>Missing word</mat-label>
            <input
              #answerInput
              matInput
              name="answer"
              [(ngModel)]="typed"
              autocomplete="off"
              autocapitalize="off"
              autocorrect="off"
              spellcheck="false"
              enterkeyhint="go"
              [attr.lang]="card()!.word.languageCode" />
          </mat-form-field>

          @if (!check()) {
            <div class="buttons">
              <button mat-flat-button type="submit">Check <span class="key-hint">Enter</span></button>
              <button mat-button type="button" (click)="showHint()" [disabled]="hintShown()">Hint</button>
              <button mat-button type="button" (click)="giveUp()">I don't know</button>
            </div>
          } @else {
            <button mat-flat-button type="submit" class="next" [class.again]="!passed()">
              Next · {{ nextInterval() }} <span class="key-hint">Enter</span>
            </button>
            <div class="buttons">
              @if (canCountAsCorrect()) {
                <button mat-button type="button" (click)="countAsCorrect()">Count as correct</button>
              }
              <button mat-button type="button" (click)="badSentence()">Bad sentence</button>
            </div>
          }
        </form>
      }
    </div>
  `,
  styles: `
    .page { padding: 16px; max-width: 640px; margin: 0 auto; }
    .center { display: flex; justify-content: center; padding: 48px; }
    .done { text-align: center; padding: 24px; }
    .done-icon { font-size: 48px; width: 48px; height: 48px; color: var(--mat-sys-primary); }

    .remaining { color: var(--mat-sys-on-surface-variant); font-size: 14px; margin-bottom: 8px; }
    .new-badge {
      background: var(--mat-sys-tertiary-container); color: var(--mat-sys-on-tertiary-container);
      border-radius: 10px; padding: 1px 8px; font-size: 12px;
    }

    .sentence { font-size: 22px; line-height: 1.5; margin: 8px 0; }
    .gap { color: var(--mat-sys-on-surface-variant); letter-spacing: 1px; }
    .gap.checked { letter-spacing: normal; font-weight: 600; border-radius: 4px; padding: 0 4px; }
    .gap.right { background: #d7f0d2; color: #1b5e20; }
    .gap.missed { background: #fde0dc; color: #8c1d18; }
    .translation { color: var(--mat-sys-on-surface-variant); font-style: italic; margin: 4px 0 8px; }
    .hint { color: var(--mat-sys-tertiary); margin: 4px 0; }

    .verdict { font-weight: 600; margin-top: 12px; color: #b3261e; }
    .verdict.good { color: #2e6b27; }
    .typed, .extra { color: var(--mat-sys-on-surface-variant); margin-top: 4px; }
    .listen { display: flex; align-items: center; flex-wrap: wrap; gap: 4px; margin-top: 8px; }
    .listen span { color: var(--mat-sys-on-surface-variant); font-size: 14px; }
    .autoplay { margin-left: auto; }

    .answer { margin-top: 16px; }
    .full { width: 100%; }
    .buttons { display: flex; flex-wrap: wrap; gap: 8px; }
    .next { width: 100%; height: 56px; font-size: 16px; margin-bottom: 8px; background: #2e6b27; color: white; }
    .next.again { background: #b3261e; }

    .key-hint {
      opacity: 0.6; font-size: 11px; border: 1px solid currentColor;
      border-radius: 3px; padding: 0 4px; margin-left: 4px;
    }
    @media (pointer: coarse) {
      .key-hint { display: none; } /* keyboard hints are noise on touch screens */
    }
  `,
})
export class ContextStudyComponent implements OnInit {
  private readonly studyApi = inject(StudyApi);
  private readonly notify = inject(NotifyService);
  private readonly route = inject(ActivatedRoute);
  // "protected": the template may use it, code outside this component may not.
  protected readonly speech = inject(SpeechService);

  readonly card = signal<StudyCardDto | null>(null);
  readonly remaining = signal(0);
  readonly loading = signal(true);
  readonly hintShown = signal(false);
  /** The check's result; null while the user is still answering. */
  readonly check = signal<AnswerCheck | null>(null);
  /** What was typed when Check was pressed (the input may change afterwards). */
  readonly answered = signal('');
  readonly countedAsCorrect = signal(false);
  readonly autoplay = signal(readAutoplay());

  /** The input's text. A plain field: [(ngModel)] keeps it in sync with the input. */
  typed = '';

  private tag: string | undefined;
  private busy = false;

  /** The input element (the #answerInput in the template), to keep it focused. */
  private readonly input = viewChild<ElementRef<HTMLInputElement>>('answerInput');

  // computed(): a value derived from signals, recalculated when they change (like a C# getter
  // that Angular knows when to re-read).
  readonly context = computed(() => this.card()?.context ?? null);
  readonly citation = computed(() => htmlToText(this.card()?.word.term ?? ''));
  readonly sentenceHtml = computed(() => {
    const c = this.context();
    return c ? escapeHtml(c.before + c.answer + c.after) : '';
  });

  /** The grade Next sends: the app's, unless the user counted a miss as correct. */
  readonly grade = computed<ReviewGrade>(() =>
    this.countedAsCorrect() ? 'Good' : (this.check()?.grade ?? 'Again'));
  readonly passed = computed(() => this.grade() === 'Good');
  readonly nextInterval = computed(() => {
    const card = this.card();
    if (!card) return '';
    return this.passed() ? card.intervals.good : card.intervals.again;
  });

  readonly verdict = computed(() => {
    const check = this.check();
    if (!check) return '';
    if (this.countedAsCorrect()) return 'Counted as correct.';
    const hint = this.hintShown() ? ', with the hint' : '';
    switch (check.result) {
      case 'correct':
        return hint ? `Correct${hint}.` : 'Correct!';
      case 'almost':
        return hint ? `Almost${hint}.` : 'Almost: mind the spelling.';
      case 'wrongForm':
        return 'Right word, wrong form.';
      default:
        return this.answered() ? 'Not quite.' : 'The answer:';
    }
  });

  ngOnInit(): void {
    this.tag = this.route.snapshot.queryParamMap.get('tag') ?? undefined;
    this.loadFirst();
  }

  /** Enter in the input (or the main button): check the answer, or go on once checked. */
  onEnter(): void {
    if (this.check()) this.next();
    else this.submit();
  }

  /** Checks the typed answer. An empty box does nothing: a double Enter that lands on the next
   *  card must not fail it. Giving up is the "I don't know" button. */
  submit(): void {
    if (this.typed.trim().length === 0) return;
    this.checkTyped();
  }

  giveUp(): void {
    this.typed = '';
    this.checkTyped();
    this.focusInput();
  }

  private checkTyped(): void {
    const context = this.context();
    if (!context || this.check()) return;
    this.answered.set(this.typed.trim());
    this.check.set(checkAnswer(this.typed, context, this.hintShown()));
    if (this.autoplay()) this.speak();
  }

  /** "Count as correct" is for a typed answer the app judged wrong that also fits; not for an
   *  empty one, nor for a right answer that missed only because of the hint. */
  readonly canCountAsCorrect = computed(() => {
    const result = this.check()?.result;
    return !this.countedAsCorrect() && this.answered().length > 0
      && (result === 'wrong' || result === 'wrongForm');
  });

  showHint(): void {
    this.hintShown.set(true);
    this.focusInput();
  }

  countAsCorrect(): void {
    this.countedAsCorrect.set(true);
    this.focusInput();
  }

  toggleAutoplay(): void {
    const on = !this.autoplay();
    this.autoplay.set(on);
    writeAutoplay(on);
  }

  async next(): Promise<void> {
    const card = this.card();
    const context = this.context();
    if (!card || !context || !this.check() || this.busy) return;
    this.busy = true;
    // Focus now, while still inside the tap: a phone opens the keyboard only for a focus that
    // comes from the user's own action, not one after the server answers.
    this.focusInput();
    // Cleared now, not when the next card arrives: what the user types meanwhile is kept.
    this.typed = '';
    try {
      const next = await firstValueFrom(
        this.studyApi.grade(card.word.id, 'InContext', this.grade(), this.tag, context.sentenceId));
      this.show(next.card, next.remaining);
    } catch (error) {
      await this.recover(error, 'Could not save the answer.');
    } finally {
      this.busy = false;
    }
  }

  /** Deletes the sentence without grading the card, which comes back with another one. */
  async badSentence(): Promise<void> {
    const context = this.context();
    if (!context || this.busy) return;
    this.busy = true;
    this.focusInput();
    this.typed = '';
    try {
      try {
        await firstValueFrom(this.studyApi.deleteSentence(context.sentenceId));
      } catch (error) {
        await this.recover(error, 'Could not remove the sentence.');
        return;
      }
      this.notify.success('Sentence removed.');
      try {
        await this.reload();
      } catch (error) {
        // The sentence is gone; only loading the next card failed.
        this.notify.httpError(error, 'Could not load the next card.');
      }
    } finally {
      this.busy = false;
    }
  }

  /**
   * 400 or 404: the card changed meanwhile, e.g. its word was edited on another device, which
   * throws its sentences away. This card can't be answered any more, so move on to the next one
   * instead of failing on it again. Other errors (offline, server) keep the card for a retry.
   */
  private async recover(error: unknown, message: string): Promise<void> {
    const status = error instanceof HttpErrorResponse ? error.status : 0;
    if (status !== 400 && status !== 404) {
      this.notify.httpError(error, message);
      return;
    }
    this.notify.success('This card changed meanwhile; here is the next one.');
    try {
      await this.reload();
    } catch (reloadError) {
      this.notify.httpError(reloadError);
    }
  }

  private async reload(): Promise<void> {
    const next = await firstValueFrom(this.studyApi.next('InContext', this.tag));
    this.show(next.card, next.remaining);
  }

  private speak(): void {
    const card = this.card();
    if (card) this.speech.speak(this.sentenceHtml(), card.word.languageCode);
  }

  private async loadFirst(): Promise<void> {
    try {
      const next = await firstValueFrom(this.studyApi.next('InContext', this.tag));
      this.show(next.card, next.remaining);
    } catch (error) {
      this.notify.httpError(error);
    } finally {
      this.loading.set(false);
      // The input exists only once the card is on screen: focus it after this render.
      setTimeout(() => this.focusInput());
    }
  }

  private show(card: StudyCardDto | null, remaining: number): void {
    this.card.set(card);
    this.remaining.set(remaining);
    // `typed` was cleared when the user moved on (next, Bad sentence), so letters typed while
    // this card loaded are kept.
    this.answered.set('');
    this.check.set(null);
    this.hintShown.set(false);
    this.countedAsCorrect.set(false);
    // Let the server write sentences for the cards after this one. Nobody waits for it, and a
    // failure changes nothing here, so errors are ignored.
    if (card) this.studyApi.prepareContext().subscribe({ error: () => {} });
  }

  private focusInput(): void {
    this.input()?.nativeElement.focus();
  }
}

/** localStorage can throw (private mode, blocked storage): then auto-play is simply on. */
function readAutoplay(): boolean {
  try {
    return localStorage.getItem(AUTOPLAY_KEY) !== 'off';
  } catch {
    return true;
  }
}

function writeAutoplay(on: boolean): void {
  try {
    localStorage.setItem(AUTOPLAY_KEY, on ? 'on' : 'off');
  } catch {
    // Not remembered on this device; it still applies for this session.
  }
}
