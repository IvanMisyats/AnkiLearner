import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { StudyCountsDto } from '../../core/api.types';
import { AuthService } from '../../core/auth.service';
import { HomeComponent } from './home.component';

describe('HomeComponent', () => {
  let http: HttpTestingController;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [HomeComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
    TestBed.inject(AuthService).settings.set({
      courses: [{ languageCode: 'da', knownLanguages: ['en', 'uk'], dailyNewLimit: 20 }],
      maxIntervalDays: 36500, desiredRetention: 0.9, fsrsWeights: null,
    });
  });

  afterEach(() => http.verify());

  /** Creates the page and answers the three requests it makes on arrival. */
  async function render(counts: StudyCountsDto[], aiAvailable = true) {
    const fixture = TestBed.createComponent(HomeComponent);
    fixture.detectChanges(); // ngOnInit sends the requests
    http.expectOne((r) => r.url === '/api/study/counts').flush(counts);
    http.expectOne('/api/lookup/status').flush({ available: aiAvailable, provider: 'claude' });
    http.expectOne('/api/languages').flush([
      { code: 'da', name: 'Danish' },
      { code: 'en', name: 'English' },
      { code: 'uk', name: 'Ukrainian' },
    ]);
    await fixture.whenStable();
    fixture.detectChanges();
    return fixture;
  }

  function text(fixture: { nativeElement: HTMLElement }): string {
    return fixture.nativeElement.textContent ?? '';
  }

  it('sums due and new cards over both directions', async () => {
    const fixture = await render([
      { exercise: 'TargetToKnown', due: 7, new: 3, reviewedToday: 4 },
      { exercise: 'KnownToTarget', due: 5, new: 2, reviewedToday: 9 },
    ]);

    expect(fixture.componentInstance.learnCards()[0].backlog).toEqual({ due: 12, new: 5 });
    expect(text(fixture)).toContain('12 due');
    expect(text(fixture)).toContain('5 new');
    expect(text(fixture)).not.toContain('Nothing due');
  });

  it('says "Nothing due right now" when nothing is due or new', async () => {
    // Reviews already done today don't count: they are history, not work left.
    const fixture = await render([
      { exercise: 'TargetToKnown', due: 0, new: 0, reviewedToday: 12 },
      { exercise: 'KnownToTarget', due: 0, new: 0, reviewedToday: 3 },
    ]);

    expect(text(fixture)).toContain('Nothing due right now');
    expect(text(fixture)).not.toContain(' new');
  });

  it('names the user\'s languages on the Translate card', async () => {
    const fixture = await render([]);

    expect(text(fixture)).toContain(
      'Look up a word, phrase or sentence in Danish, English or Ukrainian',
    );
    expect(text(fixture)).not.toContain('AI is not configured');
  });

  it('hints when AI is not configured, but keeps Translate a link', async () => {
    const fixture = await render([], false);

    expect(text(fixture)).toContain('AI is not configured on this server');
    const translate = fixture.nativeElement.querySelector('a[href="/translate"]');
    expect(translate).not.toBeNull();
  });

  it('has a page heading for screen readers', async () => {
    const fixture = await render([]);

    expect(fixture.nativeElement.querySelector('h1')?.textContent).toBe('Choose a mode');
  });

  it('links the two cards to /translate and /study', async () => {
    const fixture = await render([]);
    const links = Array.from(fixture.nativeElement.querySelectorAll('a')) as HTMLAnchorElement[];

    expect(links.map((a) => a.getAttribute('href'))).toEqual(['/translate', '/study?lang=da']);
  });

  it('shows one Learn card per language, primary first, each with its own counts', async () => {
    TestBed.inject(AuthService).settings.set({
      courses: [
        { languageCode: 'da', knownLanguages: ['en', 'uk'], dailyNewLimit: 20 },
        { languageCode: 'en', knownLanguages: ['uk'], dailyNewLimit: 5 },
      ],
      maxIntervalDays: 36500, desiredRetention: 0.9, fsrsWeights: null,
    });
    const fixture = TestBed.createComponent(HomeComponent);
    fixture.detectChanges();
    // Each course's counts are asked for in that course, never summed across languages.
    http.expectOne((r) => r.url === '/api/study/counts' && r.headers.get('X-Learning-Language') === 'da')
      .flush([{ exercise: 'TargetToKnown', due: 12, new: 3, reviewedToday: 0 }]);
    http.expectOne((r) => r.url === '/api/study/counts' && r.headers.get('X-Learning-Language') === 'en')
      .flush([{ exercise: 'TargetToKnown', due: 4, new: 5, reviewedToday: 0 }]);
    http.expectOne('/api/lookup/status').flush({ available: true, provider: 'claude' });
    http.expectOne('/api/languages').flush([
      { code: 'da', name: 'Danish' }, { code: 'en', name: 'English' }, { code: 'uk', name: 'Ukrainian' },
    ]);
    await fixture.whenStable();
    fixture.detectChanges();

    const titles = Array.from(fixture.nativeElement.querySelectorAll('.title')) as HTMLElement[];
    expect(titles.map((t) => t.textContent?.trim())).toEqual(['Translate', 'Learn Danish', 'Learn English']);
    expect(text(fixture)).toContain('12 due');
    expect(text(fixture)).toContain('4 due');
    const links = Array.from(fixture.nativeElement.querySelectorAll('a')) as HTMLAnchorElement[];
    expect(links.map((a) => a.getAttribute('href'))).toEqual(['/translate', '/study?lang=da', '/study?lang=en']);
  });
});
