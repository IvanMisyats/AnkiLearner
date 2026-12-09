import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideLocationMocks } from '@angular/common/testing';
import { TestBed } from '@angular/core/testing';
import { Component } from '@angular/core';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { AuthService } from '../../core/auth.service';
import { ConfirmData, ConfirmService } from '../../core/confirm.service';
import { WordFormComponent } from './word-form.component';

/** Stands in for the Material dialog so no real one is opened during tests. */
class ConfirmStub {
  answer = true;
  readonly asked: ConfirmData[] = [];

  async ask(data: ConfirmData): Promise<boolean> {
    this.asked.push(data);
    return this.answer;
  }
}

/** Lets pending promises settle — the confirmation resolves before the HTTP call is made. */
const settle = () => new Promise((resolve) => setTimeout(resolve, 0));

const word = {
  id: 'w1',
  languageCode: 'da',
  term: 'hund',
  transcription: null,
  partOfSpeech: null,
  gender: null,
  example: null,
  notes: null,
  createdAt: '2026-09-06T00:00:00Z',
  updatedAt: '2026-09-06T00:00:00Z',
  translations: [{ languageCode: 'en', text: 'dog', exampleTranslation: null }],
  tags: [],
};

describe('WordFormComponent — progress actions and lookup', () => {
  let http: HttpTestingController;
  let confirm: ConfirmStub;

  beforeEach(async () => {
    confirm = new ConfirmStub();
    await TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideLocationMocks(),
        provideRouter([
          { path: 'words/new', component: WordFormComponent },
          { path: 'words/:id/edit', component: WordFormComponent },
        ]),
        { provide: ConfirmService, useValue: confirm },
      ],
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
    // Read while the form is built, so it must be set before the component is created.
    TestBed.inject(AuthService).settings.set({
      courses: [{ languageCode: 'da', knownLanguages: ['en'], dailyNewLimit: 20 }],
      maxIntervalDays: 36500, desiredRetention: 0.9, fsrsWeights: null,
    });
  });

  afterEach(() => http.verify());

  /**
   * Navigates to a real route so the component picks up :id exactly as it does in the
   * app — RouterTestingHarness creates the routed component and hands it back.
   */
  async function render(url: string, editedId?: string) {
    const harness = await RouterTestingHarness.create();
    const component = await harness.navigateByUrl(url, WordFormComponent);
    http.expectOne('/api/lookup/status').flush({ available: false, provider: 'none' });
    http.expectOne('/api/tags').flush([]);
    if (editedId) http.expectOne(`/api/words/${editedId}`).flush(word);
    await harness.fixture.whenStable();
    harness.detectChanges();
    return { component, harness, text: () => harness.routeNativeElement!.textContent as string };
  }

  it('offers no reset button when adding a word', async () => {
    const { text } = await render('/words/new');
    expect(text()).not.toContain('Reset progress');
  });

  it('deletes the progress once the user confirms', async () => {
    const { component, text } = await render('/words/w1/edit', 'w1');
    expect(text()).toContain('Reset progress');

    const done = component.resetProgress();
    await settle();
    http.expectOne({ url: '/api/words/w1/progress', method: 'DELETE' }).flush(null);
    await done;

    expect(confirm.asked.length).toBe(1);
    expect(confirm.asked[0].confirmText).toBe('Reset');
    expect(confirm.asked[0].destructive).toBe(true);
  });

  it('does nothing when the user cancels', async () => {
    const { component } = await render('/words/w1/edit', 'w1');
    confirm.answer = false;

    await component.resetProgress();

    http.expectNone({ url: '/api/words/w1/progress', method: 'DELETE' });
    expect(confirm.asked.length).toBe(1);
  });

  it('Study again relearns the word without asking, disabled while it runs', async () => {
    const { harness } = await render('/words/w1/edit', 'w1');
    const studyAgainButton = () =>
      Array.from(harness.routeNativeElement!.querySelectorAll('button')).find((b) =>
        b.textContent!.includes('Study again'),
      )!;

    studyAgainButton().click();
    harness.detectChanges();
    const request = http.expectOne({ url: '/api/words/w1/relearn', method: 'POST' });
    expect(studyAgainButton().disabled).toBe(true);

    request.flush(null);
    await settle();
    harness.detectChanges();

    expect(studyAgainButton().disabled).toBe(false);
    expect(confirm.asked.length).toBe(0); // not destructive, so no confirmation
  });

  it('offers no Study again button when adding a word', async () => {
    const { text } = await render('/words/new');
    expect(text()).not.toContain('Study again');
  });

  it('escapes the AI lookup result before putting it into the HTML fields', async () => {
    const { component } = await render('/words/new');
    component.form.controls.term.setValue('mindre');

    const done = component.lookup();
    http.expectOne({ url: '/api/lookup', method: 'POST' }).flush({
      term: 'mindre <end>',
      transcription: '[ˈmendʁɐ]',
      partOfSpeech: 'adjective',
      gender: '',
      meanings: { en: ['less <than>'] },
      example: 'a <b> c',
      exampleTranslations: { en: 'x & y' },
    });
    await done;
    // The filled-in term triggers the duplicate check.
    http.expectOne((r) => r.url === '/api/words/duplicate').flush({ exists: false, wordId: null });

    const value = component.form.getRawValue();
    expect(value.term).toBe('mindre &lt;end&gt;');
    expect(value.example).toBe('a &lt;b&gt; c');
    expect(value.translations[0].text).toBe('less &lt;than&gt;'); // a single meaning: no list
    expect(value.translations[0].exampleTranslation).toBe('x &amp; y');
    expect(value.transcription).toBe('[ˈmendʁɐ]'); // plain-text field, as is
  });
});

describe('WordFormComponent — Improve', () => {
  let http: HttpTestingController;

  /** An imported Anki word: thin, with a mixed-up translation. */
  const sund = {
    ...word, // "..." copies every property of `word`; the ones below override it
    id: 'w1',
    term: 'sund',
    translations: [{ languageCode: 'en', text: 'sound, food, well', exampleTranslation: null }],
    tags: ['imported'],
  };

  const card = (overrides: object) => ({
    term: 'sund',
    transcription: '[sɔnˀ]',
    partOfSpeech: 'adjective',
    gender: '',
    meanings: { en: ['healthy', '<sound>'], uk: ['здоровий'] },
    example: 'Motion er sund.',
    exampleTranslations: { en: 'Exercise is healthy.', uk: 'Вправи корисні.' },
    note: 'Not the noun et sund.',
    existingWordId: null,
    ...overrides,
  });

  const improveResponse = {
    cards: [
      card({}),
      card({
        term: 'et sund', partOfSpeech: 'noun', gender: 'et',
        meanings: { en: ['strait'], uk: ['протока'] }, example: 'Vi sejlede gennem sundet.',
        exampleTranslations: { en: 'We sailed through the strait.', uk: '' }, note: '',
      }),
    ],
  };

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideLocationMocks(),
        provideRouter([{ path: 'words/:id/edit', component: WordFormComponent }]),
        { provide: ConfirmService, useValue: new ConfirmStub() },
      ],
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
    TestBed.inject(AuthService).settings.set({
      courses: [{ languageCode: 'da', knownLanguages: ['en', 'uk'], dailyNewLimit: 20 }],
      maxIntervalDays: 36500, desiredRetention: 0.9, fsrsWeights: null,
    });
  });

  afterEach(() => http.verify());

  async function render(loaded: object = sund) {
    const harness = await RouterTestingHarness.create();
    const component = await harness.navigateByUrl('/words/w1/edit', WordFormComponent);
    http.expectOne('/api/lookup/status').flush({ available: true, provider: 'Fake' });
    http.expectOne('/api/tags').flush([]);
    http.expectOne('/api/words/w1').flush(loaded);
    await harness.fixture.whenStable();
    harness.detectChanges();
    return { component, harness, text: () => harness.routeNativeElement!.textContent as string };
  }

  /** Runs Improve on w1 and answers it; the filled-in term then triggers the duplicate check. */
  async function improve(component: WordFormComponent, response: object = improveResponse) {
    const done = component.improve();
    const request = http.expectOne({ url: '/api/lookup/improve', method: 'POST' });
    request.flush(response);
    await done;
    http.expectOne((r) => r.url === '/api/words/duplicate').flush({ exists: false, wordId: null });
    return request.request.body;
  }

  it('shows Improve instead of Look up on the edit form', async () => {
    const { text } = await render();
    expect(text()).toContain('Improve');
    expect(text()).not.toContain('Look up');
  });

  it('sends the form as it is now and fills it with the first card, escaped', async () => {
    const { component, harness, text } = await render();
    component.form.controls.term.setValue('sund '); // an unsaved edit goes along

    const body = await improve(component);
    harness.detectChanges();

    expect(body).toEqual({
      term: 'sund ',
      transcription: null,
      partOfSpeech: null,
      gender: null,
      example: null,
      notes: null,
      translations: [{ languageCode: 'en', text: 'sound, food, well', exampleTranslation: null }],
      excludeWordId: 'w1',
    });
    const value = component.form.getRawValue();
    expect(value.term).toBe('sund');
    expect(value.transcription).toBe('[sɔnˀ]');
    expect(value.partOfSpeech).toBe('adjective');
    expect(value.example).toBe('Motion er sund.');
    expect(value.notes).toBe('Not the noun et sund.'); // empty notes take the AI's tip
    expect(value.translations[0].text).toBe('<ol><li>healthy</li><li>&lt;sound&gt;</li></ol>');
    expect(value.translations[0].exampleTranslation).toBe('Exercise is healthy.');
    expect(value.translations[1].text).toBe('здоровий');
    // The saved value of a changed field is shown; nothing for fields that were empty.
    expect(text()).toContain('Was: sound, food, well');
    expect(text()).not.toContain('Was: sund');
    // The other word the old card mixed in.
    expect(component.otherCards().map((e) => e.card.term)).toEqual(['et sund']);
    expect(text()).toContain('Other words in this card');
    expect(text()).toContain('Use for this word');
  });

  it('compares the "Was:" hints as visible text, and plain-text fields as they are', async () => {
    const { component, harness, text } = await render({
      ...sund,
      translations: [{ languageCode: 'en', text: '<b>sound</b>', exampleTranslation: null }],
      transcription: '[a&amp;b]',
    });

    component.translations.at(0).controls.text.setValue('sound'); // markup removed, same text
    component.form.controls.transcription.setValue('[sɔnˀ]');
    harness.detectChanges();

    expect(text()).not.toContain('Was: sound');
    expect(text()).toContain('Was: [a&amp;b]'); // shown as stored, not decoded
  });

  it("never replaces the user's own notes, and keeps a field the AI left empty", async () => {
    const { component } = await render({ ...sund, notes: 'Min egen note', partOfSpeech: 'adj.' });

    await improve(component, { cards: [card({ partOfSpeech: '', note: 'AI tip' })] });

    const value = component.form.getRawValue();
    expect(value.notes).toBe('Min egen note');
    expect(value.partOfSpeech).toBe('adj.');
  });

  it('Use for this word swaps the cards; an empty field falls back to the pre-Improve form', async () => {
    const { component } = await render();
    await improve(component);

    component.useCard(component.otherCards()[0]);
    http.expectOne((r) => r.url === '/api/words/duplicate').flush({ exists: false, wordId: null });

    const value = component.form.getRawValue();
    expect(value.term).toBe('et sund');
    expect(value.gender).toBe('et');
    expect(value.translations[0].text).toBe('strait');
    // The example came with this card, so its translations follow it, blank ones included.
    expect(value.translations[1].exampleTranslation).toBe('');
    // The card now has no note, but notes were empty before Improve: they take the new card's (none).
    expect(value.notes).toBe('');
    expect(component.otherCards().map((e) => e.card.term)).toEqual(['sund']);
  });

  it("adds another card as a new word with this word's tags", async () => {
    const { component } = await render();
    await improve(component);
    const entry = component.otherCards()[0];

    const done = component.addOther(entry);
    const request = http.expectOne({ url: '/api/words', method: 'POST' });
    expect(request.request.body.term).toBe('et sund');
    expect(request.request.body.tags).toEqual(['imported']);
    request.flush({ ...sund, id: 'w2', term: 'et sund' });
    await done;

    expect(entry.status()).toBe('added');
    expect(entry.wordId()).toBe('w2');
  });

  it("clicking a card's Add button adds that word without saving the form", async () => {
    const { component, harness } = await render();
    await improve(component);
    harness.detectChanges();

    const addButton = Array.from(
      harness.routeNativeElement!.querySelectorAll('app-translate-card button') as NodeListOf<HTMLButtonElement>,
    ).find((b) => b.textContent!.includes('Add'))!;
    addButton.click();
    await settle();

    http.expectOne({ url: '/api/words', method: 'POST' }).flush({ ...sund, id: 'w2', term: 'et sund' });
    await settle();
    http.expectNone({ url: '/api/words/w1', method: 'PUT' }); // the form was not submitted
  });

  it('locks the form and Save while Improve runs', async () => {
    const { component, harness } = await render();
    const saveButton = () =>
      harness.routeNativeElement!.querySelector('button[type="submit"]') as HTMLButtonElement;

    const done = component.improve();
    harness.detectChanges();
    expect(component.form.disabled).toBe(true);
    expect(saveButton().disabled).toBe(true);

    http.expectOne({ url: '/api/lookup/improve', method: 'POST' }).flush(improveResponse);
    await done;
    http.expectOne((r) => r.url === '/api/words/duplicate').flush({ exists: false, wordId: null });
    harness.detectChanges();

    expect(component.form.enabled).toBe(true);
    expect(saveButton().disabled).toBe(false);
  });

  it('the word\'s own card can be swapped back even when it matches another saved word', async () => {
    const { component, harness } = await render();
    const [own, homograph] = improveResponse.cards;
    await improve(component, { cards: [{ ...own, existingWordId: 'w9' }, homograph] });

    component.useCard(component.otherCards()[0]);
    http.expectOne((r) => r.url === '/api/words/duplicate').flush({ exists: false, wordId: null });
    harness.detectChanges();

    expect(component.otherCards()[0].status()).toBe('existing');
    expect(harness.routeNativeElement!.textContent).toContain('Use for this word');
  });

  it("edits a word of another language with that language's fields, whatever this tab's is", async () => {
    TestBed.inject(AuthService).settings.set({
      courses: [
        { languageCode: 'da', knownLanguages: ['en', 'uk'], dailyNewLimit: 20 },
        { languageCode: 'en', knownLanguages: ['uk'], dailyNewLimit: 5 },
      ],
      maxIntervalDays: 36500, desiredRetention: 0.9, fsrsWeights: null,
    });
    const english = {
      ...sund, term: 'to record', languageCode: 'en',
      translations: [{ languageCode: 'uk', text: 'записувати', exampleTranslation: null }],
    };
    const { component, harness } = await render(english);
    // Tag suggestions come from the word's course too.
    http.expectOne((r) => r.url === '/api/tags' && r.headers.get('X-Learning-Language') === 'en')
      .flush([{ id: 't1', name: 'phrasal', count: 1, totalCount: 1 }]);
    await harness.fixture.whenStable();

    expect(component.allTags()).toEqual(['phrasal']);
    expect(component.learningLanguage()).toBe('en');
    expect(component.translations.controls.map((g) => g.controls.languageCode.value)).toEqual(['uk']);
    expect(component.form.getRawValue().translations[0].text).toBe('записувати');
    expect(harness.routeNativeElement!.textContent).toContain('Word or phrase (EN');

    // A word Improve splits off goes into the edited word's language.
    await improve(component, {
      cards: [
        card({ term: 'to record', meanings: { uk: ['записувати'] }, exampleTranslations: { uk: '' } }),
        card({ term: 'a record', partOfSpeech: 'noun', meanings: { uk: ['запис'] }, exampleTranslations: { uk: '' } }),
      ],
    });
    const done = component.addOther(component.otherCards()[0]);
    const request = http.expectOne({ url: '/api/words', method: 'POST' });
    expect(request.request.headers.get('X-Learning-Language')).toBe('en');
    expect(request.request.body.translations.map((t: { languageCode: string }) => t.languageCode)).toEqual(['uk']);
    request.flush({ ...english, id: 'w3', term: 'a record' });
    await done;
  });

  it('drops an Improve answer that arrives after another word was opened', async () => {
    const { component, harness } = await render();

    const done = component.improve();
    const pending = http.expectOne({ url: '/api/lookup/improve', method: 'POST' });

    // The same component is reused for the next word (only :id changes).
    await harness.navigateByUrl('/words/w2/edit');
    http.expectOne('/api/words/w2').flush({ ...word, id: 'w2', term: 'kat' });
    await harness.fixture.whenStable();

    pending.flush(improveResponse);
    await done;

    expect(component.form.getRawValue().term).toBe('kat');
    expect(component.otherCards()).toEqual([]);
    expect(component.improving()).toBe(false);
  });
});

/** A blank page to navigate to (the word list, the study session). */
@Component({ template: '' })
class BlankPage {}

describe('WordFormComponent — queue mode and returnUrl', () => {
  let http: HttpTestingController;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideLocationMocks(),
        provideRouter([
          { path: 'words/:id/edit', component: WordFormComponent },
          { path: 'words', component: BlankPage },
          { path: 'study/:exercise', component: BlankPage },
        ]),
        { provide: ConfirmService, useValue: new ConfirmStub() },
      ],
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
    TestBed.inject(AuthService).settings.set({
      courses: [{ languageCode: 'da', knownLanguages: ['en'], dailyNewLimit: 20 }],
      maxIntervalDays: 36500, desiredRetention: 0.9, fsrsWeights: null,
    });
  });

  afterEach(() => http.verify());

  const url = () => TestBed.inject(Router).url;

  async function render(path: string, available: boolean) {
    const harness = await RouterTestingHarness.create();
    const component = await harness.navigateByUrl(path, WordFormComponent);
    http.expectOne('/api/lookup/status').flush({ available, provider: 'Fake' });
    http.expectOne('/api/tags').flush([]);
    http.expectOne('/api/words/w1').flush(word);
    await harness.fixture.whenStable();
    harness.detectChanges();
    return { component, harness, text: () => harness.routeNativeElement!.textContent as string };
  }

  /** Answers the Improve that queue mode / ?improve=1 starts on its own, and its duplicate check. */
  async function answerAutoImprove(term: string) {
    await settle();
    http.expectOne({ url: '/api/lookup/improve', method: 'POST' }).flush({
      cards: [{
        term, transcription: '[x]', partOfSpeech: 'noun', gender: 'en', meanings: { en: ['dog'] },
        example: 'Eksempel.', exampleTranslations: { en: 'Example.' }, note: '', existingWordId: null,
      }],
    });
    await settle();
    http.expectOne((r) => r.url === '/api/words/duplicate').flush({ exists: false, wordId: null });
  }

  it('queue mode improves each word on its own; Save & next opens the next word', async () => {
    const { component, harness, text } = await render('/words/w1/edit?queue=incomplete', true);
    await answerAutoImprove('en hund');
    harness.detectChanges();
    expect(text()).toContain('Save & next');
    expect(text()).toContain('Skip');
    expect(text()).toContain('Done');
    expect(component.form.getRawValue().term).toBe('en hund');

    const saved = component.save();
    http.expectOne({ url: '/api/words/w1', method: 'PUT' }).flush(word);
    await settle();
    http.expectOne('/api/words/incomplete/next?after=w1').flush({ wordId: 'w2' });
    await saved;
    await harness.fixture.whenStable();

    expect(url()).toBe('/words/w2/edit?queue=incomplete');
    http.expectOne('/api/words/w2').flush({ ...word, id: 'w2', term: 'kat' });
    await answerAutoImprove('en kat'); // the next word is improved on its own too
    expect(component.form.getRawValue().term).toBe('en kat');
  });

  it('Skip moves on without saving; with no word left the queue ends on the filtered list', async () => {
    const { component } = await render('/words/w1/edit?queue=incomplete', false);

    const skipped = component.skip();
    http.expectOne('/api/words/incomplete/next?after=w1').flush({ wordId: null });
    await skipped;
    await settle();

    http.expectNone({ method: 'PUT' });
    expect(url()).toBe('/words?incomplete=true');
  });

  it('?improve=1 runs Improve once, and Save goes back to the returnUrl', async () => {
    const returnUrl = encodeURIComponent('/study/TargetToKnown?tag=animals');
    const { component, text } = await render(`/words/w1/edit?improve=1&returnUrl=${returnUrl}`, true);
    await answerAutoImprove('en hund');
    expect(text()).not.toContain('Save & next'); // not queue mode
    // ?improve=1 is gone (Back or a reload won't pay for another call); returnUrl stays.
    expect(url()).toBe(`/words/w1/edit?returnUrl=${returnUrl}`);

    const saved = component.save();
    http.expectOne({ url: '/api/words/w1', method: 'PUT' }).flush(word);
    await saved;
    await settle();

    expect(url()).toBe('/study/TargetToKnown?tag=animals');
  });

  it('Cancel ignores an unsafe returnUrl and goes to the word list', async () => {
    const { component } = await render(
      `/words/w1/edit?returnUrl=${encodeURIComponent('https://evil.example')}`, false);

    component.leave();
    await settle();

    expect(url()).toBe('/words');
  });
});
