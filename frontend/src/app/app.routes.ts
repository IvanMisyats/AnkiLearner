import { Component } from '@angular/core';
import { Routes } from '@angular/router';
import { authGuard } from './core/auth.guard';
import { courseFromUrlGuard } from './core/course.interceptor';

/** An empty page, passed through for a moment when switching courses (CourseService.switchTo). */
@Component({ template: '' })
class SwitchingComponent {}

export const routes: Routes = [
  {
    path: 'login',
    loadComponent: () => import('./features/auth/login.component').then((m) => m.LoginComponent),
  },
  {
    path: 'register',
    loadComponent: () => import('./features/auth/register.component').then((m) => m.RegisterComponent),
  },
  {
    path: '',
    canActivate: [authGuard],
    // ?lang=xx switches the course before a page loads (course.interceptor.ts).
    canActivateChild: [courseFromUrlGuard],
    children: [
      { path: 'switching', component: SwitchingComponent },
      {
        // Home: the mode selector (Translate or Learn).
        path: '',
        loadComponent: () => import('./features/home/home.component').then((m) => m.HomeComponent),
      },
      {
        // The study dashboard: counts per direction + Start buttons.
        path: 'study',
        loadComponent: () =>
          import('./features/dashboard/dashboard.component').then((m) => m.DashboardComponent),
      },
      {
        path: 'translate',
        loadComponent: () =>
          import('./features/translate/translate.component').then((m) => m.TranslateComponent),
      },
      {
        // In context has its own screen (typed answers); declared before the generic route.
        path: 'study/InContext',
        loadComponent: () =>
          import('./features/study/context-study.component').then((m) => m.ContextStudyComponent),
      },
      {
        path: 'study/:exercise',
        loadComponent: () =>
          import('./features/study/study.component').then((m) => m.StudyComponent),
      },
      {
        path: 'words',
        loadComponent: () =>
          import('./features/words/words-list.component').then((m) => m.WordsListComponent),
      },
      {
        path: 'words/new',
        loadComponent: () =>
          import('./features/words/word-form.component').then((m) => m.WordFormComponent),
      },
      {
        path: 'words/:id/edit',
        loadComponent: () =>
          import('./features/words/word-form.component').then((m) => m.WordFormComponent),
      },
      {
        path: 'import',
        loadComponent: () =>
          import('./features/import/import.component').then((m) => m.ImportComponent),
      },
      {
        path: 'settings',
        loadComponent: () =>
          import('./features/settings/settings.component').then((m) => m.SettingsComponent),
      },
    ],
  },
  { path: '**', redirectTo: '' },
];
