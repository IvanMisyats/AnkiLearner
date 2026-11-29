import { Component, inject, input } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { SpeechService } from './speech.service';

/**
 * A speaker button that reads a word aloud. It renders nothing when the device has no voice
 * for the language, so it can be placed anywhere without a check.
 */
@Component({
  selector: 'app-speak-button',
  imports: [MatButtonModule, MatIconModule],
  template: `
    @if (speech.canSpeak(language())) {
      <button mat-icon-button type="button" class="speak" aria-label="Listen" (click)="speak($event)">
        <mat-icon>volume_up</mat-icon>
      </button>
    }
  `,
  styles: `
    :host { display: inline-flex; vertical-align: middle; }
    .speak { color: var(--mat-sys-on-surface-variant); }
  `,
})
export class SpeakButtonComponent {
  /** The word to read: an HTML field such as a term. */
  readonly text = input.required<string>();
  /** Its language code, e.g. "da". */
  readonly language = input.required<string>();

  // "protected": usable in this component's template, but not from outside.
  protected readonly speech = inject(SpeechService);

  speak(event: Event): void {
    // Don't let the click reach a surrounding clickable element.
    event.stopPropagation();
    this.speech.speak(this.text(), this.language());
  }
}
