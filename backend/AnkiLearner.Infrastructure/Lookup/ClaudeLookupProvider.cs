using System.Text.Json;
using AnkiLearner.Core;
using AnkiLearner.Core.Abstractions;
using Anthropic;
using Anthropic.Models.Messages;
using Microsoft.Extensions.Options;

namespace AnkiLearner.Infrastructure.Lookup;

/// <summary>
/// Word lookup, Translate, Improve and In context sentences via the Claude API with structured
/// outputs (spec FR-P2, §3.8, FR-W8, §3.9). The prompts and JSON schemas are generalized to any
/// target language and set of known languages; the lookup was ported from the DanishLearner POC's
/// WordLookupService. Lookup, Translate and Improve share one card schema and one citation-form
/// rule, so every way of adding or fixing a word saves it alike.
/// </summary>
public class ClaudeLookupProvider : IWordLookupProvider
{
    private readonly AnthropicOptions _options;
    private readonly AnthropicClient? _client;

    public ClaudeLookupProvider(IOptions<AnthropicOptions> options)
    {
        _options = options.Value;
        if (!string.IsNullOrWhiteSpace(_options.ApiKey))
            // One retry; both attempts stay inside the TimeoutSeconds cap (see CreateAsync).
            _client = new AnthropicClient { ApiKey = _options.ApiKey, MaxRetries = 1 };
    }

    public string Name => $"Claude ({_options.Model})";

    public bool IsAvailable => _client is not null;

    public async Task<WordLookupResult> LookupAsync(
        string term, string targetLanguage, IReadOnlyList<string> knownLanguages, CancellationToken ct)
    {
        var json = await CreateAsync(
            BuildSystemPrompt(targetLanguage, knownLanguages),
            BuildSchema(knownLanguages),
            term.Trim(),
            ct);
        return ParseResult(json, knownLanguages);
    }

    public async Task<TranslateResult> TranslateAsync(
        string text, string? sourceLanguage, string targetLanguage, IReadOnlyList<string> knownLanguages,
        CancellationToken ct)
    {
        var json = await CreateAsync(
            BuildTranslateSystemPrompt(targetLanguage, knownLanguages),
            BuildTranslateSchema(targetLanguage, knownLanguages),
            BuildTranslateUserMessage(text, sourceLanguage),
            ct);
        return ParseTranslateResult(json, text, targetLanguage, knownLanguages);
    }

    public async Task<List<TranslateCard>> ImproveAsync(
        ImproveInput word, string targetLanguage, IReadOnlyList<string> knownLanguages, CancellationToken ct)
    {
        var json = await CreateAsync(
            BuildImproveSystemPrompt(targetLanguage, knownLanguages),
            BuildImproveSchema(knownLanguages),
            BuildImproveUserMessage(word),
            ct);
        return ParseImproveResult(json, knownLanguages);
    }

    public async Task<List<RawContextWord>> GenerateContextSentencesAsync(
        IReadOnlyList<ContextWordInput> words, string targetLanguage, string translationLanguage, CancellationToken ct)
    {
        var json = await CreateAsync(
            BuildContextSystemPrompt(targetLanguage, translationLanguage),
            BuildContextSchema(),
            BuildContextUserMessage(words),
            ct,
            // Its own model and effort: quality first, as learners take the sentences as correct.
            model: _options.SentenceModel,
            effort: _options.SentenceEffort,
            // A batch of words with all their forms is the longest answer the app asks for, and
            // nobody waits on it: higher ceilings cost nothing when they aren't used.
            maxTokens: Math.Max(_options.MaxTokens, ContextMaxTokens),
            timeoutSeconds: Math.Max(_options.TimeoutSeconds, ContextTimeoutSeconds));
        return ParseContextResult(json);
    }

    /// <summary>Output ceiling for <see cref="GenerateContextSentencesAsync"/>, thinking included.
    /// At 4096 a batch of four adjectives ran out once on Haiku; Opus at medium effort uses
    /// ~1,000–2,600.</summary>
    public const int ContextMaxTokens = 8192;

    /// <summary>Time limit for <see cref="GenerateContextSentencesAsync"/>: it runs in the
    /// background; a batch took 8–22 s on Opus at medium or high effort (the first call also
    /// compiles the schema).</summary>
    public const int ContextTimeoutSeconds = 60;

    /// <summary>One structured-output call; returns the JSON text. The exceptions this class throws
    /// never contain the user's text or the model's output; an SDK exception may carry the API's
    /// error body. Model, effort and ceilings default to the configured ones.</summary>
    private async Task<string> CreateAsync(
        string system, Dictionary<string, JsonElement> schema, string userMessage, CancellationToken ct,
        string? model = null, string? effort = null, int? maxTokens = null, int? timeoutSeconds = null)
    {
        if (_client is null)
            throw new InvalidOperationException("AI lookup is not configured (Anthropic:ApiKey is missing).");

        var response = await WithTimeoutAsync(
            token => _client.Messages.Create(new MessageCreateParams
            {
                Model = model ?? _options.Model,
                MaxTokens = maxTokens ?? _options.MaxTokens,
                System = system,
                OutputConfig = BuildOutputConfig(schema, effort ?? _options.Effort),
                Messages = [new() { Role = Role.User, Content = userMessage }],
            }, cancellationToken: token),
            TimeSpan.FromSeconds(Math.Max(1, timeoutSeconds ?? _options.TimeoutSeconds)),
            ct);

        EnsureCompleted(response.StopReason?.Raw(), response.Usage.OutputTokens);

        // Thinking models (claude-haiku-5-5) also return thinking blocks; the answer is the text block.
        var json = response.Content
            .Select(b => b.Value)
            .OfType<TextBlock>()
            .Select(t => t.Text)
            .FirstOrDefault();

        if (string.IsNullOrWhiteSpace(json))
            throw new ProviderAnswerException("The AI provider returned an empty response.");
        return json;
    }

    /// <summary>Structured output, plus the configured effort unless it is blank or "default".
    /// The raw string goes through as-is, so effort levels newer than this SDK still work.</summary>
    public static OutputConfig BuildOutputConfig(Dictionary<string, JsonElement> schema, string? effort) =>
        string.IsNullOrWhiteSpace(effort) || effort.Trim().Equals("default", StringComparison.OrdinalIgnoreCase)
            ? new OutputConfig { Format = new JsonOutputFormat { Schema = schema } }
            : new OutputConfig { Format = new JsonOutputFormat { Schema = schema }, Effort = effort.Trim().ToLowerInvariant() };

    /// <summary>Runs <paramref name="call"/> under a total time limit (retries included). Running
    /// out of time is a provider failure (<see cref="TimeoutException"/>); a cancellation of the
    /// caller's own <paramref name="ct"/> still surfaces as <see cref="OperationCanceledException"/>.</summary>
    public static async Task<T> WithTimeoutAsync<T>(
        Func<CancellationToken, Task<T>> call, TimeSpan timeout, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        try
        {
            return await call(cts.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException($"The AI provider did not answer within {timeout.TotalSeconds:0} s.");
        }
    }

    /// <summary>A truncated or refused answer is not usable JSON: fail it explicitly (→ 502).</summary>
    public static void EnsureCompleted(string? stopReason, long outputTokens)
    {
        if (stopReason is "max_tokens" or "refusal")
            throw new ProviderAnswerException(
                $"The AI provider stopped early (stop reason: {stopReason}, {outputTokens} output tokens).");
    }

    // ---------- Prompts ----------

    /// <summary>The headword rule shared by lookup and Translate (spec FR-W2, FR-T3). Languages
    /// with a particle table in <see cref="TermNormalizer"/> (Danish) save nouns with their article
    /// and verbs with the infinitive marker, which duplicate matching then ignores; every other
    /// language keeps the plain lemma.</summary>
    public static string CitationFormRule(string targetLanguage)
    {
        if (!TermNormalizer.HasParticles(targetLanguage))
            return "term: the lemma (base/dictionary form)";
        if (OnlyVerbsTakeParticle(targetLanguage))
            return """term: the dictionary citation form — every verb with "to", also when the input has none ("adapt" → "to adapt", "give up" → "to give up"); nouns and every other word as the bare lemma, with no article ("record", "agreement")""";

        var examples = targetLanguage == "da" ? """ (Danish: "en aftale", "et minde", "at spise")""" : "";
        return $"term: the dictionary citation form — nouns with their indefinite article and verbs with the infinitive marker{examples}";
    }

    /// <summary>English cards put "to" on verbs, and no article on nouns: an English article
    /// carries no gender, so it would only add noise. Other particle languages (Danish) mark both.</summary>
    private static bool OnlyVerbsTakeParticle(string targetLanguage) => targetLanguage == "en";

    /// <summary>Languages without grammatical gender: their nouns get an empty gender, not an
    /// article ("a/an") passed off as one.</summary>
    private static readonly HashSet<string> NoGrammaticalGender =
        ["en", "et", "fi", "hu", "id", "ja", "ko", "th", "tr", "vi", "zh"];

    /// <summary>The pronunciation the IPA follows, for languages with more than one standard.
    /// The app's speech voice prefers the same one (speech.service.ts).</summary>
    private static readonly Dictionary<string, string> IpaVariant = new() { ["en"] = "British (RP)" };

    /// <summary>The card fields both prompts describe the same way.</summary>
    private static string HeadwordFields(string targetLanguage)
    {
        var target = LanguageCatalog.DisplayName(targetLanguage);
        var ipaOf = OnlyVerbsTakeParticle(targetLanguage)
            ? $"""the {target} term without "to" (for "to record": [rɪˈkɔːd])"""
            : TermNormalizer.HasParticles(targetLanguage)
                ? $"the {target} word itself (no article or infinitive marker)"
                : $"the {target} term";
        // Danish examples only where they are true.
        var danish = targetLanguage == "da";
        var ipaExample = danish ? ", e.g. [ˈhunˀ]" : ", in square brackets";
        var ipaVariant = IpaVariant.TryGetValue(targetLanguage, out var variant) ? $" in {variant} pronunciation" : "";
        var genderExample = danish ? """ (for example "en" or "et")""" : "";
        var gender = NoGrammaticalGender.Contains(targetLanguage)
            ? $"always an empty string: {target} has no grammatical gender"
            : $"for nouns, the article or gender marker used in {target}{genderExample}; otherwise an empty string";

        return $"""
            - {CitationFormRule(targetLanguage)}
            - transcription: IPA phonetic transcription of {ipaOf}{ipaVariant}{ipaExample}
            - part_of_speech: e.g. noun, verb, adjective, adverb, preposition, expression
            - gender: {gender}
            """;
    }

    /// <summary>Builds the dictionary-style system prompt for the given language pair(s).</summary>
    public static string BuildSystemPrompt(string targetLanguage, IReadOnlyList<string> knownLanguages)
    {
        var target = LanguageCatalog.DisplayName(targetLanguage);
        var known = string.Join(", ", knownLanguages.Select(LanguageCatalog.DisplayName));
        var codes = string.Join(", ", knownLanguages);

        return $"""
            You are a {target} dictionary for a learner who knows: {known}.
            Given a word or phrase in {target}, return:
            {HeadwordFields(targetLanguage)}
            - meanings: for each language code ({codes}), up to 4 distinct meanings in that language, ordered by frequency, each a single word or short phrase (no full sentences)
            - example: one natural, short example sentence in {target} using the term
            - example_translations: that example sentence translated into each language ({codes})
            Be accurate and concise. If the input is not a valid {target} word, return your best guess.
            """;
    }

    /// <summary>System prompt for Translate. Kept compact: on Haiku, output length is latency.</summary>
    public static string BuildTranslateSystemPrompt(string targetLanguage, IReadOnlyList<string> knownLanguages)
    {
        var target = LanguageCatalog.DisplayName(targetLanguage);
        var known = string.Join(", ", knownLanguages.Select(LanguageCatalog.DisplayName));
        var knownCodes = string.Join(", ", knownLanguages);
        var allCodes = string.Join(", ", knownLanguages.Prepend(targetLanguage));
        var codeList = string.Join(", ", knownLanguages.Prepend(targetLanguage)
            .Select(c => $"{c} ({LanguageCatalog.DisplayName(c)})"));
        var firstKnown = LanguageCatalog.DisplayName(knownLanguages.FirstOrDefault() ?? "en");
        var other = TranslateShaper.OtherLanguage;
        // Danish examples only where they are true.
        var danish = targetLanguage == "da";
        var ambiguousExample = danish ? """ (like "gift" or "barn")""" : "";
        var homographExample = targetLanguage switch
        {
            "da" => """ (like "gift" and "en gift")""",
            "en" => """ (like "record" and "to record")""",
            _ => "",
        };

        return $"""
            You are a {target} dictionary and translator for a learner who knows: {known}.
            The user sends a word, phrase or sentence. Return:
            - source_language: the input's language, one of {codeList}; "{other}" if it is none of them — then every input_translations value is "" and cards is empty. A word that exists in several of these languages{ambiguousExample}: prefer {target}. If the message states the source language, use it.
            - input_kind: "word"; "phrase" (a multi-word expression, not a full sentence); or "sentence"
            - input_translations: the whole input in each language ({allCodes}); "" for the source language
            - cards: {target} entries worth learning, usually 1-3, at most {TranslateShaper.MaxCards}. One card per citation form, listing all its senses in meanings; separate cards only when the citation forms differ{homographExample}.
              - a {target} word: its entry
              - a word or phrase in another language: its {target} equivalents, most common first, each note saying how it differs
              - a {target} phrase or any sentence: the words and expressions worth learning from the {target} text (the input or its {target} translation); skip trivial function words; keep idioms and fixed expressions whole
            Each card:
            {HeadwordFields(targetLanguage)}
            - meanings: for each language code ({knownCodes}), up to 3 short meanings in that language, most common first
            - example: one short, natural {target} sentence using the term; "" when input_kind is "sentence"
            - example_translations: the example in each language ({knownCodes}); "" when example is ""
            - note: one short sentence in {firstKnown} on usage or how it differs from the alternatives; "" if nothing useful
            Be accurate and concise.
            """;
    }

    /// <summary>System prompt for Improve (spec FR-W8): rewrite one existing, often messy word.
    /// The word itself comes as JSON in the user turn (<see cref="BuildImproveUserMessage"/>).</summary>
    public static string BuildImproveSystemPrompt(string targetLanguage, IReadOnlyList<string> knownLanguages)
    {
        var target = LanguageCatalog.DisplayName(targetLanguage);
        var known = string.Join(", ", knownLanguages.Select(LanguageCatalog.DisplayName));
        var codes = string.Join(", ", knownLanguages);
        var firstKnown = LanguageCatalog.DisplayName(knownLanguages.FirstOrDefault() ?? "en");
        var particles = TermNormalizer.HasParticles(targetLanguage);
        var verbsOnly = OnlyVerbsTakeParticle(targetLanguage);
        var missingParticle = !particles ? ""
            : verbsOnly ? """a verb without "to" or a noun with an article, """
            : "a noun without its article or a verb without its infinitive marker, ";
        var fixableForm = !particles ? "base form, capitalization"
            : verbsOnly ? "\"to\" on verbs, no article on nouns, capitalization"
            : "article, infinitive marker, capitalization";
        // Danish (or English) examples only where they are true.
        var homographExample = targetLanguage switch
        {
            "da" => """ (like "sund", healthy, and "et sund", a strait)""",
            "en" => """ (like "record", a noun, and "to record", a verb)""",
            _ => "",
        };

        return $"""
            You are a {target} dictionary editor for a learner who knows: {known}.
            The user sends one of their {target} flashcards as JSON. It is often incomplete or messy, typically imported from an old flashcard deck: {missingParticle}a transcription or an example sentence inside the term, a translation in the wrong language's field, vague or mixed-up translations, empty fields.
            Return cards: complete, clean dictionary entries for what the flashcard teaches.
            - The first card is the flashcard's own entry. Its term is the flashcard's term in citation form: fix only its form ({fixableForm}), drop stray content and complete an expression that is cut short. Never swap in a different word or phrase, even one you find more common: say so in the note instead. Use the existing translations to tell which word is meant, and keep those that are right.
            - Add another card only if the flashcard mixes up words with different citation forms{homographExample}: one card per citation form, at most {WordImprover.MaxCards} cards. Senses of one citation form stay together in one card. Most flashcards need exactly one card.
            - A phrase or expression stays one card, whole: never split it into its words.
            Each card:
            {HeadwordFields(targetLanguage)}
            - meanings: for each language code ({codes}), up to 4 distinct meanings in that language covering the main senses, most common first, each a single word or short phrase (no full sentences)
            - example: one short, natural {target} sentence using the term
            - example_translations: the example in each language ({codes})
            - note: one short usage tip in {firstKnown} about the word itself (how it is used, or how it differs from a similar word). It is saved on the word, so never mention the flashcard, its old content or these instructions. "" if nothing useful
            Be accurate and concise.
            """;
    }

    /// <summary>System prompt for In context sentences (spec §3.9). The words come as a JSON array
    /// in the user turn (<see cref="BuildContextUserMessage"/>).</summary>
    public static string BuildContextSystemPrompt(string targetLanguage, string translationLanguage)
    {
        var target = LanguageCatalog.DisplayName(targetLanguage);
        var reads = LanguageCatalog.DisplayName(translationLanguage);
        // Danish examples only where they are true.
        var danish = targetLanguage == "da";
        var formsExample = targetLanguage switch
        {
            "da" => """ (Danish: "en aftale" → aftale, aftalen, aftaler, aftalerne; "at vaske" → vaske, vasker, vaskede, vasket, vask, vaskes; "at gå" → gå, går, gik, gået; "stor" → stor, stort, store, større, størst, største)""",
            "en" => """ (English: "to record" → record, records, recorded, recording; "to give up" → give up, gives up, gave up, given up, giving up; "mouse" → mouse, mice; "big" → big, bigger, biggest)""",
            _ => "",
        };
        var wordPartExample = danish ? """ (like "lyse-")""" : "";
        var splitExample = targetLanguage switch
        {
            "da" => """ (Danish: in "Hun tog sin bror med", the answer for "at tage med" is "tog")""",
            "en" => """ (English: in "She gave it up", the answer for "to give up" is "gave")""",
            _ => "",
        };

        return $"""
            You write fill-in-the-gap exercises in {target} for an intermediate learner who reads {reads}.
            The user sends {target} words as a JSON array; each has a key, its term (citation form), part_of_speech, gender and meanings.
            The learner sees one of your sentences with the word left out, plus your translation of the whole sentence, and types the missing word in the form the sentence needs.
            For each word return:
            - key: the word's key
            - suitable: false only if the term is a whole sentence, a prefix, suffix or other word part{wordPartExample}, or not a real {target} word or expression; then forms and sentences are empty
            - forms: every form of the word, lower case, without articles{formsExample}
            - sentences: {ContextSentenceShaper.MaxSentences} different sentences. If the word inflects, each sentence uses a different form, preferably not the citation form, but only forms that are common for this word: never force a rare form (such as the plural of an abstract noun), reuse a common one instead
            Each sentence:
            - sentence: a natural, everyday, modern {target} sentence of 6-14 words that uses this word in the meaning given, never a different word that looks alike
            - answer: the word exactly as it is written in the sentence, in the form the sentence needs: one word, or for a multi-word expression the words of it that stand together (at most {ContextSentenceShaper.MaxAnswerWords}). Never include an article that is not part of the expression. If the expression is split in the sentence, the answer is only its verb{splitExample}. The answer appears only once in the sentence.
            - accepted: other answers that fit the gap equally well, such as another correct form; usually empty
            - form: a short English label for the answer's form, such as "definite singular" or "past tense"
            - translation: the whole sentence in natural {reads}
            Write each sentence and its translation so that a learner who reads both can work out which word is missing and which form it takes.
            Check every sentence before you answer: it is grammatical, with no word missing, and the answer is the correct form and spelling. Correct grammar and spelling matter more than variety.
            """;
    }

    /// <summary>The user turn for In context: the words as a JSON array.</summary>
    public static string BuildContextUserMessage(IReadOnlyList<ContextWordInput> words) =>
        JsonSerializer.Serialize(words.Select(w => new Dictionary<string, object>
        {
            ["key"] = w.Key,
            ["term"] = w.Term,
            ["part_of_speech"] = w.PartOfSpeech,
            ["gender"] = w.Gender,
            ["meanings"] = w.Meanings,
        }), PromptJson);

    // Keeps "ø" and Cyrillic readable (and cheaper in tokens) instead of \u escapes. The output
    // goes to the model, never into HTML.
    private static readonly JsonSerializerOptions PromptJson =
        new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>The user turn for Improve: the word as a JSON object, every field present.</summary>
    public static string BuildImproveUserMessage(ImproveInput word) =>
        JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["term"] = word.Term,
            ["transcription"] = word.Transcription,
            ["part_of_speech"] = word.PartOfSpeech,
            ["gender"] = word.Gender,
            ["translations"] = word.Translations,
            ["example"] = word.Example,
            ["example_translations"] = word.ExampleTranslations,
            ["notes"] = word.Notes,
        }, PromptJson);

    /// <summary>The user turn. A chosen source language goes here rather than into the schema,
    /// so every request of a user shares one schema (each new schema has a compile cost).</summary>
    public static string BuildTranslateUserMessage(string text, string? sourceLanguage) =>
        string.IsNullOrEmpty(sourceLanguage)
            ? text
            : $"Source language: {sourceLanguage} ({LanguageCatalog.DisplayName(sourceLanguage)}), set by the user — do not detect.\n{text}";

    // ---------- Schemas ----------

    /// <summary>JSON schema for the lookup: one card, with one entry per known language.</summary>
    public static Dictionary<string, JsonElement> BuildSchema(IReadOnlyList<string> knownLanguages) =>
        ToSchema(CardSchema(knownLanguages, withNote: false));

    /// <summary>JSON schema for Translate. Depends only on the user's languages, so it is
    /// identical for all of a user's requests.</summary>
    public static Dictionary<string, JsonElement> BuildTranslateSchema(
        string targetLanguage, IReadOnlyList<string> knownLanguages)
    {
        var languages = knownLanguages.Prepend(targetLanguage).Distinct().ToList();
        return ToSchema(ObjectSchema(new Dictionary<string, object>
        {
            ["source_language"] = new { type = "string", @enum = languages.Append(TranslateShaper.OtherLanguage) },
            ["input_kind"] = new { type = "string", @enum = new[] { "word", "phrase", "sentence" } },
            ["input_translations"] = ObjectSchema(languages.ToDictionary(c => c, object (_) => StringSchema)),
            ["cards"] = new { type = "array", items = CardSchema(knownLanguages, withNote: true) },
        }));
    }

    /// <summary>JSON schema for Improve: a list of cards (the cap lives in the prompt and in
    /// <see cref="TranslateShaper.CleanCards"/>; the schema cannot express it).</summary>
    public static Dictionary<string, JsonElement> BuildImproveSchema(IReadOnlyList<string> knownLanguages) =>
        ToSchema(ObjectSchema(new Dictionary<string, object>
        {
            ["cards"] = new { type = "array", items = CardSchema(knownLanguages, withNote: true) },
        }));

    /// <summary>JSON schema for In context sentences. Independent of the user, so it is compiled
    /// once.</summary>
    public static Dictionary<string, JsonElement> BuildContextSchema() =>
        ToSchema(ObjectSchema(new Dictionary<string, object>
        {
            ["words"] = new
            {
                type = "array",
                items = ObjectSchema(new Dictionary<string, object>
                {
                    ["key"] = new { type = "integer" },
                    ["suitable"] = new { type = "boolean" },
                    ["forms"] = new { type = "array", items = StringSchema },
                    ["sentences"] = new
                    {
                        type = "array",
                        items = ObjectSchema(new Dictionary<string, object>
                        {
                            ["sentence"] = StringSchema,
                            ["answer"] = StringSchema,
                            ["accepted"] = new { type = "array", items = StringSchema },
                            ["form"] = StringSchema,
                            ["translation"] = StringSchema,
                        }),
                    },
                }),
            },
        }));

    private static readonly object StringSchema = new { type = "string" };

    private static Dictionary<string, object> CardSchema(IReadOnlyList<string> knownLanguages, bool withNote)
    {
        var properties = new Dictionary<string, object>
        {
            ["term"] = StringSchema,
            ["transcription"] = StringSchema,
            ["part_of_speech"] = StringSchema,
            ["gender"] = StringSchema,
            ["meanings"] = ObjectSchema(knownLanguages.ToDictionary(
                c => c, object (_) => new { type = "array", items = StringSchema })),
            ["example"] = StringSchema,
            ["example_translations"] = ObjectSchema(knownLanguages.ToDictionary(c => c, _ => StringSchema)),
        };
        if (withNote) properties["note"] = StringSchema;
        return ObjectSchema(properties);
    }

    /// <summary>Structured outputs need every object closed and every property required.</summary>
    private static Dictionary<string, object> ObjectSchema(Dictionary<string, object> properties) => new()
    {
        ["type"] = "object",
        ["properties"] = properties,
        ["required"] = properties.Keys.ToArray(),
        ["additionalProperties"] = false,
    };

    private static Dictionary<string, JsonElement> ToSchema(Dictionary<string, object> schema) =>
        JsonSerializer.SerializeToElement(schema).EnumerateObject().ToDictionary(p => p.Name, p => p.Value);

    // ---------- Parsing (tolerant: the model's output is untrusted) ----------

    /// <summary>Maps the model's JSON to the result, tolerating missing language entries.</summary>
    public static WordLookupResult ParseResult(string json, IReadOnlyList<string> knownLanguages)
    {
        using var doc = ParseJson(json);
        var card = ParseCard(RootObject(doc), knownLanguages);
        return new WordLookupResult(
            card.Term, card.Transcription, card.PartOfSpeech, card.Gender,
            card.Meanings, card.Example, card.ExampleTranslations);
    }

    /// <summary>Maps the model's Translate JSON. An unknown or missing source becomes the target
    /// language; an unknown kind becomes Word for <paramref name="text"/> without whitespace,
    /// otherwise Phrase.</summary>
    public static TranslateResult ParseTranslateResult(
        string json, string text, string targetLanguage, IReadOnlyList<string> knownLanguages)
    {
        using var doc = ParseJson(json);
        var root = RootObject(doc);

        var source = GetString(root, "source_language");
        if (source != TranslateShaper.OtherLanguage && source != targetLanguage && !knownLanguages.Contains(source))
            source = targetLanguage;

        var kind = GetString(root, "input_kind") switch
        {
            "word" => InputKind.Word,
            "phrase" => InputKind.Phrase,
            "sentence" => InputKind.Sentence,
            _ => text.Any(char.IsWhiteSpace) ? InputKind.Phrase : InputKind.Word,
        };

        var inputTranslations = Property(root, "input_translations");
        var cards = ParseCards(root, knownLanguages);

        return new TranslateResult(
            source,
            kind,
            knownLanguages.Prepend(targetLanguage).Distinct()
                .ToDictionary(code => code, code => GetString(inputTranslations, code)),
            cards);
    }

    /// <summary>Maps the model's Improve JSON: every object in <c>cards</c>, in order. Missing or
    /// malformed cards → an empty list (the caller treats that as a provider failure).</summary>
    public static List<TranslateCard> ParseImproveResult(string json, IReadOnlyList<string> knownLanguages)
    {
        using var doc = ParseJson(json);
        return ParseCards(RootObject(doc), knownLanguages);
    }

    /// <summary>Maps the model's In context JSON. Entries without an integer key are dropped;
    /// missing fields become empty. Shaping happens in <see cref="ContextSentenceShaper"/>.</summary>
    public static List<RawContextWord> ParseContextResult(string json)
    {
        using var doc = ParseJson(json);
        if (Property(RootObject(doc), "words") is not { ValueKind: JsonValueKind.Array } words) return [];

        return words.EnumerateArray()
            .Where(w => w.ValueKind == JsonValueKind.Object
                && Property(w, "key") is { ValueKind: JsonValueKind.Number } key && key.TryGetInt32(out _))
            .Select(w => new RawContextWord(
                Property(w, "key").GetInt32(),
                Property(w, "suitable").ValueKind == JsonValueKind.True,
                GetStrings(w, "forms"),
                Property(w, "sentences") is { ValueKind: JsonValueKind.Array } sentences
                    ? sentences.EnumerateArray()
                        .Where(s => s.ValueKind == JsonValueKind.Object)
                        .Select(s => new RawContextSentence(
                            GetString(s, "sentence"),
                            GetString(s, "answer"),
                            GetStrings(s, "accepted"),
                            GetString(s, "form"),
                            GetString(s, "translation")))
                        .ToList()
                    : []))
            .ToList();
    }

    private static List<string> GetStrings(JsonElement element, string name) =>
        Property(element, name) is { ValueKind: JsonValueKind.Array } list
            ? list.EnumerateArray()
                .Where(e => e.ValueKind == JsonValueKind.String)
                .Select(e => e.GetString() ?? string.Empty)
                .Where(s => s.Length > 0)
                .ToList()
            : [];

    private static List<TranslateCard> ParseCards(JsonElement root, IReadOnlyList<string> knownLanguages) =>
        Property(root, "cards") is { ValueKind: JsonValueKind.Array } list
            ? list.EnumerateArray()
                .Where(c => c.ValueKind == JsonValueKind.Object)
                .Select(c => ParseCard(c, knownLanguages))
                .ToList()
            : [];

    private static TranslateCard ParseCard(JsonElement card, IReadOnlyList<string> knownLanguages)
    {
        var meaningsElement = Property(card, "meanings");
        var translationsElement = Property(card, "example_translations");

        return new TranslateCard(
            GetString(card, "term"),
            GetString(card, "transcription"),
            GetString(card, "part_of_speech"),
            GetString(card, "gender"),
            knownLanguages.ToDictionary(
                code => code,
                code => Property(meaningsElement, code) is { ValueKind: JsonValueKind.Array } list
                    ? list.EnumerateArray()
                        .Where(e => e.ValueKind == JsonValueKind.String)
                        .Select(e => e.GetString() ?? string.Empty)
                        .Where(s => s.Length > 0)
                        .ToList()
                    : []),
            GetString(card, "example"),
            knownLanguages.ToDictionary(code => code, code => GetString(translationsElement, code)),
            GetString(card, "note"));
    }

    /// <summary>A JsonException message can quote the model's output, which must never reach the
    /// logs: replace it, deliberately without the inner exception.</summary>
    private static JsonDocument ParseJson(string json)
    {
        try
        {
            return JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            throw new ProviderAnswerException("The provider returned malformed JSON.");
        }
    }

    private static JsonElement RootObject(JsonDocument doc) =>
        doc.RootElement.ValueKind == JsonValueKind.Object
            ? doc.RootElement
            : throw new ProviderAnswerException("The AI provider returned JSON that is not an object.");

    /// <summary>The named property, or an Undefined element when absent or not an object.</summary>
    private static JsonElement Property(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) ? value : default;

    private static string GetString(JsonElement element, string name) =>
        Property(element, name) is { ValueKind: JsonValueKind.String } value
            ? value.GetString() ?? string.Empty
            : string.Empty;
}
