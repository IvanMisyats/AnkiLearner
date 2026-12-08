import { ContextCardDto, ReviewGrade } from '../../core/api.types';

/**
 * Checks a typed In context answer (spec §3.9). Pure functions, no Angular: easy to test.
 *
 * - correct:   the answer, or another accepted answer
 * - wrongForm: another form of the same word ("aftaler" where "aftalen" was needed)
 * - almost:    one letter off (a slip), but not another known form
 * - wrong:     anything else, an empty answer included
 *
 * Known forms are checked before "almost": Danish forms are often one letter apart, and a wrong
 * form must not pass as a slip.
 */
export type AnswerResult = 'correct' | 'almost' | 'wrongForm' | 'wrong';

export interface AnswerCheck {
  result: AnswerResult;
  /** The app grades: Good when the answer is right or a slip and no hint was used, else Again. */
  grade: ReviewGrade;
}

/** The fields of a sentence that the check needs (TypeScript's Pick = a subset of a type). */
export type CheckedSentence = Pick<ContextCardDto, 'answer' | 'accepted' | 'forms'>;

export function checkAnswer(typed: string, sentence: CheckedSentence, usedHint: boolean): AnswerCheck {
  const answer = normalizeAnswer(typed);
  const right = [sentence.answer, ...sentence.accepted].map(normalizeAnswer);

  let result: AnswerResult = 'wrong';
  if (answer.length > 0) {
    if (right.includes(answer)) result = 'correct';
    else if (sentence.forms.map(normalizeAnswer).includes(answer)) result = 'wrongForm';
    else if (right.some((r) => r.length >= 4 && editDistance(answer, r) <= 1)) result = 'almost';
  }

  const passed = (result === 'correct' || result === 'almost') && !usedHint;
  return { result, grade: passed ? 'Good' : 'Again' };
}

/**
 * The form answers are compared in: Unicode-normalized (so "å" typed two ways is equal), lower
 * case, spaces collapsed, punctuation at either end dropped ("Aftalen." → "aftalen").
 * The `u` flag lets the regex use Unicode classes: \p{P} is any punctuation character.
 */
export function normalizeAnswer(text: string): string {
  return text
    .normalize('NFC')
    .toLowerCase()
    .replace(/\s+/g, ' ')
    .replace(/^[\p{P}\s]+|[\p{P}\s]+$/gu, '');
}

/**
 * Edits needed to turn `a` into `b`: insert, delete or replace a letter, or swap two neighbours
 * (Damerau–Levenshtein, "optimal string alignment" variant). Classic dynamic programming:
 * d[i][j] = edits between the first i letters of a and the first j letters of b.
 */
export function editDistance(a: string, b: string): number {
  const d: number[][] = Array.from({ length: a.length + 1 }, (_, i) =>
    Array.from({ length: b.length + 1 }, (_, j) => (i === 0 ? j : j === 0 ? i : 0)),
  );
  for (let i = 1; i <= a.length; i++) {
    for (let j = 1; j <= b.length; j++) {
      const cost = a[i - 1] === b[j - 1] ? 0 : 1;
      d[i][j] = Math.min(d[i - 1][j] + 1, d[i][j - 1] + 1, d[i - 1][j - 1] + cost);
      if (i > 1 && j > 1 && a[i - 1] === b[j - 2] && a[i - 2] === b[j - 1]) {
        d[i][j] = Math.min(d[i][j], d[i - 2][j - 2] + 1);
      }
    }
  }
  return d[a.length][b.length];
}
