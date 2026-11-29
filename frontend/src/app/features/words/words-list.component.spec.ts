import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideLocationMocks } from '@angular/common/testing';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { WordsListComponent } from './words-list.component';

const word = {
  id: 'w1',
  languageCode: 'da',
  term: 'sund',
  transcription: null,
  partOfSpeech: null,
  gender: null,
  example: null,
  notes: null,
  createdAt: '2026-09-06T00:00:00Z',
  updatedAt: '2026-09-06T00:00:00Z',
  translations: [{ languageCode: 'en', text: 'sound, food, well', exampleTranslation: null }],
  tags: [],
};

const settle = () => new Promise((resolve) => setTimeout(resolve, 0));

describe('WordsListComponent — Needs improving', () => {
  let http: HttpTestingController;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideLocationMocks(),
        provideRouter([{ path: 'words', component: WordsListComponent }]),
      ],
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  const page = (items: object[]) => ({ items, total: items.length, page: 1, pageSize: 25 });

  async function render(path: string, incomplete: boolean) {
    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl(path, WordsListComponent);
    const list = http.expectOne((r) => r.url === '/api/words');
    expect(list.request.params.get('incomplete')).toBe(incomplete ? 'true' : null);
    list.flush(page([word]));
    http.expectOne('/api/tags').flush([]);
    await harness.fixture.whenStable();
    harness.detectChanges();
    return harness;
  }

  const editLink = (harness: RouterTestingHarness) =>
    harness.routeNativeElement!.querySelector('a[aria-label="Edit"]')!.getAttribute('href');

  it('filters to the words that need improving and opens them in queue mode', async () => {
    const harness = await render('/words', false);
    expect(editLink(harness)).toBe('/words/w1/edit');

    const chip = Array.from(harness.routeNativeElement!.querySelectorAll('mat-chip-option'))
      .find((c) => c.textContent!.includes('Needs improving')) as HTMLElement;
    // A Material chip option toggles on the click of its inner button.
    (chip.querySelector('button') as HTMLButtonElement).click();
    harness.detectChanges();

    const list = http.expectOne((r) => r.url === '/api/words');
    expect(list.request.params.get('incomplete')).toBe('true');
    list.flush(page([word]));
    await settle();
    harness.detectChanges();

    expect(TestBed.inject(Router).url).toBe('/words?incomplete=true');
    expect(editLink(harness)).toBe('/words/w1/edit?queue=incomplete');
    expect(harness.routeNativeElement!.textContent).toContain('1 word needs improving');
  });

  it('reads the filter from the URL, so Back from the form returns to it', async () => {
    const harness = await render('/words?incomplete=true', true);
    expect(editLink(harness)).toBe('/words/w1/edit?queue=incomplete');
  });

  it('follows the URL when only the query changes (the toolbar link back to /words)', async () => {
    const harness = await render('/words?incomplete=true', true);

    await harness.navigateByUrl('/words');
    const list = http.expectOne((r) => r.url === '/api/words');
    expect(list.request.params.get('incomplete')).toBeNull();
    list.flush(page([word]));
    await settle();
    harness.detectChanges();

    expect(editLink(harness)).toBe('/words/w1/edit');
  });
});
