using AnkiLearner.Api.Contracts;
using AnkiLearner.Api.Services;
using AnkiLearner.Core.Abstractions;
using AnkiLearner.Core.Entities;
using AnkiLearner.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AnkiLearner.Api.Controllers;

[ApiController]
[Route("api/tags")]
[Authorize]
public class TagsController(AppDbContext db, ICurrentUser currentUser, CourseService courses) : ControllerBase
{
    /// <summary>Tags are per user, shared by every course. The list shows the request's course:
    /// its tags with its counts, plus tags on no word yet. A tag only the other course uses isn't
    /// listed (design record multi-language.md).</summary>
    [HttpGet]
    public async Task<ActionResult<List<TagDto>>> List(CancellationToken ct)
    {
        var language = (await courses.ResolveAsync(currentUser.UserId, ct)).LanguageCode;
        return await db.Tags
            .Where(t => t.UserId == currentUser.UserId)
            .Where(t => !t.WordTags.Any() || t.WordTags.Any(wt => wt.Word.LanguageCode == language))
            .OrderBy(t => t.Name)
            .Select(t => new TagDto(
                t.Id, t.Name, t.WordTags.Count(wt => wt.Word.LanguageCode == language), t.WordTags.Count))
            .ToListAsync(ct);
    }

    [HttpPost]
    public async Task<ActionResult<TagDto>> Create(SaveTagRequest request, CancellationToken ct)
    {
        var name = request.Name.Trim();
        if (name.Length == 0)
            return Problem(statusCode: StatusCodes.Status400BadRequest, title: "Tag name is empty.");

        var exists = await db.Tags.AnyAsync(
            t => t.UserId == currentUser.UserId && t.Name == name, ct);
        if (exists)
            return Problem(statusCode: StatusCodes.Status409Conflict,
                title: $"Tag '{name}' already exists.");

        var tag = new Tag { UserId = currentUser.UserId, Name = name };
        db.Tags.Add(tag);
        await db.SaveChangesAsync(ct);
        return CreatedAtAction(nameof(List), new TagDto(tag.Id, tag.Name, 0, 0));
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<TagDto>> Rename(Guid id, SaveTagRequest request, CancellationToken ct)
    {
        var tag = await db.Tags
            .FirstOrDefaultAsync(t => t.Id == id && t.UserId == currentUser.UserId, ct);
        if (tag is null) return NotFound();

        var name = request.Name.Trim();
        if (name.Length == 0)
            return Problem(statusCode: StatusCodes.Status400BadRequest, title: "Tag name is empty.");

        var taken = await db.Tags.AnyAsync(
            t => t.UserId == currentUser.UserId && t.Name == name && t.Id != id, ct);
        if (taken)
            return Problem(statusCode: StatusCodes.Status409Conflict,
                title: $"Tag '{name}' already exists.");

        var language = (await courses.ResolveAsync(currentUser.UserId, ct)).LanguageCode;
        tag.Name = name;
        await db.SaveChangesAsync(ct);
        // Renaming renames it in every course; the counts are as in the list.
        var count = await db.WordTags.CountAsync(wt => wt.TagId == id && wt.Word.LanguageCode == language, ct);
        var total = await db.WordTags.CountAsync(wt => wt.TagId == id, ct);
        return new TagDto(tag.Id, tag.Name, count, total);
    }

    /// <summary>Deletes the tag and its links in every course; words themselves are untouched
    /// (spec FR-D6).</summary>
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var tag = await db.Tags
            .FirstOrDefaultAsync(t => t.Id == id && t.UserId == currentUser.UserId, ct);
        if (tag is null) return NotFound();

        db.Tags.Remove(tag); // WordTag links cascade
        await db.SaveChangesAsync(ct);
        return NoContent();
    }
}
