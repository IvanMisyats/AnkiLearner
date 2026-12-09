import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { firstValueFrom } from 'rxjs';
import { COURSE_HEADER, SettingsDto } from './api.types';
import { AuthService } from './auth.service';
import { courseFromUrlGuard, courseInterceptor } from './course.interceptor';
import { CourseService } from './course.service';

const settings: SettingsDto = {
  courses: [
    { languageCode: 'da', knownLanguages: ['en', 'uk'], dailyNewLimit: 20 },
    { languageCode: 'en', knownLanguages: ['uk'], dailyNewLimit: 5 },
  ],
  maxIntervalDays: 36500,
  desiredRetention: 0.9,
  fsrsWeights: null,
};

@Component({ template: 'page' })
class PageComponent {}

describe('CourseService', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    localStorage.removeItem('ankilearner.course');
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withInterceptors([courseInterceptor])),
        provideHttpClientTesting(),
        provideRouter([
          {
            path: '',
            canActivateChild: [courseFromUrlGuard],
            children: [
              { path: 'study', component: PageComponent },
              { path: 'switching', component: PageComponent },
            ],
          },
        ]),
      ],
    });
    http = TestBed.inject(HttpTestingController);
    TestBed.inject(AuthService).settings.set(settings);
  });

  afterEach(() => {
    http.verify();
    localStorage.removeItem('ankilearner.course');
  });

  it('starts in the primary course', () => {
    const courses = TestBed.inject(CourseService);

    expect(courses.activeCode()).toBe('da');
    expect(courses.isPrimaryActive()).toBe(true);
    expect(courses.several()).toBe(true);
  });

  it('remembers the chosen course for the device, and ignores one the user does not learn', () => {
    const courses = TestBed.inject(CourseService);

    expect(courses.select('sv')).toBe(false);
    expect(courses.select('en')).toBe(true);

    expect(courses.activeCode()).toBe('en');
    expect(courses.knownLanguagesOf('en')).toEqual(['uk']);
    expect(localStorage.getItem('ankilearner.course')).toBe('en');
  });

  it('falls back to the primary when the remembered course was removed', () => {
    const courses = TestBed.inject(CourseService);
    courses.select('en');

    courses.setCourses([settings.courses[0]]);

    expect(courses.activeCode()).toBe('da');
  });

  it('sends the course header on API calls, unless a call names its own course', async () => {
    const courses = TestBed.inject(CourseService);
    const client = TestBed.inject(HttpClient);
    courses.select('en');

    firstValueFrom(client.get('/api/words'));
    firstValueFrom(client.get('/api/study/counts', { headers: { [COURSE_HEADER]: 'da' } }));
    firstValueFrom(client.get('/other'));

    expect(http.expectOne('/api/words').request.headers.get(COURSE_HEADER)).toBe('en');
    expect(http.expectOne('/api/study/counts').request.headers.get(COURSE_HEADER)).toBe('da');
    expect(http.expectOne('/other').request.headers.has(COURSE_HEADER)).toBe(false);
  });

  it('switches to the course a link names with ?lang=, and drops it from the address', async () => {
    const harness = await RouterTestingHarness.create();

    await harness.navigateByUrl('/study?lang=en');

    expect(TestBed.inject(CourseService).activeCode()).toBe('en');
    expect(TestBed.inject(Router).url).toBe('/study');
  });

  it('switchTo reloads the current page in the new course', async () => {
    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl('/study');
    const router = TestBed.inject(Router);

    await TestBed.inject(CourseService).switchTo('en');

    expect(TestBed.inject(CourseService).activeCode()).toBe('en');
    expect(router.url).toBe('/study');
  });

  it('after "unknown course" (removed elsewhere) reloads the list and retries in the primary', async () => {
    const courses = TestBed.inject(CourseService);
    courses.select('en');
    let answer: unknown;
    firstValueFrom(TestBed.inject(HttpClient).get('/api/words')).then((body) => (answer = body));

    http.expectOne((r) => r.url === '/api/words' && r.headers.get(COURSE_HEADER) === 'en').flush(
      { type: 'unknown-course', title: "You are not learning 'en'." },
      { status: 400, statusText: 'Bad Request' },
    );
    await Promise.resolve(); // let the interceptor start the reload
    http.expectOne('/api/settings').flush({ ...settings, courses: [settings.courses[0]] });
    await new Promise((resolve) => setTimeout(resolve));
    http.expectOne((r) => r.url === '/api/words' && r.headers.get(COURSE_HEADER) === 'da').flush([]);
    await new Promise((resolve) => setTimeout(resolve));

    expect(courses.activeCode()).toBe('da');
    expect(answer).toEqual([]);
  });

  it('ignores a second switch while one is still on its way', async () => {
    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl('/study');
    const courses = TestBed.inject(CourseService);

    const first = courses.switchTo('en');
    const second = courses.switchTo('da'); // a double tap: would otherwise return to '/switching'
    await Promise.all([first, second]);

    expect(courses.activeCode()).toBe('en');
    expect(TestBed.inject(Router).url).toBe('/study');
  });
});
