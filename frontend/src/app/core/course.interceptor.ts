import { HttpErrorResponse, HttpInterceptorFn, HttpRequest } from '@angular/common/http';
import { inject } from '@angular/core';
import { CanActivateChildFn, Router } from '@angular/router';
import { catchError, from, switchMap, throwError } from 'rxjs';
import { COURSE_HEADER, UNKNOWN_COURSE_PROBLEM } from './api.types';
import { CourseService } from './course.service';

/**
 * Adds this tab's course to every API call, the way the auth interceptor adds the token. A call
 * that already names a course (another course's counts, an edited word's lookup) keeps it.
 *
 * If the server no longer knows the course (it was removed in another tab or on another device),
 * the course list is loaded again, so this tab falls back to the primary course, and the call is
 * tried once more.
 */
export const courseInterceptor: HttpInterceptorFn = (request, next) => {
  const courses = inject(CourseService);
  const code = courses.activeCode();
  if (!code || !request.url.startsWith('/api/') || request.headers.has(COURSE_HEADER)) {
    return next(request);
  }
  return next(withCourse(request, code)).pipe(
    catchError((error: unknown) => {
      if (!isUnknownCourse(error)) return throwError(() => error);
      // from(promise) bridges the async reload into the rxjs pipeline.
      return from(courses.reload()).pipe(
        switchMap(() => {
          const now = courses.activeCode();
          return now && now !== code ? next(withCourse(request, now)) : throwError(() => error);
        }),
      );
    }),
  );
};

function withCourse(request: HttpRequest<unknown>, code: string): HttpRequest<unknown> {
  // [COURSE_HEADER] in brackets: the key is the constant's value, not the word "COURSE_HEADER".
  return request.clone({ setHeaders: { [COURSE_HEADER]: code } });
}

function isUnknownCourse(error: unknown): boolean {
  return error instanceof HttpErrorResponse && error.status === 400
    && error.error?.type === UNKNOWN_COURSE_PROBLEM;
}

/**
 * `?lang=xx` on a signed-in page switches this tab to that course before the page loads, then
 * drops the parameter: links from outside the app (and the home page's Learn cards) can name
 * their course. An unknown code is ignored. Runs as a guard because guards run before the page's
 * component is created, so the page loads its data in the right course. A guard only runs when
 * the page changes, so a link to the page already open is ignored.
 */
export const courseFromUrlGuard: CanActivateChildFn = (_route, state) => {
  const router = inject(Router);
  const url = router.parseUrl(state.url);
  const code = url.queryParams['lang'];
  if (typeof code !== 'string') return true;

  inject(CourseService).select(code.toLowerCase());
  delete url.queryParams['lang'];
  return url; // returning a URL redirects there: the same page without ?lang=
};
