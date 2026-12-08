using AnkiLearner.Core;
using AnkiLearner.Core.Abstractions;
using AnkiLearner.Core.Entities;

namespace AnkiLearner.Tests.Unit;

public class ContextSentenceShaperTests
{
    private static RawContextSentence Sentence(
        string sentence, string answer, string translation = "A translation.", string form = "a form",
        List<string>? accepted = null) =>
        new(sentence, answer, accepted ?? [], form, translation);

    private static ShapedContext Shape(string term, params RawContextSentence[] sentences) =>
        ContextSentenceShaper.Shape(new RawContextWord(0, true, [], [.. sentences]), term, "da");

    [Fact]
    public void Unsuitable_KeepsNothing()
    {
        var shaped = ContextSentenceShaper.Shape(
            new RawContextWord(0, false, ["x"], [Sentence("Vi har en aftale.", "aftale")]), "en aftale", "da");

        Assert.False(shaped.Suitable);
        Assert.Empty(shaped.Forms);
        Assert.Empty(shaped.Sentences);
    }

    [Fact]
    public void KeepsAGoodSentence_WithItsGap()
    {
        var shaped = Shape("en aftale",
            Sentence("Vi har underskrevet aftalen i dag.", "aftalen", "We signed the agreement today.", "definite singular"));

        var s = Assert.Single(shaped.Sentences);
        Assert.Equal("Vi har underskrevet aftalen i dag.", s.Sentence);
        Assert.Equal("aftalen", s.Answer);
        Assert.Equal("Vi har underskrevet ".Length, s.GapStart);
        Assert.Equal("aftalen", s.Sentence.Substring(s.GapStart, s.Answer.Length));
        Assert.Equal("definite singular", s.Form);
        Assert.Equal("We signed the agreement today.", s.Translation);
    }

    [Fact]
    public void Answer_TakesTheSentencesOwnSpelling()
    {
        var s = Assert.Single(Shape("en aftale", Sentence("Aftalen gælder fra i dag.", "aftalen")).Sentences);

        Assert.Equal("Aftalen", s.Answer);
        Assert.Equal(0, s.GapStart);
    }

    [Theory]
    [InlineData("Vi har en aftale.", "aftalen")]              // not in the sentence
    [InlineData("Aftalen er god, og aftalen holder.", "aftalen")] // twice: the second gives it away
    [InlineData("Vi har lavet aftalen i dag.", "aftale")]     // only inside another word
    [InlineData("Vi har en aftale.", "")]                     // empty
    [InlineData("Vi har 2 aftaler.", "2")]                    // no letter
    [InlineData("En meget lang aftale om noget vigtigt.", "en meget lang aftale om")] // more than 4 words
    public void DropsASentence_WhoseGapIsNotExactlyOneWholeWordMatch(string sentence, string answer) =>
        Assert.Empty(Shape("en aftale", Sentence(sentence, answer)).Sentences);

    [Fact]
    public void KeepsAMultiWordAnswer()
    {
        var s = Assert.Single(Shape("komme an på", Sentence("Det kommer an på vejret.", "kommer an på")).Sentences);
        Assert.Equal(4, s.GapStart);
    }

    [Fact]
    public void DropsASentence_WithoutATranslation_OrTooLong()
    {
        var shaped = Shape("en aftale",
            Sentence("Vi har en aftale.", "aftale", translation: " "),
            Sentence("Vi har en aftale " + new string('x', ContextSentenceShaper.MaxSentenceLength) + ".", "aftale"),
            Sentence("Vi har en aftale.", "aftale",
                translation: new string('x', ContextSentenceShaper.MaxTranslationLength + 1)));

        Assert.Empty(shaped.Sentences);
    }

    [Fact]
    public void CleansMarkupAndWhitespace()
    {
        var s = Assert.Single(Shape("en sø",
            Sentence("<b>Vi</b> bader  i\nsøen &amp; havet.", " søen ", "We swim in the lake &amp; the sea.", " definite\tsingular ")).Sentences);

        Assert.Equal("Vi bader i søen & havet.", s.Sentence);
        Assert.Equal("søen", s.Answer);
        Assert.Equal("We swim in the lake & the sea.", s.Translation);
        Assert.Equal("definite singular", s.Form);
    }

    [Fact]
    public void Accepted_DropsTheAnswer_AndDuplicates()
    {
        var s = Assert.Single(Shape("en aftale",
            Sentence("Vi har en aftale.", "aftale", accepted: ["Aftale", "aftalen", "AFTALEN", " ", "x", "y", "z", "w", "v"])).Sentences);

        Assert.Equal(["aftalen", "x", "y", "z", "w"], s.Accepted);
    }

    [Fact]
    public void KeepsAtMostThreeSentences_AndNoDuplicates()
    {
        var shaped = Shape("en aftale",
            Sentence("Vi har en aftale.", "aftale"),
            Sentence("vi har en aftale.", "aftale"),
            Sentence("Aftalen holder.", "Aftalen"),
            Sentence("Hun lavede en aftale.", "aftale"),
            Sentence("De har mange aftaler.", "aftaler"));

        Assert.Equal(["Vi har en aftale.", "Aftalen holder.", "Hun lavede en aftale."],
            shaped.Sentences.Select(s => s.Sentence));
    }

    [Fact]
    public void Forms_StartWithTheTerm_ThenAnswers_ThenTheModelsList()
    {
        var shaped = ContextSentenceShaper.Shape(
            new RawContextWord(0, true, ["Aftalerne", "aftalen", " ", "<i>aftales</i>"],
                [Sentence("Aftalen holder.", "Aftalen", accepted: ["aftalen"]), Sentence("De har aftaler.", "aftaler")]),
            "<b>en aftale</b>", "da");

        Assert.Equal(["en aftale", "aftale", "aftalen", "aftaler", "aftalerne", "aftales"], shaped.Forms);
    }

    [Fact]
    public void Source_IgnoresTheArticle_ButNotGenderOrPartOfSpeech()
    {
        var word = new Word { Term = "aftale", LanguageCode = "da", Gender = "en", PartOfSpeech = "noun" };
        var before = ContextSource.Of(word);

        word.Term = "<b>en aftale</b>";
        word.PartOfSpeech = " Noun";
        Assert.Equal(before, ContextSource.Of(word));

        word.Gender = "et";
        Assert.NotEqual(before, ContextSource.Of(word));

        word.Gender = "en";
        word.PartOfSpeech = "verb";
        Assert.NotEqual(before, ContextSource.Of(word));

        word.PartOfSpeech = "noun";
        word.Term = "en aftaler";
        Assert.NotEqual(before, ContextSource.Of(word));
    }
}
