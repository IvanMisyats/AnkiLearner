import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { StudyCardDto } from '../../core/api.types';
import { ContextStudyComponent } from './context-study.component';

describe('ContextStudyComponent', () => {
  let http: HttpTestingController;

  const card: StudyCardDto = {
    word: {
      id: 'w1',
      languageCode: 'da',
      term: 'en aftale',
      transcription: null,
      partOfSpeech: 'noun',
      gender: 'en',
      example: null,
      notes: null,
      createdAt: '2026-12-08T00:00:00Z',
      updatedAt: '2026-12-08T00:00:00Z',
      translations: [{ languageCode: 'en', text: 'agreement', exampleTranslation: null }],
      tags: [],
    },
    prompt: 'We kept the agreement in the end.',
    answer: 'en aftale',
    isNew: true,
    intervals: { again: '10 min', hard: '10 min', good: '3 d', easy: '8 d' },
    context: {
      sentenceId: 's1',
      before: 'Vi overholdt ',
      answer: 'aftalen',
      after: ' til sidst.',
      accepted: [],
      forms: ['en aftale', 'aftale', 'aftalen', 'aftaler', 'aftalerne'],
      form: 'definite singular',
      translation: 'We kept the agreement in the end.',
    },
  };

  /** Lets pending promises and timers run (the component awaits each server answer). */
  const settle = () => new Promise((resolve) => setTimeout(resolve));

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [ContextStudyComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  /** Shows `payload`; every shown card also asks the server to prepare more sentences. */
  async function render(payload: StudyCardDto | null = card) {
    const fixture = TestBed.createComponent(ContextStudyComponent);
    fixture.detectChanges(); // ngOnInit asks for the first card
    http.expectOne((r) => r.url === '/api/study/next' && r.params.get('exercise') === 'InContext')
      .flush({ card: payload, remaining: 2 });
    await settle();
    if (payload) http.expectOne('/api/study/in-context/prepare').flush(null);
    await fixture.whenStable();
    fixture.detectChanges();
    return fixture;
  }

  const text = (fixture: { nativeElement: HTMLElement }) => fixture.nativeElement.textContent ?? '';

  it('shows the sentence with a gap and its translation, not the answer', async () => {
    const fixture = await render();

    expect(text(fixture)).toContain('Vi overholdt ______ til sidst.');
    expect(text(fixture)).toContain('We kept the agreement in the end.');
    expect(text(fixture)).not.toContain('aftalen');
    expect(text(fixture)).not.toContain('en aftale');
  });

  it('grades a right answer Good and sends the answered sentence', async () => {
    const fixture = await render();
    const component = fixture.componentInstance;

    component.typed = ' Aftalen ';
    component.onEnter(); // Enter checks…
    fixture.detectChanges();
    expect(text(fixture)).toContain('Correct!');
    expect(text(fixture)).toContain('Vi overholdt aftalen til sidst.');
    expect(text(fixture)).toContain('Next · 3 d');

    component.onEnter(); // …and Enter again goes on
    const grade = http.expectOne('/api/study/grade');
    expect(grade.request.body).toEqual({ wordId: 'w1', exercise: 'InContext', grade: 'Good', sentenceId: 's1' });
    grade.flush({ card: null, remaining: 0 });
    await fixture.whenStable();
    fixture.detectChanges();
    expect(text(fixture)).toContain('All done for now!');
  });

  it('calls another form of the word a wrong form, graded Again unless counted as correct', async () => {
    const fixture = await render();
    const component = fixture.componentInstance;

    component.typed = 'aftaler';
    component.submit();
    fixture.detectChanges();
    expect(text(fixture)).toContain('Right word, wrong form.');
    expect(text(fixture)).toContain('You typed: aftaler');
    expect(text(fixture)).toContain('en aftale · definite singular');
    expect(text(fixture)).toContain('Next · 10 min');
    expect(component.grade()).toBe('Again');

    component.countAsCorrect();
    fixture.detectChanges();
    expect(component.grade()).toBe('Good');
    expect(text(fixture)).toContain('Next · 3 d');
  });

  it('shows the word as a hint, and a hinted answer counts as a miss', async () => {
    const fixture = await render();
    const component = fixture.componentInstance;

    component.showHint();
    fixture.detectChanges();
    expect(text(fixture)).toContain('Hint: en aftale');

    component.typed = 'aftalen';
    component.submit();
    fixture.detectChanges();
    expect(text(fixture)).toContain('Correct, with the hint.');
    expect(component.grade()).toBe('Again');
    expect(text(fixture)).not.toContain('Count as correct'); // the hint, not the answer, made it a miss
  });

  it('ignores Enter on an empty box, so a double Enter cannot fail the next card', async () => {
    const fixture = await render();
    const component = fixture.componentInstance;

    component.typed = '  ';
    component.onEnter();
    fixture.detectChanges();

    expect(component.check()).toBeNull();
    expect(text(fixture)).toContain('______');
  });

  it('"I don\'t know" shows the answer and grades Again', async () => {
    const fixture = await render();
    const component = fixture.componentInstance;

    component.typed = 'half typed';
    component.giveUp();
    fixture.detectChanges();

    expect(text(fixture)).toContain('The answer:');
    expect(text(fixture)).toContain('aftalen');
    expect(component.grade()).toBe('Again');
    expect(text(fixture)).not.toContain('Count as correct'); // nothing typed, nothing to count
  });

  it('Bad sentence deletes it without grading and loads the card again', async () => {
    const fixture = await render();

    fixture.componentInstance.badSentence();
    http.expectOne((r) => r.method === 'DELETE' && r.url === '/api/study/in-context/sentences/s1').flush(null);
    await settle();
    const other = { ...card, context: { ...card.context!, sentenceId: 's2', before: 'Vi har lavet en ', answer: 'aftale', after: '.' } };
    http.expectOne((r) => r.url === '/api/study/next').flush({ card: other, remaining: 2 });
    await settle();
    http.expectOne('/api/study/in-context/prepare').flush(null);
    await fixture.whenStable();
    fixture.detectChanges();

    http.expectNone('/api/study/grade');
    expect(text(fixture)).toContain('Vi har lavet en ______.');
  });

  it('moves on when the card changed meanwhile (the grade is refused)', async () => {
    const fixture = await render();
    const component = fixture.componentInstance;
    component.typed = 'aftalen';
    component.submit();

    component.next();
    http.expectOne('/api/study/grade').flush({ title: 'This word is not ready for In context.' },
      { status: 400, statusText: 'Bad Request' });
    await settle();
    http.expectOne((r) => r.url === '/api/study/next').flush({ card: null, remaining: 0 });
    await fixture.whenStable();
    fixture.detectChanges();

    expect(text(fixture)).toContain('All done for now!');
  });

  it('keeps what is typed while the next card loads', async () => {
    const fixture = await render();
    const component = fixture.componentInstance;
    component.typed = 'aftalen';
    component.submit();

    component.next();
    expect(component.typed).toBe(''); // cleared at once…
    component.typed = 'kø'; // …and the user starts on the next card before it arrives
    const other = { ...card, context: { ...card.context!, sentenceId: 's2' } };
    http.expectOne('/api/study/grade').flush({ card: other, remaining: 1 });
    await settle();
    http.expectOne('/api/study/in-context/prepare').flush(null);
    await fixture.whenStable();

    expect(component.typed).toBe('kø');
  });

  it('says so when nothing is waiting', async () => {
    const fixture = await render(null);
    expect(text(fixture)).toContain('All done for now!');
  });
});
