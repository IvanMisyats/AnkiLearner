using AnkiLearner.Core.Abstractions;
using AnkiLearner.Infrastructure.Lookup;

namespace AnkiLearner.Tests.Unit;

/// <summary>The In context prompt, user message and parser of <see cref="ClaudeLookupProvider"/>.</summary>
public class ContextSentencePromptTests
{
    [Fact]
    public void Prompt_NamesBothLanguages_AndTheRules()
    {
        var prompt = ClaudeLookupProvider.BuildContextSystemPrompt("da", "en");

        Assert.Contains("fill-in-the-gap exercises in Danish", prompt);
        Assert.Contains("learner who reads English", prompt);
        Assert.Contains("translation: the whole sentence in natural English", prompt);
        Assert.Contains("never a different word that looks alike", prompt);
        Assert.Contains("never force a rare form", prompt);
        Assert.Contains("at most 4", prompt);
        Assert.Contains("only once in the sentence", prompt);
        // Danish examples where they are true.
        Assert.Contains("aftalerne", prompt);
        Assert.Contains("\"Hun tog sin bror med\"", prompt);
        Assert.Contains("(like \"lyse-\")", prompt);
    }

    [Fact]
    public void Prompt_HasNoDanishExamples_ForAnotherLanguage()
    {
        var prompt = ClaudeLookupProvider.BuildContextSystemPrompt("de", "uk");

        Assert.Contains("exercises in German", prompt);
        Assert.Contains("learner who reads Ukrainian", prompt);
        Assert.DoesNotContain("aftale", prompt);
        Assert.DoesNotContain("Hun tog", prompt);
        Assert.DoesNotContain("lyse-", prompt);
    }

    [Fact]
    public void UserMessage_IsTheWordsAsJson_WithReadableText()
    {
        var json = ClaudeLookupProvider.BuildContextUserMessage(
        [
            new ContextWordInput(0, "en sø", "noun", "en", "lake; озеро"),
            new ContextWordInput(1, "at gå", "", "", "to walk"),
        ]);

        Assert.Equal(
            """[{"key":0,"term":"en sø","part_of_speech":"noun","gender":"en","meanings":"lake; озеро"},{"key":1,"term":"at gå","part_of_speech":"","gender":"","meanings":"to walk"}]""",
            json);
    }

    [Fact]
    public void Parse_MapsEveryField()
    {
        var words = ClaudeLookupProvider.ParseContextResult("""
            { "words": [ { "key": 1, "suitable": true, "forms": ["aftalen", "aftaler"],
              "sentences": [ { "sentence": "Vi har en aftale.", "answer": "aftale", "accepted": ["x"],
                               "form": "indefinite singular", "translation": "We have a deal." } ] } ] }
            """);

        var word = Assert.Single(words);
        Assert.Equal(1, word.Key);
        Assert.True(word.Suitable);
        Assert.Equal(["aftalen", "aftaler"], word.Forms);
        var sentence = Assert.Single(word.Sentences);
        Assert.Equal("Vi har en aftale.", sentence.Sentence);
        Assert.Equal("aftale", sentence.Answer);
        Assert.Equal(["x"], sentence.Accepted);
        Assert.Equal("indefinite singular", sentence.Form);
        Assert.Equal("We have a deal.", sentence.Translation);
    }

    [Fact]
    public void Parse_IsTolerant()
    {
        var words = ClaudeLookupProvider.ParseContextResult("""
            { "words": [
                { "suitable": true },
                { "key": "2", "suitable": true },
                { "key": 1.5 },
                "not an object",
                { "key": 3 },
                { "key": 4, "suitable": "yes", "forms": [1, "a"], "sentences": [ 7, { "answer": 5 } ] }
            ] }
            """);

        // Entries without an integer key are dropped; anything else missing becomes empty/false.
        Assert.Equal([3, 4], words.Select(w => w.Key));
        Assert.False(words[0].Suitable);
        Assert.Empty(words[0].Forms);
        Assert.Empty(words[0].Sentences);
        Assert.False(words[1].Suitable);
        Assert.Equal(["a"], words[1].Forms);
        var sentence = Assert.Single(words[1].Sentences);
        Assert.Equal("", sentence.Answer);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{ "words": "none" }""")]
    public void Parse_WithoutAWordList_IsEmpty(string json) =>
        Assert.Empty(ClaudeLookupProvider.ParseContextResult(json));

    [Fact]
    public void Parse_RejectsANonObjectRoot() =>
        Assert.Throws<ProviderAnswerException>(() => ClaudeLookupProvider.ParseContextResult("[]"));
}
