namespace Recruitment.Domain.Entities;

/// <summary>A private note written by a recruiter about a candidate (never exposed to candidates).</summary>
public sealed record RecruiterNote(
    Guid Id,
    string Author,
    string Content,
    DateTimeOffset CreatedAtUtc);

/// <summary>
/// Recruiter-only evaluation metadata for a candidate: 1-5 star rating, custom tags,
/// and private timestamped notes. Stored separately from <see cref="Candidate"/> so it is
/// never leaked to candidate-facing endpoints or GDPR exports.
/// </summary>
public class RecruiterCandidateReview
{
    private readonly List<string> _tags = new();
    private readonly List<RecruiterNote> _notes = new();

    public Guid CandidateId { get; private set; }
    public int StarRating { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; } = DateTimeOffset.UtcNow;

    public IReadOnlyList<string> Tags => _tags;
    public IReadOnlyList<RecruiterNote> Notes => _notes;

    public RecruiterCandidateReview(Guid candidateId)
    {
        CandidateId = candidateId;
    }

    private RecruiterCandidateReview() { }

    public void SetRating(int rating)
    {
        StarRating = Math.Clamp(rating, 0, 5);
        UpdatedAtUtc = DateTimeOffset.UtcNow;
    }

    public void ReplaceTags(IEnumerable<string> tags)
    {
        _tags.Clear();
        foreach (var raw in tags)
        {
            var tag = raw?.Trim();
            if (!string.IsNullOrWhiteSpace(tag) && !_tags.Contains(tag, StringComparer.OrdinalIgnoreCase))
            {
                _tags.Add(tag);
            }
        }

        UpdatedAtUtc = DateTimeOffset.UtcNow;
    }

    public RecruiterNote AddNote(string author, string content)
    {
        var text = content?.Trim();
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new ArgumentException("Note content is required.", nameof(content));
        }

        var note = new RecruiterNote(Guid.NewGuid(), author, text, DateTimeOffset.UtcNow);
        _notes.Insert(0, note);
        UpdatedAtUtc = note.CreatedAtUtc;
        return note;
    }

    public bool RemoveNote(Guid noteId)
    {
        var removed = _notes.RemoveAll(n => n.Id == noteId) > 0;
        if (removed)
        {
            UpdatedAtUtc = DateTimeOffset.UtcNow;
        }

        return removed;
    }

    public void RestoreState(int starRating, IEnumerable<string> tags, IEnumerable<RecruiterNote> notes, DateTimeOffset updatedAtUtc)
    {
        StarRating = Math.Clamp(starRating, 0, 5);
        _tags.Clear();
        _tags.AddRange(tags);
        _notes.Clear();
        _notes.AddRange(notes);
        UpdatedAtUtc = updatedAtUtc;
    }
}
