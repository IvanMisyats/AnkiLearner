import { TestBed } from '@angular/core/testing';
import { SpeakButtonComponent } from './speak-button.component';
import { SpeechService } from './speech.service';

/**
 * Stands in for window.speechSynthesis, which the test environment does not have. It records
 * what would be spoken and lets a test announce voices later, as Chrome does.
 */
class FakeSynth {
  voices: { lang: string; name: string }[] = [];
  spoken: { text: string; lang: string; voice: unknown }[] = [];
  cancelled = 0;
  private listeners: (() => void)[] = [];

  getVoices() {
    return this.voices;
  }
  addEventListener(_type: string, listener: () => void) {
    this.listeners.push(listener);
  }
  cancel() {
    this.cancelled++;
  }
  speak(utterance: { text: string; lang: string; voice: unknown }) {
    this.spoken.push(utterance);
  }
  announce(voices: { lang: string; name: string }[]) {
    this.voices = voices;
    this.listeners.forEach((listener) => listener());
  }
}

/** Minimal SpeechSynthesisUtterance: just the fields the service sets. */
class FakeUtterance {
  lang = '';
  voice: unknown = null;
  constructor(public text: string) {}
}

describe('SpeechService', () => {
  let synth: FakeSynth;

  beforeEach(() => {
    synth = new FakeSynth();
    // defineProperty adds the missing browser APIs for this test only (configurable: removable).
    Object.defineProperty(window, 'speechSynthesis', { value: synth, configurable: true });
    Object.defineProperty(globalThis, 'SpeechSynthesisUtterance', { value: FakeUtterance, configurable: true });
  });

  afterEach(() => {
    delete (window as { speechSynthesis?: unknown }).speechSynthesis;
    delete (globalThis as { SpeechSynthesisUtterance?: unknown }).SpeechSynthesisUtterance;
  });

  it('can speak a language only once a voice for it is installed', () => {
    const speech = TestBed.inject(SpeechService);
    expect(speech.canSpeak('da')).toBe(false);

    synth.announce([{ lang: 'da-DK', name: 'Dansk' }]); // voices arrive late
    expect(speech.canSpeak('da')).toBe(true);
    expect(speech.canSpeak('d')).toBe(false); // a prefix must end at the region
  });

  it("matches Android's underscore form (da_DK)", () => {
    synth.voices = [{ lang: 'da_DK', name: 'Dansk' }];
    expect(TestBed.inject(SpeechService).canSpeak('da')).toBe(true);
  });

  it('reads the visible text with a voice for the language, cutting off the previous word', () => {
    const danish = { lang: 'da-DK', name: 'Dansk' };
    synth.voices = [{ lang: 'en-US', name: 'English' }, danish];

    TestBed.inject(SpeechService).speak('<b>en</b>&nbsp;hund', 'da');

    expect(synth.cancelled).toBe(1);
    expect(synth.spoken).toEqual([expect.objectContaining({ text: 'en hund', lang: 'da-DK', voice: danish })]);
  });

  it('reads English in a British voice when there is one, as the cards\' IPA is British', () => {
    const british = { lang: 'en_GB', name: 'British' };
    synth.voices = [{ lang: 'en-US', name: 'American' }, british];

    TestBed.inject(SpeechService).speak('to record', 'en');

    expect(synth.spoken).toEqual([expect.objectContaining({ voice: british })]);
  });

  it('reads English in any English voice when there is no British one', () => {
    const american = { lang: 'en-US', name: 'American' };
    synth.voices = [american];

    TestBed.inject(SpeechService).speak('to record', 'en');

    expect(synth.spoken).toEqual([expect.objectContaining({ voice: american })]);
  });

  it('reads nothing for an empty word', () => {
    TestBed.inject(SpeechService).speak('<br>', 'da');
    expect(synth.spoken).toEqual([]);
  });
});

describe('SpeakButtonComponent', () => {
  let synth: FakeSynth;

  beforeEach(() => {
    synth = new FakeSynth();
    Object.defineProperty(window, 'speechSynthesis', { value: synth, configurable: true });
    Object.defineProperty(globalThis, 'SpeechSynthesisUtterance', { value: FakeUtterance, configurable: true });
  });

  afterEach(() => {
    delete (window as { speechSynthesis?: unknown }).speechSynthesis;
    delete (globalThis as { SpeechSynthesisUtterance?: unknown }).SpeechSynthesisUtterance;
  });

  function render() {
    const fixture = TestBed.createComponent(SpeakButtonComponent);
    fixture.componentRef.setInput('text', 'en hund');
    fixture.componentRef.setInput('language', 'da');
    fixture.detectChanges();
    return fixture;
  }

  it('is hidden without a voice for the language', () => {
    expect(render().nativeElement.querySelector('button')).toBeNull();
  });

  it('reads the word on click', () => {
    synth.voices = [{ lang: 'da-DK', name: 'Dansk' }];
    const fixture = render();

    fixture.nativeElement.querySelector('button').click();

    expect(synth.spoken.map((u) => u.text)).toEqual(['en hund']);
  });
});
