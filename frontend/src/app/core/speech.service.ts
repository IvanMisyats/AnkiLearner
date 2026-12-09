import { Injectable, signal } from '@angular/core';
import { htmlToText } from './word-html';

/**
 * Reads words aloud with the browser's built-in speech synthesis (the Web Speech API): no
 * server, no cost. Whether a language can be spoken depends on the voices installed on the
 * device (Android Chrome has Danish, a desktop may not), so speaker buttons ask canSpeak() first.
 *
 * `providedIn: 'root'` makes it one shared instance for the whole app (C#: a singleton).
 */
@Injectable({ providedIn: 'root' })
export class SpeechService {
  // The 'in' check is false in browsers (and test environments) without speech synthesis.
  private readonly synth: SpeechSynthesis | null =
    typeof window !== 'undefined' && 'speechSynthesis' in window ? window.speechSynthesis : null;

  /** Normalized languages of the installed voices ("da-dk", "en-gb"). A signal, so templates
   *  update when the voices arrive. */
  private readonly voiceLanguages = signal<string[]>([]);

  constructor() {
    const synth = this.synth;
    if (!synth) return;
    const load = () => this.voiceLanguages.set(synth.getVoices().map((v) => normalizeLanguage(v.lang)));
    load();
    // Chrome fills the voice list after the page has loaded and says so with this event.
    synth.addEventListener('voiceschanged', load);
  }

  /** True when the device has a voice for `language`, a code such as "da". */
  canSpeak(language: string): boolean {
    const code = normalizeLanguage(language);
    return this.voiceLanguages().some((lang) => matches(lang, code));
  }

  /** Reads an HTML field aloud in `language`, cutting off anything still being read. */
  speak(html: string, language: string): void {
    const synth = this.synth;
    const text = htmlToText(html);
    if (!synth || !text) return;

    const code = normalizeLanguage(language);
    const voices = synth.getVoices();
    // The preferred variant first (British English), else any voice for the language.
    const preferred = PREFERRED_VARIANT[code];
    const voice =
      (preferred ? voices.find((v) => normalizeLanguage(v.lang) === preferred) : undefined) ??
      voices.find((v) => matches(normalizeLanguage(v.lang), code)) ??
      null;
    const utterance = new SpeechSynthesisUtterance(text);
    utterance.voice = voice;
    utterance.lang = voice?.lang ?? language;
    synth.cancel();
    synth.speak(utterance);
  }
}

/**
 * The accent to read a language in when the device has several: the one its cards' IPA follows
 * (the AI prompts ask for British pronunciation of English, see ClaudeLookupProvider.IpaVariant).
 * `Record<string, string>` is a plain dictionary type, like C#'s Dictionary<string, string>.
 */
const PREFERRED_VARIANT: Record<string, string> = { en: 'en-gb' };

/** "da_DK" (some Android builds use the underscore) → "da-dk". */
function normalizeLanguage(language: string): string {
  return language.replace('_', '-').toLowerCase();
}

/** A voice language matches a code by its prefix: "da-dk" matches "da". */
function matches(voiceLanguage: string, code: string): boolean {
  return voiceLanguage === code || voiceLanguage.startsWith(code + '-');
}
