using AnkiLearner.Core;

namespace AnkiLearner.Tests.Unit;

public class WordImproverTests
{
    [Theory]
    [InlineData(null, "")]
    [InlineData("", "")]
    [InlineData("  <br> ", "")]
    [InlineData("en hund", "en hund")]
    // Real imported Anki terms: IPA after &nbsp;s, an example below a rule.
    [InlineData("vred&nbsp;&nbsp;/vreːˀð/", "vred /vreːˀð/")]
    [InlineData("at tage med<br><hr><i>Kan du tage vin med til festen?</i>", "at tage med\nKan du tage vin med til festen?")]
    [InlineData("earlier, previously<br>раніше", "earlier, previously\nраніше")]
    [InlineData("<ol><li>dog</li><li>hound</li></ol>", "dog\nhound")]
    [InlineData("<p>one</p><p>two</p>", "one\ntwo")]
    [InlineData("<DIV>a</DIV><BR/>b", "a\nb")]
    [InlineData("<table><tr><td>hund</td><td>dog</td></tr></table>", "hund\ndog")]
    [InlineData("<b>fed</b> skrift", "fed skrift")]
    // Inline formatting inside a word keeps the word whole.
    [InlineData("Jeg <b>spis</b>er", "Jeg spiser")]
    [InlineData("h<i>u</i>nd", "hund")]
    // A line break in the HTML source is a space on screen.
    [InlineData("en\r\nhund", "en hund")]
    [InlineData("en\nhund<br>dog", "en hund\ndog")]
    // Entities decode to the literal text the user sees.
    [InlineData("a &lt; b &amp; c", "a < b & c")]
    // Invisible and control characters, as in Translate input.
    [InlineData("blom­ster​\tkat", "blomster kat")]
    public void ToPlainText_KeepsLinesAndDropsMarkup(string? html, string expected) =>
        Assert.Equal(expected, WordImprover.ToPlainText(html));

    [Fact]
    public void ToPlainText_CapsTheLength()
    {
        var plain = WordImprover.ToPlainText(new string('a', 600) + " end");
        Assert.Equal(WordImprover.MaxFieldLength, plain.Length);
    }

    [Fact]
    public void ToPlainText_NeverCutsAnEmojiInHalf()
    {
        // The emoji's two UTF-16 halves straddle the cap.
        var plain = WordImprover.ToPlainText(new string('a', WordImprover.MaxFieldLength - 1) + "😀 end");
        Assert.Equal(WordImprover.MaxFieldLength - 1, plain.Length);
        Assert.False(char.IsHighSurrogate(plain[^1]));
    }
}
