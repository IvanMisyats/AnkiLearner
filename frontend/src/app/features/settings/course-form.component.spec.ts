import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { CourseDto, Language } from '../../core/api.types';
import { AuthService } from '../../core/auth.service';
import { ConfirmService } from '../../core/confirm.service';
import { CourseService } from '../../core/course.service';
import { CourseFormComponent, CourseFormValue } from './course-form.component';
import { SettingsComponent } from './settings.component';

const languages: Language[] = [
  { code: 'da', name: 'Danish' },
  { code: 'en', name: 'English' },
  { code: 'uk', name: 'Ukrainian' },
];
const danish: CourseDto = { languageCode: 'da', knownLanguages: ['en', 'uk'], dailyNewLimit: 20 };
const english: CourseDto = { languageCode: 'en', knownLanguages: ['uk'], dailyNewLimit: 5 };

describe('CourseFormComponent', () => {
  function create(course: CourseDto | null) {
    const fixture = TestBed.createComponent(CourseFormComponent);
    // setInput sets an input() the way a parent template binding would.
    fixture.componentRef.setInput('languages', languages);
    fixture.componentRef.setInput('course', course);
    fixture.componentRef.setInput('taken', ['da']);
    fixture.detectChanges(); // runs ngOnInit
    return fixture.componentInstance;
  }

  it('starts from the course it edits, and saves what was changed', () => {
    const form = create(danish);
    let saved: CourseFormValue | undefined;
    form.save.subscribe((value) => (saved = value));

    form.moveUp(1);
    form.dailyNewLimit = 10;
    form.submit();

    expect(saved).toEqual({ languageCode: 'da', knownLanguages: ['uk', 'en'], dailyNewLimit: 10 });
  });

  it('a new course offers only languages not learned yet, and never explains one in itself', () => {
    const form = create(null);

    expect(form.learnableLanguages().map((l) => l.code)).toEqual(['en', 'uk']);
    expect(form.canSave()).toBe(false);

    form.addKnown('en');
    form.addKnown('uk');
    form.setLanguage('en'); // can't be learned and known at once

    expect(form.knownLanguages()).toEqual(['uk']);
    expect(form.addableLanguages().map((l) => l.code)).toEqual(['da']);
    expect(form.canSave()).toBe(true);
  });
});

describe('SettingsComponent — languages', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(), provideHttpClientTesting(), provideRouter([]),
        { provide: ConfirmService, useValue: { ask: async () => true } },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    TestBed.inject(AuthService).settings.set({
      courses: [danish], maxIntervalDays: 36500, desiredRetention: 0.9, fsrsWeights: null,
    });
  });

  afterEach(() => http.verify());

  function create() {
    const fixture = TestBed.createComponent(SettingsComponent);
    fixture.detectChanges();
    http.expectOne('/api/languages').flush(languages);
    return fixture.componentInstance;
  }

  it('adds a language and keeps the list the server answers with', async () => {
    const page = create();
    page.adding.set(true);

    const done = page.addCourse({ languageCode: 'en', knownLanguages: ['uk'], dailyNewLimit: 5 });
    const request = http.expectOne({ url: '/api/courses', method: 'POST' });
    expect(request.request.body).toEqual({ languageCode: 'en', knownLanguages: ['uk'], dailyNewLimit: 5 });
    request.flush([danish, english]);
    await done;

    expect(TestBed.inject(CourseService).courses().map((c) => c.languageCode)).toEqual(['da', 'en']);
    expect(page.adding()).toBe(false);
    expect(page.busy()).toBe(false);
  });

  it('moving a language up sends the new order', async () => {
    TestBed.inject(CourseService).setCourses([danish, english]);
    const page = create();

    const done = page.moveUp(1);
    const request = http.expectOne({ url: '/api/courses/order', method: 'PUT' });
    expect(request.request.body).toEqual({ languageCodes: ['en', 'da'] });
    request.flush([english, danish]);
    await done;

    expect(TestBed.inject(CourseService).primary()?.languageCode).toBe('en');
  });

  it('unlocks the buttons again when a change fails', async () => {
    TestBed.inject(CourseService).setCourses([danish, english]);
    const page = create();

    const done = page.remove(english);
    await Promise.resolve(); // the confirmation resolves first
    http.expectOne({ url: '/api/courses/en', method: 'DELETE' })
      .flush({ title: 'nope' }, { status: 500, statusText: 'Server Error' });
    await done;

    expect(page.busy()).toBe(false);
    expect(TestBed.inject(CourseService).courses()).toHaveLength(2);
  });
});
