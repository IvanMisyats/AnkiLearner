import { checkAnswer, editDistance, normalizeAnswer } from './answer-check';

describe('checkAnswer', () => {
  const aftalen = {
    answer: 'aftalen',
    accepted: [],
    forms: ['en aftale', 'aftale', 'aftalen', 'aftaler', 'aftalerne'],
  };

  it('accepts the answer, ignoring case, spaces and punctuation around it', () => {
    for (const typed of ['aftalen', 'Aftalen', '  aftalen. ', '"aftalen"!']) {
      expect(checkAnswer(typed, aftalen, false)).toEqual({ result: 'correct', grade: 'Good' });
    }
  });

  it('accepts another accepted answer', () => {
    const sentence = { answer: 'mødes', accepted: ['ses'], forms: [] };
    expect(checkAnswer('ses', sentence, false).result).toBe('correct');
  });

  it('accepts a multi-word answer with extra spaces', () => {
    const sentence = { answer: 'kommer an på', accepted: [], forms: [] };
    expect(checkAnswer('kommer  an   på', sentence, false).result).toBe('correct');
  });

  it('treats an accented letter typed two ways as the same', () => {
    const composed = 'blå';
    const decomposed = 'blå'; // "a" + combining ring above
    expect(checkAnswer(decomposed, { answer: composed, accepted: [], forms: [] }, false).result)
      .toBe('correct');
  });

  it('calls another form of the word a wrong form, even when it is one letter off', () => {
    // "aftaler" is one edit from "aftalen": without the forms list it would pass as a slip.
    expect(checkAnswer('aftaler', aftalen, false)).toEqual({ result: 'wrongForm', grade: 'Again' });
    expect(checkAnswer('aftale', aftalen, false).result).toBe('wrongForm');
    expect(checkAnswer('en aftale', aftalen, false).result).toBe('wrongForm');
  });

  it('lets a one-letter slip pass as almost', () => {
    expect(checkAnswer('aftalem', aftalen, false)).toEqual({ result: 'almost', grade: 'Good' });
    expect(checkAnswer('aftlaen', aftalen, false).result).toBe('almost'); // two neighbours swapped
    expect(checkAnswer('aftaalen', aftalen, false).result).toBe('almost'); // one letter extra
  });

  it('allows no slip in a short answer', () => {
    expect(checkAnswer('gil', { answer: 'gik', accepted: [], forms: [] }, false).result).toBe('wrong');
  });

  it('marks two slips, another word or nothing as wrong', () => {
    expect(checkAnswer('aftlaem', aftalen, false)).toEqual({ result: 'wrong', grade: 'Again' });
    expect(checkAnswer('kontrakt', aftalen, false).result).toBe('wrong');
    expect(checkAnswer('', aftalen, false).result).toBe('wrong');
    expect(checkAnswer(' . ', aftalen, false).result).toBe('wrong');
  });

  it('grades Again after the hint, however good the answer', () => {
    expect(checkAnswer('aftalen', aftalen, true)).toEqual({ result: 'correct', grade: 'Again' });
    expect(checkAnswer('aftalem', aftalen, true).grade).toBe('Again');
  });
});

describe('normalizeAnswer', () => {
  it('keeps punctuation inside the answer', () => {
    expect(normalizeAnswer('«Nej, ellers tak!»')).toBe('nej, ellers tak');
    expect(normalizeAnswer('-lyse-')).toBe('lyse');
  });
});

describe('editDistance', () => {
  it('counts inserts, deletes, replacements and swaps', () => {
    expect(editDistance('aftale', 'aftale')).toBe(0);
    expect(editDistance('aftale', 'aftalen')).toBe(1);
    expect(editDistance('aftalen', 'aftale')).toBe(1);
    expect(editDistance('aftalen', 'aftaler')).toBe(1);
    expect(editDistance('ab', 'ba')).toBe(1);
    expect(editDistance('', 'abc')).toBe(3);
    expect(editDistance('kat', 'hund')).toBe(4);
  });
});
