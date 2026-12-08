namespace AnkiLearner.Core.Abstractions;

/// <summary>One word sent to the AI for In context sentences, all plain text.
/// <paramref name="Key"/> ties the answer back to the word.</summary>
public record ContextWordInput(int Key, string Term, string PartOfSpeech, string Gender, string Meanings);

/// <summary>The AI's raw answer for one word, before <see cref="ContextSentenceShaper"/>.</summary>
public record RawContextWord(int Key, bool Suitable, List<string> Forms, List<RawContextSentence> Sentences);

/// <summary>One raw sentence: <paramref name="Answer"/> is the gap as it stands in
/// <paramref name="Sentence"/>.</summary>
public record RawContextSentence(
    string Sentence, string Answer, List<string> Accepted, string Form, string Translation);
