import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { StudyCountsDto } from '../../core/api.types';
import { AuthService } from '../../core/auth.service';
import { CourseService } from '../../core/course.service';
import { DashboardComponent } from './dashboard.component';

describe('DashboardComponent', () => {
  let http: HttpTestingController;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [DashboardComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
    TestBed.inject(AuthService).settings.set({
      courses: [{ languageCode: 'da', knownLanguages: ['en'], dailyNewLimit: 20 }],
      maxIntervalDays: 36500, desiredRetention: 0.9, fsrsWeights: null,
    });
  });

  afterEach(() => {
    http.verify();
    localStorage.removeItem('ankilearner.course'); // a test may pick a course
  });

  async function render(counts: StudyCountsDto[]) {
    const fixture = TestBed.createComponent(DashboardComponent);
    fixture.detectChanges(); // ngOnInit issues counts + tags + languages
    http.expectOne((r) => r.url === '/api/study/counts').flush(counts);
    http.expectOne('/api/tags').flush([]);
    http.expectOne('/api/languages').flush([{ code: 'da', name: 'Danish' }]);
    await fixture.whenStable();
    fixture.detectChanges();
    return fixture;
  }

  it('shows a reviewed-today counter per direction', async () => {
    const fixture = await render([
      { exercise: 'TargetToKnown', due: 3, new: 5, reviewedToday: 12 },
      { exercise: 'KnownToTarget', due: 0, new: 0, reviewedToday: 7 },
    ]);
    const text = fixture.nativeElement.textContent as string;

    expect(text).toContain('reviewed today');
    expect(text).toContain('12');
    expect(text).toContain('7');
  });

  it('hides In context unless the server offers it', async () => {
    const fixture = await render([
      { exercise: 'TargetToKnown', due: 0, new: 0, reviewedToday: 0 },
      { exercise: 'KnownToTarget', due: 0, new: 0, reviewedToday: 0 },
    ]);

    expect(fixture.componentInstance.directions().map((d) => d.exercise)).toEqual(['TargetToKnown', 'KnownToTarget']);
    expect(fixture.nativeElement.textContent).not.toContain('in context');
  });

  it('shows In context when offered, and prepares its sentences, then refreshes the counts', async () => {
    const fixture = TestBed.createComponent(DashboardComponent);
    fixture.detectChanges();
    http.expectOne((r) => r.url === '/api/study/counts').flush([
      { exercise: 'TargetToKnown', due: 1, new: 0, reviewedToday: 0 },
      { exercise: 'KnownToTarget', due: 0, new: 0, reviewedToday: 0 },
      { exercise: 'InContext', due: 0, new: 0, reviewedToday: 0 },
    ]);
    http.expectOne('/api/tags').flush([]);
    http.expectOne('/api/languages').flush([{ code: 'da', name: 'Danish' }]);
    await new Promise((resolve) => setTimeout(resolve)); // let the counts promise finish
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('Danish in context');
    expect(fixture.nativeElement.textContent).toContain('Preparing sentences…');

    http.expectOne('/api/study/in-context/prepare').flush(null);
    await new Promise((resolve) => setTimeout(resolve));
    http.expectOne((r) => r.url === '/api/study/counts').flush([
      { exercise: 'TargetToKnown', due: 1, new: 0, reviewedToday: 0 },
      { exercise: 'KnownToTarget', due: 0, new: 0, reviewedToday: 0 },
      { exercise: 'InContext', due: 0, new: 4, reviewedToday: 0 },
    ]);
    await new Promise((resolve) => setTimeout(resolve)); // let "preparing" end
    fixture.detectChanges();

    expect(fixture.componentInstance.totalFor('InContext')).toBe(4);
    expect(fixture.nativeElement.textContent).toContain('Type the missing word');
  });

  it('leaves Start disabled when only reviewed-today is non-zero', async () => {
    // Reviews already done are history — they must not make the direction look startable.
    const fixture = await render([
      { exercise: 'TargetToKnown', due: 0, new: 0, reviewedToday: 12 },
      { exercise: 'KnownToTarget', due: 1, new: 0, reviewedToday: 0 },
    ]);

    expect(fixture.componentInstance.totalFor('TargetToKnown')).toBe(0);
    expect(fixture.componentInstance.totalFor('KnownToTarget')).toBe(1);
  });

  it('names the primary language\'s due cards while another language is open', async () => {
    TestBed.inject(AuthService).settings.set({
      courses: [
        { languageCode: 'da', knownLanguages: ['en'], dailyNewLimit: 20 },
        { languageCode: 'en', knownLanguages: ['uk'], dailyNewLimit: 5 },
      ],
      maxIntervalDays: 36500, desiredRetention: 0.9, fsrsWeights: null,
    });
    TestBed.inject(CourseService).select('en');
    const fixture = TestBed.createComponent(DashboardComponent);
    fixture.detectChanges();
    // This tab's counts (the interceptor adds its header in the app), and the primary's.
    http.expectOne((r) => r.url === '/api/study/counts' && !r.headers.has('X-Learning-Language'))
      .flush([{ exercise: 'TargetToKnown', due: 1, new: 0, reviewedToday: 0 }]);
    http.expectOne((r) => r.url === '/api/study/counts' && r.headers.get('X-Learning-Language') === 'da')
      .flush([
        { exercise: 'TargetToKnown', due: 7, new: 2, reviewedToday: 0 },
        { exercise: 'KnownToTarget', due: 5, new: 0, reviewedToday: 0 },
      ]);
    http.expectOne('/api/tags').flush([]);
    http.expectOne('/api/languages').flush([{ code: 'da', name: 'Danish' }, { code: 'en', name: 'English' }]);
    await fixture.whenStable();
    fixture.detectChanges();
    const text = fixture.nativeElement.textContent as string;

    expect(text).toContain('Learn English');
    expect(text).toContain('12 Danish cards due');
    expect(text).toContain('Study Danish');
  });
});
