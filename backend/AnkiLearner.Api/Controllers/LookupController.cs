using System.ComponentModel.DataAnnotations;
using AnkiLearner.Api.Contracts;
using AnkiLearner.Api.Services;
using AnkiLearner.Core;
using AnkiLearner.Core.Abstractions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace AnkiLearner.Api.Controllers;

public record LookupRequest([Required, MaxLength(200)] string Term);

public record LookupStatusResponse(bool Available, string Provider);

[ApiController]
[Route("api/lookup")]
[Authorize]
public class LookupController(
    IWordLookupProvider provider,
    ICurrentUser currentUser,
    CourseService courses,
    ExistingWordFinder existingWords,
    ILogger<LookupController> logger) : ControllerBase
{
    [HttpGet("status")]
    public ActionResult<LookupStatusResponse> Status() =>
        new LookupStatusResponse(provider.IsAvailable, provider.Name);

    /// <summary>Looks up a term without persisting anything (spec FR-W4).</summary>
    [HttpPost]
    [EnableRateLimiting("lookup")]
    public async Task<ActionResult<WordLookupResult>> Lookup(LookupRequest request, CancellationToken ct)
    {
        if (!provider.IsAvailable)
            return Problem(statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "AI lookup is not configured on this server.");

        var course = await courses.ResolveAsync(currentUser.UserId, ct);
        try
        {
            return await provider.LookupAsync(
                request.Term, course.LanguageCode, course.KnownLanguages, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw; // the client went away; a provider-side cancellation is a failure (502)
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Word lookup failed for term of length {Length}", request.Term.Length);
            return Problem(statusCode: StatusCodes.Status502BadGateway,
                title: "The lookup provider failed. You can still fill the form manually.");
        }
    }

    /// <summary>"Improve with AI" for an existing word (spec FR-W8): clean entries for what the
    /// word teaches, its own entry first. Persists nothing: the edit form shows the result for
    /// review and saves it with the usual PUT.</summary>
    [HttpPost("improve")]
    [EnableRateLimiting("lookup")] // one per-user AI budget, shared with lookup and Translate
    public async Task<ActionResult<ImproveResponse>> Improve(ImproveRequest request, CancellationToken ct)
    {
        if (!provider.IsAvailable)
            return Problem(statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "AI lookup is not configured on this server.");

        // An existing word is improved in its own course; text not yet saved, in the request's.
        Core.Entities.Course course;
        if (request.ExcludeWordId is { } id)
        {
            if (await courses.ForWordAsync(currentUser.UserId, id, ct) is not { } own) return NotFound();
            course = own;
        }
        else course = await courses.ResolveAsync(currentUser.UserId, ct);
        var learning = course.LanguageCode;
        var known = course.KnownLanguages;

        var input = new ImproveInput(
            WordImprover.ToPlainText(request.Term),
            WordImprover.ToPlainText(request.Transcription),
            WordImprover.ToPlainText(request.PartOfSpeech),
            WordImprover.ToPlainText(request.Gender),
            WordImprover.ToPlainText(request.Example),
            WordImprover.ToPlainText(request.Notes),
            known.ToDictionary(code => code, code => WordImprover.ToPlainText(Translation(code)?.Text)),
            known.ToDictionary(code => code, code => WordImprover.ToPlainText(Translation(code)?.ExampleTranslation)));
        if (input.Term.Length == 0)
            return Problem(statusCode: StatusCodes.Status400BadRequest, title: "Enter the word to improve.");

        List<TranslateCard> raw;
        try
        {
            raw = await provider.ImproveAsync(input, learning, known, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw; // the client went away; a provider-side cancellation is a failure (502)
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Improve failed for a term of length {Length}", input.Term.Length);
            return Problem(statusCode: StatusCodes.Status502BadGateway, title: "The AI provider failed.");
        }

        // Card 0 must be the word's own entry: if cleaning dropped it (no usable term), a
        // homograph would move up and overwrite the word in the form.
        var cards = TranslateShaper.CleanCards(raw, known, WordImprover.MaxCards);
        if (raw.Count == 0 || TermNormalizer.PlainText(raw[0].Term ?? string.Empty).Length == 0)
        {
            logger.LogError("Improve returned no usable first card ({Count} raw)", raw.Count);
            return Problem(statusCode: StatusCodes.Status502BadGateway, title: "The AI provider returned no entry.");
        }

        var existingIds = await existingWords.FindAsync(
            cards.Select(c => new[] { c.Term }).ToList(), learning, request.ExcludeWordId, ct);
        return new ImproveResponse(cards.Select((c, i) => new TranslateCardDto(
            c.Term, c.Transcription, c.PartOfSpeech, c.Gender, c.Meanings,
            c.Example, c.ExampleTranslations, c.Note, existingIds[i])).ToList());

        ImproveTranslationDto? Translation(string code) =>
            request.Translations?.FirstOrDefault(t => t.LanguageCode == code);
    }
}
