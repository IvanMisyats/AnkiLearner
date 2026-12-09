using AnkiLearner.Api.Services;
using AnkiLearner.Core.Abstractions;
using AnkiLearner.Core.Entities;
using AnkiLearner.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AnkiLearner.Api.Controllers;

/// <summary>The In context exercise's sentences (spec §3.9). Studying itself goes through
/// <see cref="StudyController"/> like the other exercises.</summary>
[ApiController]
[Route("api/study/in-context")]
[Authorize]
public class InContextController(
    ContextSentenceService sentences, CourseService courses, ICurrentUser currentUser, AppDbContext db) : ControllerBase
{
    /// <summary>Writes sentences for the next few In context cards, at most one AI call. The UI
    /// fires it without waiting (dashboard load, after each card); it returns when done. Does
    /// nothing without an AI key or when nothing is missing.</summary>
    [HttpPost("prepare")]
    public async Task<IActionResult> Prepare()
    {
        // Not the request's token: nobody waits on this, and an answer already paid for is worth
        // saving even if the page was closed meanwhile. The AI call has its own time limit.
        var course = await courses.ResolveAsync(currentUser.UserId, CancellationToken.None);
        await sentences.PrepareAsync(currentUser.UserId, course, CancellationToken.None);
        return NoContent();
    }

    /// <summary>"Bad sentence": deletes one sentence the user found wrong or unnatural. The card
    /// is not graded. When it was the word's last sentence, the word goes back to needing
    /// sentences (not to unsuitable), so preparation writes new ones.</summary>
    [HttpDelete("sentences/{id:guid}")]
    public async Task<IActionResult> DeleteSentence(Guid id, CancellationToken ct)
    {
        var wordId = await db.ContextSentences
            .Where(s => s.Id == id && s.Word.UserId == currentUser.UserId)
            .Select(s => (Guid?)s.WordId)
            .FirstOrDefaultAsync(ct);
        if (wordId is null) return NotFound();

        // The word's row lock makes two deletes of its last sentences take turns, so the second
        // sees the first and the word never stays Ready without a sentence. Plain statements, not
        // tracked entities: a sentence already gone (a double tap) deletes nothing.
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlAsync($"""SELECT 1 FROM "Words" WHERE "Id" = {wordId} FOR UPDATE""", ct);
        await db.ContextSentences.Where(s => s.Id == id).ExecuteDeleteAsync(ct);
        await db.Words
            .Where(w => w.Id == wordId && !w.ContextSentences.Any())
            .ExecuteUpdateAsync(u => u
                .SetProperty(w => w.ContextStatus, ContextStatus.None)
                .SetProperty(w => w.ContextAttempts, 0)
                .SetProperty(w => w.ContextForms, new List<string>()), ct);
        await tx.CommitAsync(ct);
        return NoContent();
    }
}
