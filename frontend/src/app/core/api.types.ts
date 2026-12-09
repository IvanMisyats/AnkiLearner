// TypeScript mirrors of the backend API contracts (backend/AnkiLearner.Api/Contracts).
// Property names are camelCase because ASP.NET Core serializes JSON that way.

/** The request header that names the course a call works in (the server's
 *  CourseService.HeaderName). Without it the server uses the primary course. */
export const COURSE_HEADER = 'X-Learning-Language';

/** The ProblemDetails `type` of a 400 for a course the user doesn't have (anymore). */
export const UNKNOWN_COURSE_PROBLEM = 'unknown-course';

export interface UserDto {
  id: string;
  email: string;
}

/**
 * One language the user learns (a "course"), with the languages its cards are explained in.
 * The first course in a list is the primary one.
 */
export interface CourseDto {
  languageCode: string;
  /** Ordered; the first is the main translation language. Never contains languageCode. */
  knownLanguages: string[];
  /** New words per day per exercise; 0 = unlimited. */
  dailyNewLimit: number;
}

/** POST /api/courses. Without a limit the server uses the secondary-course default (5). */
export interface CreateCourseRequest {
  languageCode: string;
  knownLanguages: string[];
  dailyNewLimit?: number;
}

/** PUT /api/courses/{code}. */
export interface UpdateCourseRequest {
  knownLanguages: string[];
  dailyNewLimit: number;
}

// The server also still sends learningLanguage, knownLanguages and dailyNewLimit (the primary
// course, for old clients). They are left out here so nothing uses them: use `courses`.
export interface SettingsDto {
  /** The user's learning languages, primary first; never empty. */
  courses: CourseDto[];
  /** Ceiling on the SRS interval, in days. */
  maxIntervalDays: number;
  /** FSRS: target chance of remembering a card when it comes due, 0.70–0.97. */
  desiredRetention: number;
  /** The user's own 21 FSRS weights; null = the defaults. On save, [] also means the defaults. */
  fsrsWeights: number[] | null;
}

/** PUT /api/settings: the per-user scheduler settings. The FSRS fields are optional: left out =
 *  unchanged on the server. Languages and limits are per course (CoursesApi). */
export interface UpdateSettingsRequest {
  maxIntervalDays: number;
  desiredRetention?: number;
  /** [] = back to the default weights. */
  fsrsWeights?: number[];
}

export interface AuthResponse {
  accessToken: string;
  user: UserDto;
}

export interface MeResponse {
  user: UserDto;
  settings: SettingsDto;
}

export interface Language {
  code: string;
  name: string;
}

export interface TranslationDto {
  languageCode: string;
  text: string;
  exampleTranslation: string | null;
}

export interface WordDto {
  id: string;
  languageCode: string;
  term: string;
  transcription: string | null;
  partOfSpeech: string | null;
  gender: string | null;
  example: string | null;
  notes: string | null;
  createdAt: string;
  updatedAt: string;
  translations: TranslationDto[];
  tags: string[];
}

export interface SaveWordRequest {
  term: string;
  transcription?: string | null;
  partOfSpeech?: string | null;
  gender?: string | null;
  example?: string | null;
  notes?: string | null;
  translations: TranslationDto[];
  tags: string[];
}

export interface PagedResponse<T> {
  items: T[];
  total: number;
  page: number;
  pageSize: number;
}

/** GET /api/words/incomplete/next: the next word that needs improving, or null. */
export interface NextWordResponse {
  wordId: string | null;
}

export interface DuplicateCheckResponse {
  exists: boolean;
  wordId: string | null;
}

export interface TagDto {
  id: string;
  name: string;
  /** Words of the current course with this tag. */
  count: number;
  /** Words of every course with this tag: what deleting it touches. */
  totalCount: number;
}

export interface LookupStatusResponse {
  available: boolean;
  provider: string;
}

export interface WordLookupResult {
  term: string;
  transcription: string;
  partOfSpeech: string;
  gender: string;
  meanings: Record<string, string[]>;
  example: string;
  exampleTranslations: Record<string, string>;
}

/**
 * How the AI classified the translate input. The backend sends the C# enum's name
 * as a string; in TypeScript a union of string literals plays the role of that enum.
 */
export type InputKind = 'Word' | 'Phrase' | 'Sentence';

/**
 * One suggested learning-language entry from POST /api/translate. All text is plain
 * text from the AI — render it with {{ }} only, and escape it before saving.
 */
export interface TranslateCardDto {
  /** Citation form, e.g. "en hund", "at spise". */
  term: string;
  transcription: string;
  partOfSpeech: string;
  gender: string;
  /** Meanings per known-language code, e.g. { en: ['dog'], uk: ['собака'] }. */
  meanings: Record<string, string[]>;
  example: string;
  /** The example translated into each known language, keyed by language code. */
  exampleTranslations: Record<string, string>;
  /** One sentence in the first known language, e.g. how it differs from a synonym. */
  note: string;
  /** Set when the user's dictionary already holds this entry (leading article ignored). */
  existingWordId: string | null;
}

export interface TranslateResponse {
  /** The detected language code, or the override when one was sent. */
  sourceLanguage: string;
  inputKind: InputKind;
  /** The whole input in every language, keyed by code; the source slot holds the original. */
  inputTranslations: Record<string, string>;
  cards: TranslateCardDto[];
  /** The whole multi-word input as one entry, when no card already is. */
  wholeInput: TranslateCardDto | null;
}

/**
 * POST /api/lookup/improve: the edit form's current content, unsaved edits included.
 * HTML fields go as they are; the server turns them into plain text for the AI.
 */
export interface ImproveRequest {
  term: string;
  transcription: string | null;
  partOfSpeech: string | null;
  gender: string | null;
  example: string | null;
  notes: string | null;
  translations: TranslationDto[];
  /** The word being improved, so its own split-off homograph is not flagged as already saved. */
  excludeWordId: string | null;
}

/**
 * The improved entries. cards[0] is the word's own entry; any further card is another word
 * the old card mixed in (e.g. "et sund", a strait, next to "sund", healthy).
 */
export interface ImproveResponse {
  cards: TranslateCardDto[];
}

export interface ImportPreviewResponse {
  importId: string;
  total: number;
  new: number;
  duplicates: number;
  withProgress: number;
  /** Words already in the dictionary that the file has Anki review history for. */
  existingWithHistory: number;
  skipped: string[];
}

export interface ImportCommitRequest {
  importDuplicates: boolean;
  importProgress: boolean;
  /** Bring each imported card's Anki review history along (FSRS starts from it). */
  importHistory: boolean;
  /** Add no words: only give existing words their Anki review history. */
  historyOnly: boolean;
}

export interface ImportCommitResponse {
  imported: number;
  statesImported: number;
  /** Cards that received Anki review history, and how many reviews that was. */
  historyCards: number;
  historyReviews: number;
}

/** A skill trained per word (Recognise, Produce, In context), each with its own SRS score. */
export type ExerciseType = 'TargetToKnown' | 'KnownToTarget' | 'InContext';
export type ReviewGrade = 'Again' | 'Hard' | 'Good' | 'Easy';

export interface StudyIntervalsDto {
  again: string;
  hard: string;
  good: string;
  easy: string;
}

export interface StudyCardDto {
  word: WordDto;
  prompt: string;
  answer: string;
  isNew: boolean;
  intervals: StudyIntervalsDto;
  /** Only on In context cards. ("?" = the property may be missing, like an optional in C#.) */
  context?: ContextCardDto | null;
}

/**
 * An In context sentence: before + the gap + after. The gap's answer is `answer`; a typed
 * answer in `accepted` is right too, and one in `forms` is the right word in the wrong form.
 * All plain text, never HTML.
 */
export interface ContextCardDto {
  sentenceId: string;
  before: string;
  answer: string;
  after: string;
  accepted: string[];
  forms: string[];
  /** Grammatical label of the answer's form, e.g. "definite singular". */
  form: string;
  /** The whole sentence in the user's first known language: the cue. */
  translation: string;
}

export interface StudyNextResponse {
  card: StudyCardDto | null;
  remaining: number;
}

export interface StudyCountsDto {
  exercise: ExerciseType;
  due: number;
  new: number;
  /** Distinct words reviewed since 00:00 UTC in this direction. */
  reviewedToday: number;
}
